using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ZipKeeper.Helpers;
using ZipKeeper.Models;
using ZipKeeper.Services;

namespace ZipKeeper.Dialogs
{
    public partial class VideoCompressDialog : Window
    {
        private CancellationTokenSource? _cts;
        private bool _isRunning;
        private bool _closeAfterCancel;
        private string? _outputPath;
        private string _lastAutoOutput = "";

        public VideoCompressDialog(IEnumerable<string>? initialFiles = null)
        {
            InitializeComponent();
            PresetCombo.ItemsSource = MediaToolsService.VideoPresets;
            PresetCombo.DisplayMemberPath = "Name";
            PresetCombo.SelectedIndex = 1;
            PresetCombo.SelectionChanged += (_, _) => UpdatePresetDescription();
            UpdatePresetDescription();
            var first = initialFiles?.FirstOrDefault(f => File.Exists(f));
            if (!string.IsNullOrEmpty(first))
            {
                InputBox.Text = first;
            }
            RefreshToolState();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void UpdatePresetDescription()
        {
            var preset = PresetCombo.SelectedItem as VideoPreset;
            PresetDescription.Text = preset != null ? preset.Description + " · 输出 MP4（H.264 + AAC）" : "";
        }

        private void RefreshToolState()
        {
            var ffmpeg = MediaToolsService.FindFfmpeg();
            if (ffmpeg == null)
            {
                MissingPanel.Visibility = Visibility.Visible;
                DetectedPanel.Visibility = Visibility.Collapsed;
                StartButton.IsEnabled = false;
            }
            else
            {
                MissingPanel.Visibility = Visibility.Collapsed;
                DetectedPanel.Visibility = Visibility.Visible;
                ToolStatusText.Text = "内置视频压缩引擎已就绪（FFmpeg · H.264 / AAC），本地离线处理，不会上传文件。";
                StartButton.IsEnabled = !_isRunning;
            }
        }

        private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateDefaultOutput();
        }

        private void UpdateDefaultOutput()
        {
            var input = InputBox.Text.Trim().Trim('"');
            if (input.Length == 0 || !File.Exists(input)) return;
            if (string.IsNullOrWhiteSpace(OutputBox.Text) || string.Equals(OutputBox.Text, _lastAutoOutput, StringComparison.OrdinalIgnoreCase))
            {
                var dir = Path.GetDirectoryName(input) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                var name = Path.GetFileNameWithoutExtension(input) + "_compressed.mp4";
                _lastAutoOutput = Path.Combine(dir, name);
                OutputBox.Text = _lastAutoOutput;
            }
        }

        private void BrowseInput_Click(object sender, RoutedEventArgs e)
        {
            var file = DialogHelpers.PickFile(this, "选择要压缩的视频",
                "视频文件 (*.mp4;*.mov;*.mkv;*.avi;*.wmv;*.flv;*.webm;*.m4v;*.ts;*.mpg;*.mpeg)|*.mp4;*.mov;*.mkv;*.avi;*.wmv;*.flv;*.webm;*.m4v;*.ts;*.mpg;*.mpeg|所有文件 (*.*)|*.*");
            if (string.IsNullOrEmpty(file)) return;
            OutputBox.Text = "";
            InputBox.Text = file;
            UpdateDefaultOutput();
            ResultPanel.Visibility = Visibility.Collapsed;
            ErrorText.Visibility = Visibility.Collapsed;
        }

        private void BrowseOutput_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "选择输出视频文件",
                Filter = "MP4 视频 (*.mp4)|*.mp4",
                DefaultExt = ".mp4",
                OverwritePrompt = true,
                FileName = !string.IsNullOrWhiteSpace(OutputBox.Text) ? Path.GetFileName(OutputBox.Text) : "output_compressed.mp4",
            };
            var initialDir = Path.GetDirectoryName(OutputBox.Text.Trim());
            if (!string.IsNullOrEmpty(initialDir) && Directory.Exists(initialDir)) dialog.InitialDirectory = initialDir;
            if (dialog.ShowDialog(this) == true) OutputBox.Text = dialog.FileName;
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

            var ffmpeg = MediaToolsService.FindFfmpeg();
            if (ffmpeg == null)
            {
                RefreshToolState();
                return;
            }
            var input = InputBox.Text.Trim().Trim('"');
            var output = OutputBox.Text.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(input) || !File.Exists(input))
            {
                ShowError("请选择一个存在的视频文件。");
                return;
            }
            if (string.IsNullOrWhiteSpace(output))
            {
                ShowError("请指定输出文件路径。");
                return;
            }
            try { output = Path.GetFullPath(output); }
            catch (Exception ex) { ShowError("输出路径无效：" + ex.Message); return; }
            if (!output.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                ShowError("输出文件扩展名必须为 .mp4。");
                return;
            }
            if (string.Equals(Path.GetFullPath(input), output, StringComparison.OrdinalIgnoreCase))
            {
                ShowError("输出文件不能与输入视频相同，请更换输出文件名。");
                return;
            }
            if (File.Exists(output) && !MessageDialog.Confirm(this, "覆盖文件", $"“{Path.GetFileName(output)}”已经存在，是否覆盖？", "覆盖"))
                return;
            var preset = PresetCombo.SelectedItem as VideoPreset;
            if (preset == null) return;

            SetRunning(true);
            ProgressPanel.Visibility = Visibility.Visible;
            CompressProgress.Value = 0;
            PercentText.Text = "0%";
            StatusText.Text = "正在分析视频信息...";
            _cts = new CancellationTokenSource();
            _closeAfterCancel = false;
            var progress = new Progress<OperationProgress>(p =>
            {
                CompressProgress.Value = Math.Max(0, Math.Min(100, p.Percent));
                PercentText.Text = p.Percent >= 0 ? p.Percent + "%" : "";
                StatusText.Text = p.Message;
            });
            try
            {
                var duration = await MediaToolsService.GetVideoDurationAsync(input, ffmpeg, _cts.Token);
                var result = await MediaToolsService.CompressVideoAsync(input, output, preset, ffmpeg, duration, progress, _cts.Token);
                CompressProgress.Value = 100;
                PercentText.Text = "100%";
                StatusText.Text = "视频压缩完成";
                _outputPath = result.OutputPath;
                var saved = result.InputBytes > 0 ? Math.Max(0, 1.0 - (double)result.OutputBytes / result.InputBytes) * 100.0 : 0;
                ResultSummary.Text = "✓ 压缩完成";
                ResultDetail.Text = $"大小：{FormatUtils.FormatSize(result.InputBytes)} → {FormatUtils.FormatSize(result.OutputBytes)}，节省 {saved:0.0}%\n输出：{result.OutputPath}";
                ResultPanel.Visibility = Visibility.Visible;
            }
            catch (OperationCanceledException)
            {
                StatusText.Text = "已取消压缩";
                ProgressPanel.Visibility = Visibility.Collapsed;
                if (!_closeAfterCancel) MessageDialog.Info(this, "视频压缩", "已取消视频压缩。");
            }
            catch (Exception ex)
            {
                StatusText.Text = "压缩失败";
                ShowError("视频压缩失败：" + ex.Message);
            }
            finally
            {
                SetRunning(false);
                _cts?.Dispose();
                _cts = null;
                if (_closeAfterCancel) Close();
            }
        }

        private void SetRunning(bool running)
        {
            _isRunning = running;
            StartButton.Content = running ? "停止压缩" : "开始压缩";
            StartButton.IsEnabled = running || MediaToolsService.FindFfmpeg() != null;
            CancelButton.IsEnabled = !running;
            InputBox.IsEnabled = !running;
            OutputBox.IsEnabled = !running;
            PresetCombo.IsEnabled = !running;
            if (running) ProgressPanel.Visibility = Visibility.Visible;
        }

        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
        }

        private void OpenOutput_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(_outputPath)) DialogHelpers.RevealInExplorer(_outputPath);
        }

        private void PlayOutput_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_outputPath) || !File.Exists(_outputPath)) return;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_outputPath) { UseShellExecute = true }); }
            catch (Exception ex) { MessageDialog.Warn(this, "播放视频", "无法打开视频：" + ex.Message); }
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
