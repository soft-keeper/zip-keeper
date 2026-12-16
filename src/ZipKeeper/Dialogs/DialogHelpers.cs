using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using WinForms = System.Windows.Forms;
using Win32 = Microsoft.Win32;

namespace ZipKeeper.Dialogs
{
    public static class DialogHelpers
    {
        private sealed class WindowWrapper : WinForms.IWin32Window
        {
            public IntPtr Handle { get; }
            public WindowWrapper(IntPtr handle) { Handle = handle; }
        }

        public static string? PickFolder(Window? owner, string title, string? initialDirectory = null)
        {
            using var dialog = new WinForms.FolderBrowserDialog
            {
                Description = title,
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
            };
            if (!string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory))
                dialog.SelectedPath = initialDirectory;
            WinForms.DialogResult result;
            if (owner != null)
            {
                var handle = new WindowInteropHelper(owner).Handle;
                result = handle != IntPtr.Zero ? dialog.ShowDialog(new WindowWrapper(handle)) : dialog.ShowDialog();
            }
            else
            {
                result = dialog.ShowDialog();
            }
            return result == WinForms.DialogResult.OK ? dialog.SelectedPath : null;
        }

        public static string? PickFile(Window? owner, string title, string filter, string? initialDirectory = null)
        {
            var dialog = new Win32.OpenFileDialog
            {
                Title = title,
                Filter = filter,
                CheckFileExists = true,
                Multiselect = false,
            };
            if (!string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory))
                dialog.InitialDirectory = initialDirectory;
            return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        }

        public static string[] PickFiles(Window? owner, string title, string filter, string? initialDirectory = null)
        {
            var dialog = new Win32.OpenFileDialog
            {
                Title = title,
                Filter = filter,
                CheckFileExists = true,
                Multiselect = true,
            };
            if (!string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory))
                dialog.InitialDirectory = initialDirectory;
            return dialog.ShowDialog(owner) == true ? dialog.FileNames : Array.Empty<string>();
        }

        /// <summary>Returns the display base name of an archive, stripping double extensions such as .tar.gz.</summary>
        public static string GetArchiveBaseName(string archivePath)
        {
            var fileName = Path.GetFileName(archivePath);
            var lower = fileName.ToLowerInvariant();
            foreach (var suffix in new[] { ".tar.gz", ".tar.bz2", ".tar.xz" })
            {
                if (lower.EndsWith(suffix, StringComparison.Ordinal) && fileName.Length > suffix.Length)
                    return fileName.Substring(0, fileName.Length - suffix.Length);
            }
            return Path.GetFileNameWithoutExtension(fileName);
        }

        public static void RevealInExplorer(string fileOrDirectory)
        {
            try
            {
                if (File.Exists(fileOrDirectory) || Directory.Exists(fileOrDirectory))
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{fileOrDirectory}\"") { UseShellExecute = true });
                }
            }
            catch
            {
                // Explorer integration is optional.
            }
        }

        public static void OpenDirectory(string directory)
        {
            try
            {
                if (Directory.Exists(directory))
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{directory}\"") { UseShellExecute = true });
            }
            catch
            {
                // Opening Explorer is optional.
            }
        }

        public static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // Opening a browser is optional.
            }
        }
    }
}
