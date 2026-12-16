using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ZipKeeper.Helpers;
using ZipKeeper.Models;
using ZipKeeper.Services;

namespace ZipKeeper.Dialogs
{
    public partial class ImageCompressDialog : Window
    {
        private readonly ObservableCollection<string> _files = new ObservableCollection<string>();
        private CancellationTokenSource? _cts;
        private bool _isRunning;
        private bool _closeAfterCancel;
        private string _lastAutoOutput = "";

        public ImageCompressDialog(IEnumerable<string>? initialFiles = null)
        {
            InitializeComponent();
            FilesList.ItemsSource = _files;
            QualitySlider.ValueChanged += (_, _) => QualityValue.Text = ((int)QualitySlider.Value).ToString();
            if (initialFiles != null)
            {
                foreach (var file in initialFiles) AddImage(file);
            }
            UpdateOutputDefault();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void AddImage(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                var full = Path.GetFullPath(path);
                if (!File.Exists(full) || !ImageCompressor.IsSupported(full)) return;
                if (!_files.Any(f => string.Equals(f, full, StringComparison.OrdinalIgnoreCase))) _files.Add(full);
            }
            catch { /* ignore invalid paths */ }
        }

        private void UpdateOutputDefault()
        {
            if (_files.Count == 0) return;
            if (string.IsNullOrWhiteSpace(OutputBox.Text) || string.Equals(OutputBox.Text, _lastAutoOutput, StringComparison.OrdinalIgnoreCase))
            {
                var dir = Path.GetDirectoryName(_files[0]) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                _lastAutoOutput = Path.Combine(dir, "Compressed");
                OutputBox.Text = _lastAutoOutput;
            }
        }

        private void AddImagesButton_Click(object sender, RoutedEventArgs e)
        {
            var files = DialogHelpers.PickFiles(this, "选择要压缩的图片", "图片文件 (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp|所有文件 (*.*)|*.*");
            foreach (var file in files) AddImage(file);
            UpdateOutputDefault();
            if (_files.Count > 0 && string.IsNullOrWhiteSpace(OutputBox.Text)) UpdateOutputDefault();
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isRunning) return;
            _files.Clear();
            ResultPanel.Visibility = Visibility.Collapsed;
            ErrorText.Visibility = Visibility.Collapsed;
        }

        private void FilesList_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void FilesList_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            {
                foreach (var path in paths)
                {
                    if (Directory.Exists(path))
                        foreach (var file in Directory.GetFiles(path)) AddImage(file);
                    else AddImage(path);
                }
                UpdateOutputDefault();
            }
        }

        private void BrowseOutput_Click(object sender, RoutedEventArgs e)
        {
            var initial = Directory.Exists(OutputBox.Text) ? OutputBox.Text : (_files.Count > 0 ? Path.GetDirectoryName(_files[0]) : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            var folder = DialogHelpers.PickFolder(this, "选择压缩后图片的保存位置", initial);
            if (!string.IsNullOrEmpty(folder)) OutputBox.Text = folder;
        }

        private async void StartButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isRunning)
            {
                _cts?.Cancel();
                return;
            }
            ErrorText.Visibility = Visibility.Collapsed;
            ResultPanel.Visibility = Visibility.Collapsed;
            if (_files.Count == 0)
            {
                ShowError("请先添加要压缩的图片。");
                return;
            }
            var output = OutputBox.Text.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(output))
            {
                ShowError("请选择输出文件夹。");
                return;
            }
            int maxDimension = 0;
            if (MaxSizeCombo.SelectedItem is ComboBoxItem item) int.TryParse(item.Tag as string, out maxDimension);
            var quality = (int)QualitySlider.Value;

            SetRunning(true);
            ProgressPanel.Visibility = Visibility.Visible;
            CompressProgress.Value = 0;
            StatusText.Text = "准备压缩...";
            _cts = new CancellationTokenSource();
            var progress = new Progress<OperationProgress>(p =>
            {
                CompressProgress.Value = Math.Max(0, Math.Min(100, p.Percent));
                StatusText.Text = p.Message;
            });
            try
            {
                var options = new ImageCompressionOptions
                {
                    InputFiles = _files.ToList(),
                    OutputDirectory = output,
                    Quality = quality,
                    MaxDimension = maxDimension,
                };
                var result = await ImageCompressor.CompressAsync(options, progress, _cts.Token);
                CompressProgress.Value = 100;
                StatusText.Text = "图片压缩完成";
                ShowResult(result, output);
            }
            catch (OperationCanceledException)
            {
                StatusText.Text = "已取消压缩";
                ProgressPanel.Visibility = Visibility.Collapsed;
                MessageDialog.Info(this, "图片压缩", "已取消压缩操作，未完成的输出文件可能已被清理。");
            }
            catch (Exception ex)
            {
                StatusText.Text = "压缩失败";
                ShowError("图片压缩失败：" + ex.Message);
            }
            finally
            {
                SetRunning(false);
                _cts?.Dispose();
                _cts = null;
                if (_closeAfterCancel) Close();
            }
        }

        private void ShowResult(ImageCompressionResult result, string outputDir)
        {
            if (result.Succeeded == 0)
            {
                ResultPanel.Visibility = Visibility.Collapsed;
                ShowError(result.Failed > 0 ? "没有图片压缩成功。\n" + string.Join("\n", result.Errors.Take(5)) : "没有可压缩的图片。");
                return;
            }
            var saved = result.OriginalBytes > 0 ? Math.Max(0, 1.0 - (double)result.OutputBytes / result.OriginalBytes) * 100.0 : 0;
            ResultSummary.Text = $"✓ 压缩完成：成功 {result.Succeeded} 张" + (result.Failed > 0 ? $"，失败 {result.Failed} 张" : "");
            var detail = $"大小：{FormatUtils.FormatSize(result.OriginalBytes)} → {FormatUtils.FormatSize(result.OutputBytes)}，节省 {saved:0.0}%";
            if (result.Failed > 0) detail += "\n失败原因：" + string.Join("；", result.Errors.Take(3));
            ResultDetail.Text = detail;
            ResultPanel.Tag = outputDir;
            ResultPanel.Visibility = Visibility.Visible;
            ErrorText.Visibility = Visibility.Collapsed;
        }

        private void SetRunning(bool running)
        {
            _isRunning = running;
            StartButton.Content = running ? "停止压缩" : "开始压缩";
            CancelButton.IsEnabled = !running;
            FilesList.IsEnabled = !running;
            OutputBox.IsEnabled = !running;
            QualitySlider.IsEnabled = !running;
            MaxSizeCombo.IsEnabled = !running;
            if (running) ProgressPanel.Visibility = Visibility.Visible;
        }

        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
        }

        private void OpenOutput_Click(object sender, RoutedEventArgs e)
        {
            if (ResultPanel.Tag is string dir) DialogHelpers.OpenDirectory(dir);
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isRunning)
            {
                _closeAfterCancel = true;
                _cts?.Cancel();
                return;
            }
            Close();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (_isRunning)
            {
                _closeAfterCancel = true;
                _cts?.Cancel();
                e.Cancel = true;
            }
            base.OnClosing(e);
        }
    }
}
