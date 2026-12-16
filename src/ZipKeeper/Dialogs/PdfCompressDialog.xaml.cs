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
    public partial class PdfCompressDialog : Window
    {
        private CancellationTokenSource? _cts;
        private bool _isRunning;
        private bool _closeAfterCancel;
        private string? _outputPath;
        private string _lastAutoOutput = "";

        public PdfCompressDialog(IEnumerable<string>? initialFiles = null)
        {
            InitializeComponent();
            PresetCombo.ItemsSource = MediaToolsService.PdfPresets;
            PresetCombo.DisplayMemberPath = "Name";
            PresetCombo.SelectedIndex = 0;
            PresetCombo.SelectionChanged += (_, _) => UpdatePresetDescription();
            UpdatePresetDescription();
            var first = initialFiles?.FirstOrDefault(f => File.Exists(f));
            if (!string.IsNullOrEmpty(first)) InputBox.Text = first;
            RefreshToolState();
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void UpdatePresetDescription()
        {
            var preset = PresetCombo.SelectedItem as PdfPreset;
            PresetDescription.Text = preset != null ? preset.Description : "";
        }

        private void RefreshToolState()
        {
            var qpdf = MediaToolsService.FindQpdf();
            if (qpdf == null)
            {
                MissingPanel.Visibility = Visibility.Visible;
                DetectedPanel.Visibility = Visibility.Collapsed;
                StartButton.IsEnabled = false;
            }
            else
            {
                MissingPanel.Visibility = Visibility.Collapsed;
                DetectedPanel.Visibility = Visibility.Visible;
                ToolStatusText.Text = "内置 PDF 压缩引擎已就绪（qpdf），本地离线处理，不会上传文件。";
                StartButton.IsEnabled = !_isRunning;
            }
        }

        private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateDefaultOutput();
        }

        private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            ErrorText.Visibility = Visibility.Collapsed;
        }

        private void UpdateDefaultOutput()
        {
            var input = InputBox.Text.Trim().Trim('"');
            if (input.Length == 0 || !File.Exists(input)) return;
            if (string.IsNullOrWhiteSpace(OutputBox.Text) || string.Equals(OutputBox.Text, _lastAutoOutput, StringComparison.OrdinalIgnoreCase))
            {
                var dir = Path.GetDirectoryName(input) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                _lastAutoOutput = Path.Combine(dir, Path.GetFileNameWithoutExtension(input) + "_compressed.pdf");
                OutputBox.Text = _lastAutoOutput;
            }
        }

        private void BrowseInput_Click(object sender, RoutedEventArgs e)
        {
            var file = DialogHelpers.PickFile(this, "选择要压缩的 PDF 文件", "PDF 文档 (*.pdf)|*.pdf");
            if (string.IsNullOrEmpty(file)) return;
            OutputBox.Text = "";
            PasswordBox.Password = "";
            InputBox.Text = file;
            UpdateDefaultOutput();
            ResultPanel.Visibility = Visibility.Collapsed;
            ErrorText.Visibility = Visibility.Collapsed;
        }

        private void BrowseOutput_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "选择输出 PDF 文件",
                Filter = "PDF 文档 (*.pdf)|*.pdf",
                DefaultExt = ".pdf",
                OverwritePrompt = true,
                FileName = !string.IsNullOrWhiteSpace(OutputBox.Text) ? Path.GetFileName(OutputBox.Text) : "output_compressed.pdf",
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
            var qpdf = MediaToolsService.FindQpdf();
            if (qpdf == null)
            {
                RefreshToolState();
                return;
            }
            var input = InputBox.Text.Trim().Trim('"');
            var output = OutputBox.Text.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(input) || !File.Exists(input))
            {
                ShowError("请选择一个存在的 PDF 文件。");
                return;
            }
            if (string.IsNullOrWhiteSpace(output))
            {
                ShowError("请指定输出文件路径。");
                return;
            }
            try { output = Path.GetFullPath(output); }
            catch (Exception ex) { ShowError("输出路径无效：" + ex.Message); return; }
            if (!output.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                ShowError("输出文件扩展名必须为 .pdf。");
                return;
            }
            if (string.Equals(Path.GetFullPath(input), output, StringComparison.OrdinalIgnoreCase))
            {
                ShowError("输出文件不能与输入 PDF 相同，请更换输出文件名。");
                return;
            }
            if (File.Exists(output) && !MessageDialog.Confirm(this, "覆盖文件", $"“{Path.GetFileName(output)}”已经存在，是否覆盖？", "覆盖"))
                return;
            var preset = PresetCombo.SelectedItem as PdfPreset;
            if (preset == null) return;

            SetRunning(true);
            ProgressPanel.Visibility = Visibility.Visible;
            CompressProgress.Value = 12;
            StatusText.Text = "正在压缩 PDF...";
            _cts = new CancellationTokenSource();
            _closeAfterCancel = false;
            var progress = new Progress<OperationProgress>(p =>
            {
                CompressProgress.Value = Math.Max(0, Math.Min(100, p.Percent));
                StatusText.Text = p.Message;
            });
            try
            {
                var password = PasswordBox.Password;
                var result = await MediaToolsService.CompressPdfAsync(input, output, preset, qpdf, string.IsNullOrEmpty(password) ? null : password, progress, _cts.Token);
                CompressProgress.Value = 100;
                StatusText.Text = "PDF 压缩完成";
                _outputPath = result.OutputPath;
                var saved = result.InputBytes > 0 ? Math.Max(0, 1.0 - (double)result.OutputBytes / result.InputBytes) * 100.0 : 0;
                ResultSummary.Text = result.OutputBytes < result.InputBytes ? "✓ 压缩完成" : "✓ 处理完成";
                ResultDetail.Text = $"大小：{FormatUtils.FormatSize(result.InputBytes)} → {FormatUtils.FormatSize(result.OutputBytes)}，节省 {saved:0.0}%\n输出：{result.OutputPath}";
                if (result.OutputBytes >= result.InputBytes)
                    ResultDetail.Text += "\n提示：此 PDF 已较充分压缩，体积未进一步减小，已保留原文件内容。可尝试“平衡压缩”或“强力压缩”。";
                ResultPanel.Visibility = Visibility.Visible;
            }
            catch (PdfPasswordException ex)
            {
                StatusText.Text = "需要密码";
                ProgressPanel.Visibility = Visibility.Collapsed;
                ShowError(ex.Message + " 请在“PDF 打开密码”中输入后重试。");
                PasswordBox.Focus();
            }
            catch (OperationCanceledException)
            {
                StatusText.Text = "已取消压缩";
                ProgressPanel.Visibility = Visibility.Collapsed;
                if (!_closeAfterCancel) MessageDialog.Info(this, "PDF 压缩", "已取消 PDF 压缩。");
            }
            catch (Exception ex)
            {
                StatusText.Text = "压缩失败";
                ShowError("PDF 压缩失败：" + ex.Message);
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
            StartButton.IsEnabled = running || MediaToolsService.FindQpdf() != null;
            CancelButton.IsEnabled = !running;
            InputBox.IsEnabled = !running;
            OutputBox.IsEnabled = !running;
            PresetCombo.IsEnabled = !running;
            PasswordBox.IsEnabled = !running;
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

        private void OpenPdf_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_outputPath) || !File.Exists(_outputPath)) return;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_outputPath) { UseShellExecute = true }); }
            catch (Exception ex) { MessageDialog.Warn(this, "打开 PDF", "无法打开 PDF：" + ex.Message); }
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
