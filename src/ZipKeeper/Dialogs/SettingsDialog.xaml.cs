using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using ZipKeeper.Services;

namespace ZipKeeper.Dialogs
{
    public partial class SettingsDialog : Window
    {
        private readonly AppSettings _original;
        public AppSettings Settings { get; private set; }
        public bool AssociateArchives { get; private set; }
        public bool ShellContextMenu { get; private set; }

        public SettingsDialog(AppSettings current)
        {
            InitializeComponent();
            _original = current;
            Settings = new AppSettings
            {
                OpenFolderAfterExtract = current.OpenFolderAfterExtract,
                ConfirmBeforeDelete = current.ConfirmBeforeDelete,
                RestoreLastLocation = current.RestoreLastLocation,
                RecursiveSearch = current.RecursiveSearch,
                CaseSensitiveSearch = current.CaseSensitiveSearch,
                LastArchivePath = current.LastArchivePath,
            };
            OpenAfterExtractCheck.IsChecked = current.OpenFolderAfterExtract;
            ConfirmDeleteCheck.IsChecked = current.ConfirmBeforeDelete;
            RestoreLastCheck.IsChecked = current.RestoreLastLocation;
            RecursiveSearchCheck.IsChecked = current.RecursiveSearch;
            CaseSensitiveCheck.IsChecked = current.CaseSensitiveSearch;
            UpdateBuiltInStatus();
            InitializeShellIntegration();
        }

        private void InitializeShellIntegration()
        {
            var shell = new ShellIntegrationService();
            var exe = ShellIntegrationService.CurrentExecutablePath;
            var assocEnabled = shell.AreAssociationsEnabled();
            var menuEnabled = shell.IsContextMenuEnabled();
            AssociationCheck.IsChecked = assocEnabled;
            ContextMenuCheck.IsChecked = menuEnabled;

            string assocStatus;
            if (!assocEnabled)
            {
                assocStatus = "未启用";
            }
            else
            {
                var registered = shell.GetRegisteredExecutablePath();
                assocStatus = string.IsNullOrEmpty(registered)
                    ? "已启用"
                    : shell.MatchesCurrentExecutable(exe)
                        ? "已启用（指向当前程序）"
                        : "已启用（指向其他位置：" + registered + "）";
            }

            string menuStatus;
            if (!menuEnabled)
            {
                menuStatus = "未启用";
            }
            else
            {
                var menuExe = shell.GetContextMenuExecutablePath();
                menuStatus = string.IsNullOrEmpty(menuExe)
                    ? "已启用"
                    : string.Equals(SafeFullPath(menuExe), SafeFullPath(exe), StringComparison.OrdinalIgnoreCase)
                        ? "已启用（指向当前程序）"
                        : "已启用（指向其他位置：" + menuExe + "）";
            }

            var modernSupported = shell.IsModernMenuSupported(exe);
            var modernInstalled = modernSupported && shell.IsModernMenuInstalled();
            string modernStatus;
            if (!modernSupported)
            {
                modernStatus = Environment.OSVersion.Version.Build < 22000
                    ? "不适用（需要 Windows 11）"
                    : "不可用（程序目录缺少 ShellExtension 组件）";
            }
            else
            {
                modernStatus = modernInstalled ? "已启用" : "未启用";
            }

            ShellStatusText.Text =
                $"当前状态：压缩包关联 {assocStatus}；经典右键菜单 {menuStatus}。\n" +
                $"Windows 11 现代右键菜单：{modernStatus}。\n" +
                "点击“保存设置”后按上方选项更新，启用时会指向当前运行的程序。";
        }

        private static string SafeFullPath(string path)
        {
            try { return Path.GetFullPath(path); }
            catch { return path; }
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void UpdateBuiltInStatus()
        {
            var sevenZip = IsAvailable("Tools", "7z", "7z.exe") ? "可用" : "缺失";
            var ffmpeg = IsAvailable("Tools", "ffmpeg", "ffmpeg.exe") ? "可用" : "缺失";
            var qpdf = IsAvailable("Tools", "qpdf", "qpdf.exe") ? "可用" : "缺失";
            BuiltInStatusText.Text =
                $"压缩 / 解压引擎：7-Zip 内置版（{sevenZip}）\n" +
                $"视频压缩：内置 FFmpeg · H.264 / AAC（{ffmpeg}）\n" +
                $"PDF 压缩：内置 qpdf · 支持数据流重压缩与图片优化（{qpdf}）\n" +
                "图片压缩：内置图像处理器\n" +
                "全部功能均在本地离线运行，不依赖本机安装的第三方软件。";
        }

        private static bool IsAvailable(params string[] parts)
        {
            var path = System.IO.Path.Combine(AppContext.BaseDirectory, System.IO.Path.Combine(parts));
            return System.IO.File.Exists(path);
        }

        private void OpenDefaultApps_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=ZipKeeper") { UseShellExecute = true });
            }
            catch
            {
                try
                {
                    Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "无法打开 Windows 默认应用设置：" + ex.Message, "ZipKeeper",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            Settings.OpenFolderAfterExtract = OpenAfterExtractCheck.IsChecked == true;
            Settings.ConfirmBeforeDelete = ConfirmDeleteCheck.IsChecked == true;
            Settings.RestoreLastLocation = RestoreLastCheck.IsChecked == true;
            Settings.RecursiveSearch = RecursiveSearchCheck.IsChecked == true;
            Settings.CaseSensitiveSearch = CaseSensitiveCheck.IsChecked == true;
            Settings.LastArchivePath = _original.LastArchivePath;
            AssociateArchives = AssociationCheck.IsChecked == true;
            ShellContextMenu = ContextMenuCheck.IsChecked == true;
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
