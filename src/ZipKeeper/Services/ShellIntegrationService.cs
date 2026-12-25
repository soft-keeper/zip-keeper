using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ZipKeeper.Services
{
    /// <summary>
    /// Per-user Windows Explorer integration: archive file associations (ProgID + Default Apps
    /// capabilities) and right-click context menu verbs. Everything is written under HKCU\Software
    /// so no administrator rights are required.
    /// </summary>
    public sealed class ShellIntegrationService
    {
        public const string ProgId = "ZipKeeper.Archive";
        public const string RegisteredAppName = "ZipKeeper";
        public const string ApplicationKeyName = "ZipKeeper.exe";

        /// <summary>Archive extensions associated with ZipKeeper.</summary>
        public static readonly string[] ArchiveExtensions =
        {
            ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".iso", ".cab", ".wim", ".arj", ".lzh"
        };

        private static readonly string[] ArchiveVerbKeys =
        {
            "ZipKeeperOpen", "ZipKeeperExtractHere", "ZipKeeperExtractFolder", "ZipKeeperExtractTo"
        };

        private readonly string _classesRoot;
        private readonly string _registeredApplicationsPath;
        private readonly string _appRootPath;
        private readonly string _capabilitiesPath;
        private readonly bool _notifyShell;

        /// <param name="testRoot">
        /// Optional isolated registry prefix for automated tests. When null, the real per-user
        /// registry locations (Software\Classes, Software\RegisteredApplications, Software\ZipKeeper) are used.
        /// </param>
        public ShellIntegrationService(string? testRoot = null)
        {
            if (string.IsNullOrWhiteSpace(testRoot))
            {
                _classesRoot = @"Software\Classes";
                _registeredApplicationsPath = @"Software\RegisteredApplications";
                _appRootPath = @"Software\ZipKeeper";
                _capabilitiesPath = @"Software\ZipKeeper\Capabilities";
                _notifyShell = true;
            }
            else
            {
                var prefix = testRoot.TrimEnd('\\');
                _classesRoot = prefix + @"\Classes";
                _registeredApplicationsPath = prefix + @"\RegisteredApplications";
                _appRootPath = prefix + @"\ZipKeeper";
                _capabilitiesPath = prefix + @"\ZipKeeper\Capabilities";
                _notifyShell = false;
            }
        }

        public static string CurrentExecutablePath
        {
            get
            {
                try
                {
                    var path = Process.GetCurrentProcess().MainModule?.FileName;
                    if (!string.IsNullOrEmpty(path) && File.Exists(path)) return Path.GetFullPath(path);
                }
                catch
                {
                    // Fall back to the application directory.
                }
                return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "ZipKeeper.exe"));
            }
        }

        private string ProgIdKeyPath => _classesRoot + "\\" + ProgId;

        private string ApplicationProgKeyPath => _classesRoot + @"\Applications\" + ApplicationKeyName;

        // ------------------------------------------------------------------ associations

        public void EnableAssociations(string exePath)
        {
            var exe = NormalizeExePath(exePath);
            var quoted = QuoteExe(exe);

            using (var progId = Registry.CurrentUser.CreateSubKey(ProgIdKeyPath, true))
            {
                if (progId == null) throw new InvalidOperationException("无法创建文件关联注册表项：" + ProgIdKeyPath);
                progId.SetValue("", "ZipKeeper 压缩包");
                progId.SetValue("FriendlyTypeName", "ZipKeeper 压缩包");
                using (var icon = progId.CreateSubKey("DefaultIcon"))
                    icon?.SetValue("", quoted + ",0");
                using (var shell = progId.CreateSubKey("shell"))
                {
                    shell?.SetValue("", "open");
                    using var open = shell?.CreateSubKey("open");
                    open?.SetValue("", "用 ZipKeeper 打开");
                    using var command = open?.CreateSubKey("command");
                    command?.SetValue("", quoted + " \"%1\"");
                }
            }

            // Entry in the Explorer "打开方式" list.
            using (var app = Registry.CurrentUser.CreateSubKey(ApplicationProgKeyPath, true))
            {
                if (app != null)
                {
                    app.SetValue("FriendlyAppName", "ZipKeeper");
                    using (var icon = app.CreateSubKey("DefaultIcon"))
                        icon?.SetValue("", quoted + ",0");
                    using (var shell = app.CreateSubKey("shell"))
                    {
                        using var open = shell?.CreateSubKey("open");
                        using var command = open?.CreateSubKey("command");
                        command?.SetValue("", quoted + " \"%1\"");
                    }
                    using var supported = app.CreateSubKey("SupportedTypes");
                    if (supported != null)
                    {
                        foreach (var ext in ArchiveExtensions) supported.SetValue(ext, "");
                    }
                }
            }

            // Capabilities so ZipKeeper appears in Windows Settings > Default Apps.
            using (var capabilities = Registry.CurrentUser.CreateSubKey(_capabilitiesPath, true))
            {
                if (capabilities == null) throw new InvalidOperationException("无法创建默认应用注册表项：" + _capabilitiesPath);
                capabilities.SetValue("ApplicationName", RegisteredAppName);
                capabilities.SetValue("ApplicationDescription", "ZipKeeper 压缩文件管理器");
                capabilities.SetValue("ApplicationIcon", quoted + ",0");
                using var fileAssociations = capabilities.CreateSubKey("FileAssociations");
                if (fileAssociations != null)
                {
                    foreach (var ext in ArchiveExtensions) fileAssociations.SetValue(ext, ProgId);
                }
            }

            using (var registeredApps = Registry.CurrentUser.CreateSubKey(_registeredApplicationsPath, true))
                registeredApps?.SetValue(RegisteredAppName, _capabilitiesPath);

            foreach (var ext in ArchiveExtensions)
            {
                using var extKey = Registry.CurrentUser.CreateSubKey(_classesRoot + "\\" + ext, true);
                if (extKey == null) continue;
                using (var openWith = extKey.CreateSubKey("OpenWithProgids"))
                    openWith?.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);

                // Best-effort default for extensions without a per-user default yet. Windows 10/11
                // UserChoice (when present) still takes precedence, hence the Default Apps shortcut.
                var currentDefault = extKey.GetValue("") as string;
                if (string.IsNullOrEmpty(currentDefault) || string.Equals(currentDefault, ProgId, StringComparison.OrdinalIgnoreCase))
                    extKey.SetValue("", ProgId);
            }

            NotifyShellAssociationsChanged();
        }

        public void DisableAssociations()
        {
            TryDeleteKeyTree(ProgIdKeyPath);
            TryDeleteKeyTree(ApplicationProgKeyPath);
            TryDeleteValue(_registeredApplicationsPath, RegisteredAppName);
            TryDeleteKeyTree(_capabilitiesPath);
            TryDeleteKeyIfEmpty(_appRootPath);

            foreach (var ext in ArchiveExtensions)
            {
                var extPath = _classesRoot + "\\" + ext;
                TryDeleteValue(extPath + @"\OpenWithProgids", ProgId);
                TryDeleteKeyIfEmpty(extPath + @"\OpenWithProgids");
                try
                {
                    using var extKey = Registry.CurrentUser.OpenSubKey(extPath, true);
                    if (extKey != null && string.Equals(extKey.GetValue("") as string, ProgId, StringComparison.OrdinalIgnoreCase))
                        extKey.DeleteValue("", false);
                }
                catch
                {
                    // Best-effort cleanup.
                }
            }

            NotifyShellAssociationsChanged();
        }

        // ------------------------------------------------------------------ context menu

        public void EnableContextMenu(string exePath)
        {
            var exe = NormalizeExePath(exePath);
            var quoted = QuoteExe(exe);

            foreach (var ext in ArchiveExtensions)
            {
                var shellPath = _classesRoot + "\\" + ext + @"\shell";
                WriteVerb(shellPath + @"\ZipKeeperOpen", "用 ZipKeeper 打开(&Z)", quoted + " \"%1\"", quoted);
                WriteVerb(shellPath + @"\ZipKeeperExtractHere", "解压到当前文件夹(&H)", quoted + " --extract-here \"%1\"", quoted);
                WriteVerb(shellPath + @"\ZipKeeperExtractFolder", "解压到同名文件夹(&F)", quoted + " --extract-folder \"%1\"", quoted);
                WriteVerb(shellPath + @"\ZipKeeperExtractTo", "解压到指定文件夹...(&E)", quoted + " --extract-to \"%1\"", quoted);
            }

            WriteVerb(_classesRoot + @"\*\shell\ZipKeeperCompress", "压缩到 ZipKeeper 压缩包...(&K)", quoted + " --compress \"%1\"", quoted);
            WriteVerb(_classesRoot + @"\Directory\shell\ZipKeeperCompress", "压缩到 ZipKeeper 压缩包...(&K)", quoted + " --compress \"%1\"", quoted);
            WriteVerb(_classesRoot + @"\Directory\Background\shell\ZipKeeperNew", "在此处新建 ZipKeeper 压缩包...(&N)", quoted + " --new-archive \"%V\"", quoted);

            NotifyShellAssociationsChanged();
        }

        public void DisableContextMenu()
        {
            foreach (var ext in ArchiveExtensions)
            {
                var shellPath = _classesRoot + "\\" + ext + @"\shell";
                foreach (var verb in ArchiveVerbKeys) TryDeleteKeyTree(shellPath + "\\" + verb);
                TryDeleteKeyIfEmpty(shellPath);
            }

            TryDeleteKeyTree(_classesRoot + @"\*\shell\ZipKeeperCompress");
            TryDeleteKeyIfEmpty(_classesRoot + @"\*\shell");
            TryDeleteKeyTree(_classesRoot + @"\Directory\shell\ZipKeeperCompress");
            TryDeleteKeyIfEmpty(_classesRoot + @"\Directory\shell");
            TryDeleteKeyTree(_classesRoot + @"\Directory\Background\shell\ZipKeeperNew");
            TryDeleteKeyIfEmpty(_classesRoot + @"\Directory\Background\shell");

            NotifyShellAssociationsChanged();
        }

        /// <summary>Applies both integration groups; enabled groups are always re-pointed at <paramref name="exePath"/>.</summary>
        public void Apply(bool associations, bool contextMenu, string exePath)
        {
            if (associations) EnableAssociations(exePath);
            else DisableAssociations();
            if (contextMenu) EnableContextMenu(exePath);
            else DisableContextMenu();
        }

        // ------------------------------------------------------------------ state inspection

        public bool AreAssociationsEnabled()
            => !string.IsNullOrWhiteSpace(GetCommand(ProgIdKeyPath + @"\shell\open\command"));

        public string? GetRegisteredExecutablePath()
            => ExtractExecutableFromCommand(GetCommand(ProgIdKeyPath + @"\shell\open\command"));

        public bool MatchesCurrentExecutable(string exePath)
        {
            try
            {
                var registered = GetRegisteredExecutablePath();
                return !string.IsNullOrEmpty(registered) &&
                       string.Equals(Path.GetFullPath(registered), Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public bool IsContextMenuEnabled()
            => !string.IsNullOrWhiteSpace(GetCommand(_classesRoot + @"\*\shell\ZipKeeperCompress\command")) &&
               !string.IsNullOrWhiteSpace(GetCommand(_classesRoot + "\\" + ArchiveExtensions[0] + @"\shell\ZipKeeperExtractHere\command"));

        public string? GetContextMenuExecutablePath()
            => ExtractExecutableFromCommand(GetCommand(_classesRoot + @"\Directory\shell\ZipKeeperCompress\command"));

        public static string? ExtractExecutableFromCommand(string? command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            var text = command.Trim();
            if (text.StartsWith("\"", StringComparison.Ordinal))
            {
                var end = text.IndexOf('"', 1);
                return end <= 1 ? null : text.Substring(1, end - 1);
            }
            var space = text.IndexOf(' ');
            return space < 0 ? text : text.Substring(0, space);
        }

        // ------------------------------------------------------------------ helpers

        private static string QuoteExe(string exePath) => "\"" + exePath + "\"";

        private static string NormalizeExePath(string exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath)) throw new ArgumentException("可执行文件路径不能为空。", nameof(exePath));
            var full = Path.GetFullPath(exePath.Trim().Trim('"'));
            if (!File.Exists(full)) throw new FileNotFoundException("找不到可执行文件：" + full, full);
            return full;
        }

        private void WriteVerb(string keyPath, string header, string command, string iconSource)
        {
            using var verb = Registry.CurrentUser.CreateSubKey(keyPath, true);
            if (verb == null) throw new InvalidOperationException("无法创建右键菜单注册表项：" + keyPath);
            verb.SetValue("", header);
            verb.SetValue("Icon", iconSource + ",0");
            verb.SetValue("MultiSelectModel", "Single");
            using var commandKey = verb.CreateSubKey("command");
            commandKey?.SetValue("", command);
        }

        private static string? GetCommand(string commandKeyPath)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(commandKeyPath);
                return key?.GetValue("") as string;
            }
            catch
            {
                return null;
            }
        }

        private static void TryDeleteValue(string keyPath, string valueName)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(keyPath, true);
                key?.DeleteValue(valueName, false);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }

        private static void TryDeleteKeyTree(string keyPath)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(keyPath, false); }
            catch { /* Best-effort cleanup. */ }
        }

        private static void TryDeleteKeyIfEmpty(string keyPath)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
                {
                    if (key == null || key.SubKeyCount > 0 || key.ValueCount > 0) return;
                }
                var slash = keyPath.LastIndexOf('\\');
                if (slash <= 0) return;
                var parentPath = keyPath.Substring(0, slash);
                var name = keyPath.Substring(slash + 1);
                using var parent = Registry.CurrentUser.OpenSubKey(parentPath, true);
                parent?.DeleteSubKey(name, false);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }

        private const int ShcneAssocChanged = 0x08000000;
        private const uint ShcnfIdList = 0x0000;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        private void NotifyShellAssociationsChanged()
        {
            if (!_notifyShell) return;
            try { SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero); }
            catch { /* Notification is best-effort. */ }
        }
    }
}
