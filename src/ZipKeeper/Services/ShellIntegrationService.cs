using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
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
        public const string ShellExtensionPackageName = "ZipKeeper.ShellExtension";
        public const string ShellExtensionMsixFileName = "ZipKeeper.ShellExtension.msix";
        public const string ShellExtensionDllFileName = "ZipKeeper.ShellExtension.dll";
        public const string ShellExtensionManifestFileName = "AppxManifest.xml";
        public const string ShellExtensionTargetFileName = "ZipKeeper.home";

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
        private bool? _modernMenuInstalledCache;

        /// <summary>Last error from registering the Windows 11 modern context menu package, if any.</summary>
        public string? LastModernMenuError { get; private set; }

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

            LastModernMenuError = null;
            if (_notifyShell)
            {
                if (IsModernMenuSupported(exe))
                {
                    if (!RegisterModernMenu(exe, out var modernError))
                        LastModernMenuError = modernError;
                }
                else if (Environment.OSVersion.Version.Build >= 22000)
                {
                    LastModernMenuError = "当前程序目录缺少 Windows 11 现代右键菜单组件（ZipKeeper.ShellExtension.dll / .msix / AppxManifest.xml）。";
                }
            }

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

            if (_notifyShell) UnregisterModernMenu();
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

        // ------------------------------------------------------------------ Windows 11 modern context menu (sparse MSIX)

        public bool IsModernMenuSupported(string exePath)
        {
            if (Environment.OSVersion.Version.Build < 22000) return false;
            var directory = GetExecutableDirectory(exePath);
            if (string.IsNullOrEmpty(directory)) return false;
            return File.Exists(Path.Combine(directory, ShellExtensionMsixFileName)) &&
                   File.Exists(Path.Combine(directory, ShellExtensionDllFileName)) &&
                   File.Exists(Path.Combine(directory, ShellExtensionManifestFileName));
        }

        public bool IsModernMenuInstalled(bool refresh = false)
        {
            if (!_notifyShell) return false;
            if (!refresh && _modernMenuInstalledCache.HasValue) return _modernMenuInstalledCache.Value;
            try
            {
                var output = RunPowerShell(
                    "(Get-AppxPackage -Name '" + ShellExtensionPackageName + "' -ErrorAction SilentlyContinue | Select-Object -First 1).PackageFullName");
                var installed = !string.IsNullOrWhiteSpace(output);
                _modernMenuInstalledCache = installed;
                return installed;
            }
            catch
            {
                _modernMenuInstalledCache = false;
                return false;
            }
        }

        public bool RegisterModernMenu(string exePath, out string error)
        {
            error = "";
            if (!_notifyShell) return true;
            if (!IsModernMenuSupported(exePath))
            {
                error = "当前系统不支持 Windows 11 现代右键菜单，或程序目录缺少 ShellExtension 组件。";
                return false;
            }

            if (!PrepareModernMenuStaging(exePath, out var directory, out var stagingError))
            {
                error = stagingError;
                return false;
            }
            var msix = Path.Combine(directory, ShellExtensionMsixFileName);
            var manifest = Path.Combine(directory, ShellExtensionManifestFileName);
            var signedCall = "Add-AppxPackage -Path '" + EscapeSingleQuotes(msix) + "' -ExternalLocation '" + EscapeSingleQuotes(directory) + "' -ErrorAction Stop";
            var looseCall = "Add-AppxPackage -Register '" + EscapeSingleQuotes(manifest) + "' -ExternalLocation '" + EscapeSingleQuotes(directory) + "' -ErrorAction Stop";
            var script =
                "$ErrorActionPreference='Stop'; " +
                "$existing = Get-AppxPackage -Name '" + ShellExtensionPackageName + "' -ErrorAction SilentlyContinue; " +
                "if ($existing) { Remove-AppxPackage -Package $existing.PackageFullName -ErrorAction Stop }; " +
                "$dev = (Get-ItemProperty 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\AppModelUnlock' -ErrorAction SilentlyContinue).AllowDevelopmentWithoutDevLicense -eq 1; " +
                "if ($dev) { try { " + looseCall + " } catch { $first = $_.Exception.Message; try { " + signedCall + " } catch { throw ('宽松注册失败: ' + $first + '；签名包注册失败: ' + $_.Exception.Message) } } } " +
                "else { try { " + signedCall + " } catch { $first = $_.Exception.Message; try { " + looseCall + " } catch { throw ('签名包注册失败: ' + $first + '；宽松注册失败: ' + $_.Exception.Message) } } }";
            try
            {
                RunPowerShell(script);
                _modernMenuInstalledCache = true;
                return true;
            }
            catch (Exception ex)
            {
                _modernMenuInstalledCache = false;
                error = ex.Message.Trim();
                return false;
            }
        }

        private bool PrepareModernMenuStaging(string exePath, out string stagingDirectory, out string error)
        {
            stagingDirectory = "";
            error = "";
            try
            {
                var sourceDirectory = GetExecutableDirectory(exePath);
                if (string.IsNullOrEmpty(sourceDirectory))
                {
                    error = "无法确定程序目录。";
                    return false;
                }
                stagingDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ZipKeeper", "ShellExtension");
                Directory.CreateDirectory(stagingDirectory);

                var files = new[]
                {
                    ShellExtensionDllFileName,
                    ShellExtensionMsixFileName,
                    ShellExtensionManifestFileName,
                    "Square150x150Logo.png",
                    "Square44x44Logo.png",
                    "StoreLogo.png",
                    // The manifest references Executable="ZipKeeper.exe"; the sparse package
                    // external location must contain this file for Explorer to load the menu.
                    // The DLL launches the real application via ZipKeeper.home instead.
                    "ZipKeeper.exe",
                };
                foreach (var name in files)
                {
                    var source = Path.Combine(sourceDirectory, name);
                    if (!File.Exists(source))
                    {
                        error = "程序目录缺少文件：" + name;
                        return false;
                    }
                    var destination = Path.Combine(stagingDirectory, name);
                    try
                    {
                        File.Copy(source, destination, true);
                    }
                    catch (IOException)
                    {
                        // The shell surrogate may still have the DLL loaded; move it aside and retry.
                        var backup = destination + ".old";
                        try { if (File.Exists(backup)) File.Delete(backup); } catch { /* ignore */ }
                        try { if (File.Exists(destination)) File.Move(destination, backup); } catch { /* ignore */ }
                        File.Copy(source, destination, true);
                    }
                }
                File.WriteAllText(Path.Combine(stagingDirectory, ShellExtensionTargetFileName),
                    Path.GetFullPath(exePath.Trim().Trim('"')), new UTF8Encoding(false));
                return true;
            }
            catch (Exception ex)
            {
                error = "准备 Windows 11 现代右键菜单文件失败：" + ex.Message;
                return false;
            }
        }

        private static string GetModernMenuStagingDirectory()
            => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ZipKeeper", "ShellExtension");

        public void UnregisterModernMenu()
        {
            if (!_notifyShell) return;
            var removed = false;
            try
            {
                RunPowerShell(
                    "$ErrorActionPreference='Stop'; " +
                    "Get-AppxPackage -Name '" + ShellExtensionPackageName + "' -ErrorAction SilentlyContinue | " +
                    "ForEach-Object { Remove-AppxPackage -Package $_.PackageFullName -ErrorAction Stop }");
                removed = true;
            }
            catch
            {
                // Best-effort cleanup during disable/uninstall.
            }
            if (removed)
            {
                try
                {
                    var staging = GetModernMenuStagingDirectory();
                    if (Directory.Exists(staging)) Directory.Delete(staging, true);
                }
                catch
                {
                    // The shell may still hold the DLL; leftovers are harmless and refreshed on next registration.
                }
            }
            _modernMenuInstalledCache = false;
        }

        private static string? GetExecutableDirectory(string exePath)
        {
            try
            {
                var full = Path.GetFullPath(exePath.Trim().Trim('"'));
                return Path.GetDirectoryName(full);
            }
            catch
            {
                return null;
            }
        }

        private static string EscapeSingleQuotes(string value) => value.Replace("'", "''");

        private static string RunPowerShell(string script)
        {
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 PowerShell。");
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60000))
            {
                try { process.Kill(true); } catch { /* ignore */ }
                throw new TimeoutException("注册 Windows 11 现代右键菜单超时。");
            }
            Task.WaitAll(outputTask, errorTask);
            var output = outputTask.Result.Trim();
            var error = errorTask.Result.Trim();
            if (process.ExitCode != 0)
            {
                var message = string.IsNullOrWhiteSpace(error) ? output : error;
                if (string.IsNullOrWhiteSpace(message)) message = "PowerShell 退出码 " + process.ExitCode;
                throw new InvalidOperationException(message);
            }
            return output;
        }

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
