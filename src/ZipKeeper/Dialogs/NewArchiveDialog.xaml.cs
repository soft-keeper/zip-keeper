using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZipKeeper.Dialogs
{
    public partial class NewArchiveDialog : Window
    {
        private readonly ObservableCollection<string> _sources = new ObservableCollection<string>();
        private readonly string? _suggestedArchivePath;

        public string ArchivePath { get; private set; } = "";
        public string Format { get; private set; } = "zip";
        public int Level { get; private set; } = 5;
        public string? Password { get; private set; }
        public bool EncryptNames { get; private set; }
        public List<string> Sources { get; private set; } = new List<string>();
        public bool OpenAfterCreate { get; private set; } = true;

        public NewArchiveDialog(IEnumerable<string>? initialSources = null, string? suggestedArchivePath = null, string? suggestedFileName = null)
        {
            InitializeComponent();
            _suggestedArchivePath = suggestedArchivePath;
            SourcesList.ItemsSource = _sources;
            if (initialSources != null)
            {
                foreach (var source in initialSources.Where(s => !string.IsNullOrWhiteSpace(s))) AddSource(source);
            }

            if (!string.IsNullOrWhiteSpace(suggestedArchivePath))
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(suggestedArchivePath));
                if (!string.IsNullOrEmpty(dir)) DirectoryBox.Text = dir;
                FileNameBox.Text = Path.GetFileNameWithoutExtension(suggestedArchivePath);
            }
            else
            {
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                DirectoryBox.Text = Directory.Exists(docs) ? docs : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrWhiteSpace(suggestedFileName)) FileNameBox.Text = suggestedFileName;
                else if (_sources.Count == 1)
                {
                    var leaf = Path.GetFileName(_sources[0].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    FileNameBox.Text = string.IsNullOrWhiteSpace(leaf) ? "新建压缩包" : leaf;
                }
                else FileNameBox.Text = "新建压缩包";
            }

            FormatCombo.SelectionChanged += FormatCombo_SelectionChanged;
            UpdateFormatHints();
            Loaded += (_, _) =>
            {
                FileNameBox.Focus();
                FileNameBox.SelectAll();
            };
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private string CurrentFormat => (FormatCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "zip";

        private static readonly string[] KnownArchiveExtensions = { ".tar.gz", ".tar.bz2", ".tar.xz", ".tgz", ".zip", ".7z", ".rar", ".tar", ".gz" };

        private static string StripKnownArchiveExtension(string name)
        {
            var lower = name.ToLowerInvariant();
            foreach (var ext in KnownArchiveExtensions)
            {
                if (lower.EndsWith(ext, StringComparison.Ordinal) && name.Length > ext.Length)
                    return name.Substring(0, name.Length - ext.Length);
            }
            return name;
        }

        private void UpdateFormatHints()
        {
            var format = CurrentFormat;
            var supportsPassword = format == "zip" || format == "7z";
            PasswordBox.IsEnabled = supportsPassword;
            ConfirmPasswordBox.IsEnabled = supportsPassword;
            EncryptNamesCheck.IsEnabled = format == "7z";
            if (format != "7z") EncryptNamesCheck.IsChecked = false;
            if (!supportsPassword)
            {
                PasswordBox.Password = "";
                ConfirmPasswordBox.Password = "";
            }
            PasswordHint.Text = format switch
            {
                "zip" => "密码（选填，AES-256 加密）　·　确认密码",
                "7z" => "密码（选填，AES-256 加密）　·　确认密码",
                _ => "所选格式不支持密码保护",
            };
            ErrorText.Visibility = Visibility.Collapsed;
        }

        private void AddSource(string path)
        {
            try
            {
                var full = Path.GetFullPath(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!File.Exists(full) && !Directory.Exists(full)) return;
                if (!_sources.Any(s => string.Equals(s, full, StringComparison.OrdinalIgnoreCase)))
                {
                    if (Directory.Exists(full) && _sources.Any(s => full.StartsWith(s.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)))
                        return;
                    _sources.Add(full);
                }
            }
            catch
            {
                // Ignore paths that cannot be normalized.
            }
        }

        private void AddFilesButton_Click(object sender, RoutedEventArgs e)
        {
            var files = DialogHelpers.PickFiles(this, "选择要压缩的文件", "所有文件 (*.*)|*.*");
            if (files.Length == 0) return;
            foreach (var file in files) AddSource(file);
            UpdateDefaultNameFromSources();
        }

        private void AddFolderButton_Click(object sender, RoutedEventArgs e)
        {
            var initial = _sources.Count > 0 ? Path.GetDirectoryName(_sources[0]) : DirectoryBox.Text;
            var folder = DialogHelpers.PickFolder(this, "选择要压缩的文件夹", initial);
            if (string.IsNullOrEmpty(folder)) return;
            AddSource(folder);
            UpdateDefaultNameFromSources();
        }

        private void RemoveButton_Click(object sender, RoutedEventArgs e)
        {
            var selected = SourcesList.SelectedItems.Cast<string>().ToList();
            foreach (var item in selected) _sources.Remove(item);
        }

        private void UpdateDefaultNameFromSources()
        {
            if (_sources.Count == 1 && (string.IsNullOrWhiteSpace(FileNameBox.Text) || FileNameBox.Text == "新建压缩包"))
            {
                var leaf = Path.GetFileName(_sources[0].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.IsNullOrWhiteSpace(leaf)) FileNameBox.Text = StripKnownArchiveExtension(leaf);
            }
        }

        private void SourcesList_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void SourcesList_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            {
                foreach (var path in paths) AddSource(path);
                UpdateDefaultNameFromSources();
            }
        }

        private void FormatCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateFormatHints();
        }

        private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        {
            ErrorText.Visibility = Visibility.Collapsed;
        }

        private void BrowseDirectoryButton_Click(object sender, RoutedEventArgs e)
        {
            var initial = Directory.Exists(DirectoryBox.Text) ? DirectoryBox.Text : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var folder = DialogHelpers.PickFolder(this, "选择压缩包保存位置", initial);
            if (!string.IsNullOrEmpty(folder)) DirectoryBox.Text = folder;
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            ErrorText.Visibility = Visibility.Collapsed;
            if (_sources.Count == 0)
            {
                ShowError("请至少添加一个要压缩的文件或文件夹。");
                return;
            }
            var name = FileNameBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                ShowError("请输入压缩包文件名。");
                FileNameBox.Focus();
                return;
            }
            name = StripKnownArchiveExtension(name);
            var invalidChars = Path.GetInvalidFileNameChars();
            if (name.Length == 0 || name == "." || name == ".." || name.EndsWith(" ") || name.EndsWith(".") || name.IndexOfAny(invalidChars) >= 0)
            {
                ShowError("文件名无效，不能包含 : \\ / * ? \" < > | 等字符，也不能以点或空格结尾。");
                FileNameBox.Focus();
                return;
            }
            var dir = DirectoryBox.Text.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(dir))
            {
                ShowError("请选择压缩包保存位置。");
                return;
            }
            try
            {
                dir = Path.GetFullPath(dir);
            }
            catch (Exception ex)
            {
                ShowError("保存位置无效：" + ex.Message);
                return;
            }

            var format = CurrentFormat;
            var extension = format switch
            {
                "7z" => ".7z",
                "tar" => ".tar",
                "tar.gz" => ".tar.gz",
                _ => ".zip",
            };
            var target = Path.Combine(dir, name + extension);

            string? password = null;
            if (format == "zip" || format == "7z")
            {
                if (PasswordBox.Password != ConfirmPasswordBox.Password)
                {
                    ShowError("两次输入的密码不一致，请重新输入。");
                    ConfirmPasswordBox.Focus();
                    return;
                }
                if (!string.IsNullOrEmpty(PasswordBox.Password))
                {
                    if (format == "zip" && PasswordBox.Password.Any(c => c > 127))
                    {
                        ShowError("ZIP AES 加密仅支持 ASCII 密码（英文、数字和常见符号），请改用 7Z 格式或修改密码。");
                        PasswordBox.Focus();
                        return;
                    }
                    password = PasswordBox.Password;
                }
            }

            if (File.Exists(target))
            {
                if (!MessageDialog.Confirm(this, "文件已存在", $"“{Path.GetFileName(target)}”已经存在。\n要继续并覆盖这个文件吗？", "覆盖", danger: false))
                    return;
            }
            try
            {
                Directory.CreateDirectory(dir);
            }
            catch (Exception ex)
            {
                ShowError("无法创建保存目录：" + ex.Message);
                return;
            }

            ArchivePath = target;
            Format = format;
            Level = int.TryParse((LevelCombo.SelectedItem as ComboBoxItem)?.Tag as string, out var level) ? level : 5;
            Password = password;
            EncryptNames = format == "7z" && EncryptNamesCheck.IsChecked == true;
            Sources = _sources.ToList();
            OpenAfterCreate = OpenAfterCheck.IsChecked == true;
            DialogResult = true;
            Close();
        }

        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
