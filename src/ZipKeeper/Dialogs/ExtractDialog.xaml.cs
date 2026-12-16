using System;
using System.IO;
using System.Windows;
using System.Windows.Input;

namespace ZipKeeper.Dialogs
{
    public partial class ExtractDialog : Window
    {
        private readonly string _archivePath;
        private readonly int _selectedCount;

        public string DestinationDirectory => DestinationBox.Text.Trim();
        public bool OverwriteExisting => OverwriteCheck.IsChecked == true;
        public bool OpenAfterExtract => OpenAfterCheck.IsChecked == true;
        public bool SelectedOnly => SelectedOnlyCheck.Visibility == Visibility.Visible && SelectedOnlyCheck.IsChecked == true;

        public ExtractDialog(string archivePath, int selectedCount, bool openAfterExtractDefault = false, string? initialDestination = null)
        {
            InitializeComponent();
            _archivePath = archivePath;
            _selectedCount = selectedCount;
            var archiveName = Path.GetFileName(archivePath);
            if (selectedCount > 0)
            {
                SelectedOnlyCheck.Visibility = Visibility.Visible;
                SelectedOnlyCheck.Content = $"仅解压选中的 {selectedCount} 个项目";
                SelectedOnlyCheck.IsChecked = true;
                SourceText.Text = $"压缩包：{archiveName}";
            }
            else
            {
                SourceText.Text = $"将「{archiveName}」中的全部内容解压到：";
            }

            var defaultBase = DialogHelpers.GetArchiveBaseName(archivePath);
            if (string.IsNullOrWhiteSpace(defaultBase)) defaultBase = "解压文件";
            var defaultDestination = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(archivePath)) ?? Environment.CurrentDirectory, defaultBase);
            DestinationBox.Text = string.IsNullOrWhiteSpace(initialDestination) ? defaultDestination : initialDestination;
            OpenAfterCheck.IsChecked = openAfterExtractDefault;
            Loaded += (_, _) => DestinationBox.Focus();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            var initial = Directory.Exists(DestinationBox.Text) ? DestinationBox.Text : Path.GetDirectoryName(_archivePath);
            var selected = DialogHelpers.PickFolder(this, "选择解压目标文件夹", initial);
            if (!string.IsNullOrEmpty(selected)) DestinationBox.Text = selected;
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            var destination = DestinationBox.Text.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(destination))
            {
                MessageDialog.Warn(this, "解压到", "请选择解压目标文件夹。");
                return;
            }
            try
            {
                DestinationBox.Text = Path.GetFullPath(destination);
            }
            catch (Exception ex)
            {
                MessageDialog.Warn(this, "解压到", "目标路径无效：" + ex.Message);
                return;
            }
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
