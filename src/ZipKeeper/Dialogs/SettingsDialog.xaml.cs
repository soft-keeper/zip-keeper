using System;
using System.Windows;
using System.Windows.Input;
using ZipKeeper.Services;

namespace ZipKeeper.Dialogs
{
    public partial class SettingsDialog : Window
    {
        private readonly AppSettings _original;
        public AppSettings Settings { get; private set; }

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

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            Settings.OpenFolderAfterExtract = OpenAfterExtractCheck.IsChecked == true;
            Settings.ConfirmBeforeDelete = ConfirmDeleteCheck.IsChecked == true;
            Settings.RestoreLastLocation = RestoreLastCheck.IsChecked == true;
            Settings.RecursiveSearch = RecursiveSearchCheck.IsChecked == true;
            Settings.CaseSensitiveSearch = CaseSensitiveCheck.IsChecked == true;
            Settings.LastArchivePath = _original.LastArchivePath;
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
