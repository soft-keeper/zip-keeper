using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ZipKeeper.Dialogs;
using ZipKeeper.Helpers;
using ZipKeeper.Models;
using ZipKeeper.Services;
using VBFileIO = Microsoft.VisualBasic.FileIO;

namespace ZipKeeper
{
    public partial class MainWindow : Window
    {
        private enum BrowseMode { FileSystem, Archive }
        private enum ViewMode { Details, Icons, Compact }

        private sealed class LocationState
        {
            public BrowseMode Mode { get; set; }
            public string ArchivePath { get; set; } = "";
            public string ArchiveFolder { get; set; } = "";
            public string FsFolder { get; set; } = "";
        }

        private sealed class DelegatingProgress : IProgress<OperationProgress>
        {
            private readonly Action<OperationProgress> _handler;
            public DelegatingProgress(Action<OperationProgress> handler) { _handler = handler; }
            public void Report(OperationProgress value) => _handler(value);
        }

        private readonly SevenZipService _zip = new SevenZipService();
        private readonly AppSettings _settings;
        private readonly StartupCommand _startupCommand;
        private readonly ObservableCollection<BrowserItem> _items = new ObservableCollection<BrowserItem>();
        private readonly ObservableCollection<FolderNode> _treeRoots = new ObservableCollection<FolderNode>();
        private readonly Stack<LocationState> _backStack = new Stack<LocationState>();
        private readonly Stack<LocationState> _forwardStack = new Stack<LocationState>();
        private readonly DispatcherTimer _searchTimer;
        private readonly DispatcherTimer _toastTimer;
        private readonly ListBox[] _lists;

        private BrowseMode _mode = BrowseMode.FileSystem;
        private ViewMode _viewMode = ViewMode.Details;
        private ArchiveListing? _listing;
        private string _archivePath = "";
        private string _archivePassword = "";
        private string _archiveFolder = "";
        private string _fsFolder = "";
        private string _searchQuery = "";
        private bool _searchRecursive;
        private bool _searchCaseSensitive;
        private bool _searchActive;
        private string _sortKey = "Name";
        private bool _sortAscending = true;
        private BrowserItem? _selectedItem;
        private List<BrowserItem> _selectedItems = new List<BrowserItem>();
        private List<BrowserItem> _currentBaseItems = new List<BrowserItem>();
        private bool _suppressSelection;
        private bool _suppressTreeNav;
        private bool _suppressSearchTextChanged;
        private CancellationTokenSource? _busyCts;
        private bool _detailsCollapsed;
        private bool _initialized;
        private ContextMenu _itemContextMenu = null!;
        private MenuItem _ctxOpen = null!, _ctxExtractHere = null!, _ctxExtractFolder = null!, _ctxExtract = null!, _ctxRename = null!, _ctxDelete = null!, _ctxZip = null!, _ctxCopyPath = null!, _ctxLocate = null!;

        public MainWindow(StartupCommand? command = null)
        {
            InitializeComponent();
            _startupCommand = command ?? new StartupCommand();
            _settings = SettingsService.Load();
            _searchRecursive = _settings.RecursiveSearch;
            _searchCaseSensitive = _settings.CaseSensitiveSearch;

            _lists = new[] { DetailsList, IconList, CompactList };
            DetailsList.ItemsSource = _items;
            IconList.ItemsSource = _items;
            CompactList.ItemsSource = _items;
            FolderTree.ItemsSource = _treeRoots;

            _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); ApplySearchFromBox(false); };
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.4) };
            _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); ToastBorder.Visibility = Visibility.Collapsed; };

            BuildItemContextMenu();
            BuildFolderTree();
            UpdateSortIndicators();
            UpdateViewVisibility();
            UpdatePathAndTitle();
            UpdateNavigationButtons();

            SourceInitialized += OnSourceInitialized;

            var workArea = SystemParameters.WorkArea;
            MinWidth = Math.Min(1040, Math.Max(760, workArea.Width - 16));
            MinHeight = Math.Min(620, Math.Max(500, workArea.Height - 16));
            Width = Math.Min(1240, Math.Max(MinWidth, workArea.Width - 12));
            Height = Math.Min(900, Math.Max(MinHeight, workArea.Height - 12));
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        // ====================================================================== startup / shutdown

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MinMaxInfo
        {
            public NativePoint Reserved;
            public NativePoint MaxSize;
            public NativePoint MaxPosition;
            public NativePoint MinTrackSize;
            public NativePoint MaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect Work;
            public uint Flags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo info);

        private const int WmGetMinMaxInfo = 0x0024;

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                var preference = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref preference, sizeof(int));
                HwndSource.FromHwnd(hwnd)?.AddHook(WindowMessageHook);
            }
            catch
            {
                // Rounded corners and custom maximize bounds are best-effort enhancements.
            }
        }

        /// <summary>
        /// Keeps a maximized borderless window inside the monitor work area so the taskbar
        /// remains visible and the status bar is not pushed underneath it.
        /// </summary>
        private IntPtr WindowMessageHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WmGetMinMaxInfo) return IntPtr.Zero;
            try
            {
                var monitor = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
                if (monitor == IntPtr.Zero) return IntPtr.Zero;
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                if (!GetMonitorInfo(monitor, ref info)) return IntPtr.Zero;
                var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
                var workWidth = info.Work.Right - info.Work.Left;
                var workHeight = info.Work.Bottom - info.Work.Top;
                var dpi = VisualTreeHelper.GetDpi(this);
                mmi.MaxPosition.X = info.Work.Left - info.Monitor.Left;
                mmi.MaxPosition.Y = info.Work.Top - info.Monitor.Top;
                mmi.MaxSize.X = workWidth;
                mmi.MaxSize.Y = workHeight;
                mmi.MinTrackSize.X = (int)Math.Round(Math.Min(MinWidth, workWidth / Math.Max(1.0, dpi.DpiScaleX)) * dpi.DpiScaleX);
                mmi.MinTrackSize.Y = (int)Math.Round(Math.Min(MinHeight, workHeight / Math.Max(1.0, dpi.DpiScaleY)) * dpi.DpiScaleY);
                mmi.MaxTrackSize.X = Math.Max(workWidth, mmi.MinTrackSize.X);
                mmi.MaxTrackSize.Y = Math.Max(workHeight, mmi.MinTrackSize.Y);
                Marshal.StructureToPtr(mmi, lParam, true);
                handled = true;
            }
            catch
            {
                // Fall back to Windows' default handling.
            }
            return IntPtr.Zero;
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (_initialized) return;
            _initialized = true;
            UpdateAdvancedMenuState();
            UpdateViewMenuChecks();
            UpdateItemContextMenu();
            await InitializeStartupAsync();
        }

        private async Task InitializeStartupAsync()
        {
            try
            {
                if (_startupCommand.Action == StartupAction.OpenPath)
                {
                    var startupPath = _startupCommand.Path;
                    if (!string.IsNullOrWhiteSpace(startupPath))
                    {
                        if (Directory.Exists(startupPath))
                        {
                            NavigateToFsFolder(startupPath!, false);
                            return;
                        }
                        if (File.Exists(startupPath) && FormatUtils.IsOpenableArchive(startupPath!))
                        {
                            if (await OpenArchiveAsync(startupPath!)) return;
                        }
                        else if (File.Exists(startupPath))
                        {
                            OpenWithShell(startupPath!);
                        }
                    }
                }
                else if (_startupCommand.Action != StartupAction.Default)
                {
                    if (await TryRunStartupActionAsync()) return;
                }

                if (_settings.RestoreLastLocation && !string.IsNullOrWhiteSpace(_settings.LastArchivePath) &&
                    File.Exists(_settings.LastArchivePath) && FormatUtils.IsOpenableArchive(_settings.LastArchivePath!))
                {
                    if (await OpenArchiveAsync(_settings.LastArchivePath!, silent: true)) return;
                }

                NavigateToFsFolder(GetDefaultStartFolder(), false);
            }
            catch (Exception ex)
            {
                ShowToast("初始化失败：" + ex.Message, true);
                try { NavigateToFsFolder(GetDefaultStartFolder(), false); } catch { /* ignore */ }
            }
        }

        private async Task<bool> TryRunStartupActionAsync()
        {
            switch (_startupCommand.Action)
            {
                case StartupAction.ExtractHere:
                case StartupAction.ExtractFolder:
                    return await RunStartupArchiveExtractAsync(_startupCommand.Path, _startupCommand.Action == StartupAction.ExtractFolder);
                case StartupAction.ExtractTo:
                    return await RunStartupExtractToAsync(_startupCommand.Path);
                case StartupAction.Compress:
                    return await RunStartupCompressAsync(_startupCommand.Paths.Count > 0
                        ? _startupCommand.Paths
                        : new List<string> { _startupCommand.Path ?? "" });
                case StartupAction.NewArchiveInFolder:
                    return await RunStartupNewArchiveAsync(_startupCommand.Path);
                case StartupAction.TestArchive:
                    return await RunStartupTestArchiveAsync(_startupCommand.Path);
                case StartupAction.ArchiveInfo:
                    return await RunStartupArchiveInfoAsync(_startupCommand.Path);
                default:
                    return false;
            }
        }

        private bool TryResolveStartupArchivePath(string? rawPath, out string archivePath)
        {
            archivePath = "";
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                ShowToast("缺少压缩包路径参数。", true);
                return false;
            }
            try { archivePath = Path.GetFullPath(rawPath.Trim().Trim('"')); }
            catch
            {
                ShowToast("无效的压缩包路径：" + rawPath, true);
                return false;
            }
            if (!File.Exists(archivePath))
            {
                ShowToast("找不到压缩包：" + archivePath, true);
                return false;
            }
            if (!FormatUtils.IsOpenableArchive(archivePath))
            {
                ShowToast("不支持的压缩包格式：" + Path.GetFileName(archivePath), true);
                return false;
            }
            return true;
        }

        private static string GetQuickExtractDestination(string archivePath, bool separateFolder)
        {
            var parent = Path.GetDirectoryName(archivePath) ?? "";
            if (!separateFolder) return parent;
            var baseName = DialogHelpers.GetArchiveBaseName(archivePath);
            if (string.IsNullOrWhiteSpace(baseName)) baseName = Path.GetFileNameWithoutExtension(archivePath);
            return Path.Combine(parent, baseName);
        }

        private async Task<bool> RunStartupArchiveExtractAsync(string? rawPath, bool separateFolder)
        {
            if (!TryResolveStartupArchivePath(rawPath, out var archivePath)) return false;
            var destination = GetQuickExtractDestination(archivePath, separateFolder);
            try
            {
                await ExecuteExtractWithPasswordAsync(new ExtractOptions
                {
                    ArchivePath = archivePath,
                    DestinationDirectory = destination,
                    Password = "",
                    OverwriteExisting = true,
                }, "正在解压", $"正在解压“{Path.GetFileName(archivePath)}”...");
                ShowToast("已解压到：" + destination);
                if (Directory.Exists(destination)) NavigateToFsFolder(destination, false);
                return true;
            }
            catch (OperationCanceledException)
            {
                ShowToast("已取消解压。");
                return false;
            }
            catch (Exception ex)
            {
                MessageDialog.Error(this, "解压失败", "无法解压“" + Path.GetFileName(archivePath) + "”。", ex.Message);
                return false;
            }
        }

        private async Task<bool> RunStartupExtractToAsync(string? rawPath)
        {
            if (!TryResolveStartupArchivePath(rawPath, out var archivePath)) return false;
            if (!await OpenArchiveAsync(archivePath)) return false;
            await ExtractToAsync();
            return true;
        }

        private async Task<bool> RunStartupTestArchiveAsync(string? rawPath)
        {
            if (!TryResolveStartupArchivePath(rawPath, out var archivePath)) return false;
            if (!await OpenArchiveAsync(archivePath)) return false;
            await TestArchiveAsync();
            return true;
        }

        private async Task<bool> RunStartupArchiveInfoAsync(string? rawPath)
        {
            if (!TryResolveStartupArchivePath(rawPath, out var archivePath)) return false;
            if (!await OpenArchiveAsync(archivePath)) return false;
            ShowArchiveInfo();
            return true;
        }

        private async Task<bool> RunStartupCompressAsync(IReadOnlyList<string> rawPaths)
        {
            var sources = new List<string>();
            foreach (var rawPath in rawPaths)
            {
                if (string.IsNullOrWhiteSpace(rawPath)) continue;
                string full;
                try { full = Path.GetFullPath(rawPath.Trim().Trim('"')); }
                catch
                {
                    ShowToast("无效的路径：" + rawPath, true);
                    return false;
                }
                if (!File.Exists(full) && !Directory.Exists(full))
                {
                    ShowToast("找不到文件或文件夹：" + full, true);
                    return false;
                }
                if (!sources.Contains(full, StringComparer.OrdinalIgnoreCase)) sources.Add(full);
            }
            if (sources.Count == 0)
            {
                ShowToast("缺少要压缩的文件或文件夹路径。", true);
                return false;
            }

            var first = sources[0];
            var parent = Directory.Exists(first)
                ? Path.GetDirectoryName(first.TrimEnd('\\', '/'))
                : Path.GetDirectoryName(first);
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) parent = GetDefaultStartFolder();
            NavigateToFsFolder(parent!, false, selectFullPath: first);
            var created = await CreateNewArchiveWithSourcesAsync(sources);
            if (_mode == BrowseMode.FileSystem)
                ApplyCurrentListing(selectFullPath: created ?? first);
            return true;
        }

        private async Task<bool> RunStartupNewArchiveAsync(string? rawFolder)
        {
            var folder = rawFolder;
            if (string.IsNullOrWhiteSpace(folder))
            {
                folder = GetDefaultStartFolder();
            }
            else
            {
                try { folder = Path.GetFullPath(folder.Trim().Trim('"')); }
                catch
                {
                    ShowToast("无效的文件夹路径：" + folder, true);
                    return false;
                }
                if (File.Exists(folder)) folder = Path.GetDirectoryName(folder);
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                {
                    ShowToast("找不到文件夹：" + (folder ?? rawFolder), true);
                    return false;
                }
            }
            NavigateToFsFolder(folder!, false);
            await NewArchiveAsync();
            return true;
        }

        private async Task QuickExtractArchiveAsync(string archivePath, bool separateFolder)
        {
            if (!File.Exists(archivePath) || !FormatUtils.IsOpenableArchive(archivePath))
            {
                ShowToast("不支持的压缩包格式。", true);
                return;
            }
            var parent = Path.GetDirectoryName(archivePath) ?? "";
            var destination = GetQuickExtractDestination(archivePath, separateFolder);
            try
            {
                await ExecuteExtractWithPasswordAsync(new ExtractOptions
                {
                    ArchivePath = archivePath,
                    DestinationDirectory = destination,
                    Password = "",
                    OverwriteExisting = true,
                }, "正在解压", $"正在解压“{Path.GetFileName(archivePath)}”...");
                ShowToast("已解压到：" + destination);
                if (_settings.OpenFolderAfterExtract) DialogHelpers.OpenDirectory(destination);
                if (_mode == BrowseMode.FileSystem &&
                    string.Equals(Path.GetFullPath(_fsFolder).TrimEnd('\\'), Path.GetFullPath(parent).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    ApplyCurrentListing();
                }
            }
            catch (OperationCanceledException)
            {
                ShowToast("已取消解压。");
            }
            catch (Exception ex)
            {
                MessageDialog.Error(this, "解压失败", ex.Message);
            }
        }

        private string? GetSingleSelectedArchivePath()
        {
            var selection = GetNonParentSelection();
            if (selection.Count != 1 || selection[0].IsDirectory) return null;
            var path = selection[0].FileSystemPath ?? selection[0].FullPath;
            return FormatUtils.IsOpenableArchive(path) ? path : null;
        }

        private async Task OpenArchiveAndExtractToAsync(string archivePath)
        {
            if (await OpenArchiveAsync(archivePath))
                await ExtractToAsync();
        }

        private static string GetDefaultStartFolder()
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var candidates = new[]
            {
                Path.Combine(profile, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                profile,
            };
            return candidates.FirstOrDefault(Directory.Exists) ?? Environment.CurrentDirectory;
        }

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            _searchTimer.Stop();
            _toastTimer.Stop();
            try { _busyCts?.Cancel(); } catch { /* ignore */ }
            try
            {
                _settings.LastArchivePath = _mode == BrowseMode.Archive && _settings.RestoreLastLocation && !string.IsNullOrEmpty(_archivePath)
                    ? _archivePath
                    : null;
                SettingsService.Save(_settings);
            }
            catch { /* ignore */ }
        }

        // ====================================================================== folder tree

        private void BuildFolderTree()
        {
            _treeRoots.Clear();
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string NonEmpty(string value, string fallback) => string.IsNullOrWhiteSpace(value) ? Path.Combine(profile, fallback) : value;

            var contacts = Path.Combine(profile, "Contacts");
            var links = Path.Combine(profile, "Links");
            var videos = NonEmpty(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Videos");
            var pictures = NonEmpty(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Pictures");
            var documents = NonEmpty(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Documents");
            var desktop = NonEmpty(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Desktop");
            var downloads = Directory.Exists(Path.Combine(profile, "Downloads"))
                ? Path.Combine(profile, "Downloads")
                : Path.Combine(profile, "Downloads");

            _treeRoots.Add(new FolderNode { Name = "联系人", IconKey = "tree_contacts", Path = contacts, Kind = "folder" });
            _treeRoots.Add(new FolderNode { Name = "链接", IconKey = "tree_links", Path = links, Kind = "folder" });
            _treeRoots.Add(new FolderNode { Name = "视频", IconKey = "tree_video", Path = videos, Kind = "folder" });
            var searchNode = new FolderNode { Name = "搜索", IconKey = "tree_search", Path = null, Kind = "search" };
            _treeRoots.Add(searchNode);
            _treeRoots.Add(new FolderNode { Name = "图片", IconKey = "tree_image", Path = pictures, Kind = "folder" });
            _treeRoots.Add(new FolderNode { Name = "文档", IconKey = "tree_doc", Path = documents, Kind = "folder" });

            var downloadsNode = new FolderNode { Name = "下载", IconKey = "tree_download", Path = downloads, Kind = "folder", IsExpanded = true };
            PopulateDownloadsChildren(downloadsNode, downloads);
            _treeRoots.Add(downloadsNode);

            _treeRoots.Add(new FolderNode { Name = "桌面", IconKey = "tree_desktop", Path = desktop, Kind = "folder" });

            var pcNode = new FolderNode { Name = "此电脑", IconKey = "tree_pc", Path = null, Kind = "pc" };
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        var letter = drive.Name.TrimEnd('\\');
                        var label = drive.IsReady && !string.IsNullOrWhiteSpace(drive.VolumeLabel) ? drive.VolumeLabel : "本地磁盘";
                        pcNode.Children.Add(new FolderNode
                        {
                            Name = $"{label} ({letter})",
                            IconKey = "tree_drive",
                            Path = drive.RootDirectory.FullName,
                            Kind = "drive",
                        });
                    }
                    catch { /* skip unavailable drives */ }
                }
            }
            catch { /* drives are optional */ }
            _treeRoots.Add(pcNode);
        }

        private void PopulateDownloadsChildren(FolderNode node, string downloadsPath)
        {
            try
            {
                if (!Directory.Exists(downloadsPath)) return;
                var dirs = new DirectoryInfo(downloadsPath).EnumerateDirectories()
                    .OrderByDescending(d => d.LastWriteTime)
                    .Take(8)
                    .ToList();
                foreach (var dir in dirs)
                {
                    node.Children.Add(new FolderNode
                    {
                        Name = dir.Name,
                        IconKey = "tree_plain",
                        Path = dir.FullName,
                        Kind = "folder",
                    });
                }
            }
            catch { /* access errors should not break the tree */ }
        }

        private void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (_suppressTreeNav) return;
            if (e.NewValue is not FolderNode node) return;
            if (node.Kind == "search")
            {
                FocusSearchBox();
                ShowToast("输入关键词搜索当前目录；在“高级”中可以开启整包搜索。");
                return;
            }
            if (node.Kind == "pc" || string.IsNullOrEmpty(node.Path))
            {
                node.IsExpanded = !node.IsExpanded;
                return;
            }
            if (!Directory.Exists(node.Path))
            {
                ShowToast("文件夹不存在：" + node.Path, true);
                return;
            }
            NavigateToFsFolder(node.Path!, addHistory: true, keepTreeSelection: true);
        }

        private void ClearTreeSelection()
        {
            _suppressTreeNav = true;
            void Clear(IEnumerable<FolderNode> nodes)
            {
                foreach (var n in nodes)
                {
                    n.IsSelected = false;
                    Clear(n.Children);
                }
            }
            Clear(_treeRoots);
            _suppressTreeNav = false;
        }

        // ====================================================================== navigation

        private LocationState CaptureState() => new LocationState
        {
            Mode = _mode,
            ArchivePath = _archivePath,
            ArchiveFolder = _archiveFolder,
            FsFolder = _fsFolder,
        };

        private void PushHistory()
        {
            _backStack.Push(CaptureState());
            _forwardStack.Clear();
        }

        private void NavigateToFsFolder(string path, bool addHistory, bool keepTreeSelection = false, string? selectFullPath = null)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string fullPath;
            try { fullPath = Path.GetFullPath(path); }
            catch { ShowToast("路径无效：" + path, true); return; }
            if (!Directory.Exists(fullPath))
            {
                ShowToast("找不到文件夹：" + fullPath, true);
                return;
            }
            if (addHistory) PushHistory();
            var leavingArchive = _mode == BrowseMode.Archive;
            _mode = BrowseMode.FileSystem;
            _fsFolder = fullPath;
            ClearSearchInternal();
            if (!keepTreeSelection) ClearTreeSelection();
            _ = leavingArchive;
            ApplyCurrentListing(selectFullPath);
        }

        private void NavigateArchiveFolder(string folder, bool addHistory, string? selectFullPath = null)
        {
            if (_mode != BrowseMode.Archive || _listing == null) return;
            folder = FormatUtils.NormalizeArchivePath(folder);
            if (addHistory) PushHistory();
            ClearSearchInternal();
            _archiveFolder = folder;
            ApplyCurrentListing(selectFullPath);
        }

        private void ApplyState(LocationState state)
        {
            ClearSearchInternal();
            if (state.Mode == BrowseMode.Archive && _listing != null &&
                string.Equals(_archivePath, state.ArchivePath, StringComparison.OrdinalIgnoreCase))
            {
                _mode = BrowseMode.Archive;
                _archiveFolder = state.ArchiveFolder;
                ClearTreeSelection();
                ApplyCurrentListing();
                return;
            }
            _mode = BrowseMode.FileSystem;
            _fsFolder = state.FsFolder;
            ClearTreeSelection();
            if (!Directory.Exists(_fsFolder))
            {
                _fsFolder = GetDefaultStartFolder();
            }
            ApplyCurrentListing();
        }

        private void BackButton_Click(object sender, RoutedEventArgs e)
        {
            if (_backStack.Count == 0) return;
            var target = _backStack.Pop();
            _forwardStack.Push(CaptureState());
            ApplyState(target);
        }

        private void ForwardButton_Click(object sender, RoutedEventArgs e)
        {
            if (_forwardStack.Count == 0) return;
            var target = _forwardStack.Pop();
            _backStack.Push(CaptureState());
            ApplyState(target);
        }

        private bool CanGoUp()
        {
            if (_searchActive) return true;
            if (_mode == BrowseMode.Archive) return !string.IsNullOrEmpty(_archiveFolder);
            try { return Directory.GetParent(_fsFolder) != null; } catch { return false; }
        }

        private async Task GoUpAsync()
        {
            if (_searchActive)
            {
                ClearSearchInternal();
                ApplyCurrentListing();
                return;
            }
            if (_mode == BrowseMode.Archive)
            {
                if (string.IsNullOrEmpty(_archiveFolder)) return;
                NavigateArchiveFolder(FormatUtils.GetParentArchiveFolder(_archiveFolder), true);
            }
            else
            {
                try
                {
                    var parent = Directory.GetParent(_fsFolder);
                    if (parent != null) NavigateToFsFolder(parent.FullName, true);
                }
                catch (Exception ex)
                {
                    ShowToast("无法返回上一级：" + ex.Message, true);
                }
            }
            await Task.CompletedTask;
        }

        private async void UpButton_Click(object sender, RoutedEventArgs e)
        {
            await GoUpAsync();
        }

        private async void DownButton_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedItem != null) await ActivateItemAsync(_selectedItem);
        }

        private void UpdateNavigationButtons()
        {
            BackButton.IsEnabled = _backStack.Count > 0;
            ForwardButton.IsEnabled = _forwardStack.Count > 0;
            UpButton.IsEnabled = CanGoUp();
            DownButton.IsEnabled = _selectedItem != null && !_selectedItem.IsParentRow;
            UpdatePathAndTitle();
        }

        private void UpdatePathAndTitle()
        {
            if (_mode == BrowseMode.Archive)
            {
                var name = Path.GetFileName(_archivePath);
                if (string.IsNullOrEmpty(name)) name = _archivePath;
                var display = string.IsNullOrEmpty(_archiveFolder) ? name : name + "\\" + _archiveFolder.Replace("/", "\\");
                if (_searchActive) display += "   ·   搜索：" + _searchQuery;
                PathText.Text = display;
                PathIcon.Source = LoadIconSource("file_generic");
                var title = name + " - ZipKeeper";
                TitleText.Text = title;
                Title = title;
            }
            else
            {
                var display = string.IsNullOrEmpty(_fsFolder) ? "" : _fsFolder;
                if (_searchActive) display += "   ·   搜索：" + _searchQuery;
                PathText.Text = display;
                PathIcon.Source = LoadIconSource("file_folder");
                var trimmed = _fsFolder.TrimEnd('\\', '/');
                var leaf = Path.GetFileName(trimmed);
                if (string.IsNullOrEmpty(leaf)) leaf = trimmed;
                if (string.IsNullOrEmpty(leaf)) leaf = "ZipKeeper";
                var title = leaf + " - ZipKeeper";
                TitleText.Text = title;
                Title = title;
            }
        }

        // ====================================================================== listing & selection

        private static BrowserItem CreateParentRow() => new BrowserItem
        {
            Name = "..(上层目录)",
            IsParentRow = true,
            IsDirectory = true,
            ShowSize = false,
            ShowPackedSize = false,
            IconKey = "file_folder",
        };

        private List<BrowserItem> BuildBaseItems()
        {
            List<BrowserItem> baseItems;
            if (_mode == BrowseMode.Archive)
            {
                if (_listing == null) return new List<BrowserItem>();
                baseItems = _searchActive
                    ? ArchiveBrowserService.SearchArchive(_listing, _archiveFolder, _searchQuery, _searchRecursive, _searchCaseSensitive)
                    : ArchiveBrowserService.GetArchiveChildren(_listing, _archiveFolder);
            }
            else
            {
                if (_searchActive)
                {
                    baseItems = _searchRecursive
                        ? SearchFileSystemRecursive(_fsFolder, _searchQuery, _searchCaseSensitive)
                        : ArchiveBrowserService.GetFileSystemChildren(_fsFolder)
                            .Where(i => i.Name.IndexOf(_searchQuery, _searchCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) >= 0)
                            .ToList();
                }
                else
                {
                    baseItems = ArchiveBrowserService.GetFileSystemChildren(_fsFolder);
                }
            }
            ArchiveBrowserService.SortItems(baseItems, _sortKey, _sortAscending);
            return baseItems;
        }

        private List<BrowserItem> SearchFileSystemRecursive(string startDirectory, string query, bool caseSensitive)
        {
            var results = new List<BrowserItem>();
            if (!Directory.Exists(startDirectory)) return results;
            var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var queue = new Queue<string>();
            queue.Enqueue(startDirectory);
            var visited = 0;
            var baseFull = Path.GetFullPath(startDirectory).TrimEnd('\\') + "\\";

            while (queue.Count > 0 && results.Count < 1500 && visited < 15000)
            {
                var dir = queue.Dequeue();
                IEnumerable<FileSystemInfo> entries;
                try { entries = new DirectoryInfo(dir).EnumerateFileSystemInfos(); }
                catch { continue; }
                foreach (var info in entries)
                {
                    if (visited++ > 15000) break;
                    try
                    {
                        var isDir = (info.Attributes & FileAttributes.Directory) != 0;
                        if (isDir)
                        {
                            if ((info.Attributes & FileAttributes.ReparsePoint) == 0) queue.Enqueue(info.FullName);
                            if (info.Name.IndexOf(query, comparison) < 0) continue;
                        }
                        else if (info.Name.IndexOf(query, comparison) < 0) continue;

                        var relative = info.FullName.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase)
                            ? info.FullName.Substring(baseFull.Length)
                            : info.Name;
                        long size = 0;
                        if (!isDir && info is FileInfo fi)
                        {
                            try { size = fi.Length; } catch { /* ignore */ }
                        }
                        results.Add(new BrowserItem
                        {
                            Name = relative,
                            FullPath = info.FullName,
                            FileSystemPath = info.FullName,
                            IsDirectory = isDir,
                            IsSearchResult = true,
                            Size = size,
                            PackedSize = 0,
                            ShowSize = !isDir,
                            ShowPackedSize = false,
                            Modified = info.LastWriteTime,
                            Encrypted = (info.Attributes & FileAttributes.Encrypted) != 0,
                            TypeLabel = FormatUtils.GetTypeLabel(info.Name, isDir),
                            IconKey = FormatUtils.GetFileIconKey(info.Name, isDir),
                        });
                    }
                    catch { /* skip inaccessible entries */ }
                }
            }
            return results;
        }

        private void ApplyCurrentListing(string? selectFullPath = null)
        {
            var baseItems = BuildBaseItems();
            _currentBaseItems = baseItems;
            var parentRow = CreateParentRow();
            var newItems = new List<BrowserItem>(baseItems.Count + 1) { parentRow };
            newItems.AddRange(baseItems);

            _suppressSelection = true;
            foreach (var lb in _lists) lb.SelectedItems.Clear();
            _items.Clear();
            foreach (var item in newItems) _items.Add(item);
            _suppressSelection = false;

            BrowserItem selected = parentRow;
            if (!string.IsNullOrEmpty(selectFullPath))
            {
                selected = newItems.FirstOrDefault(i => !i.IsParentRow &&
                    string.Equals(i.FullPath, selectFullPath, StringComparison.OrdinalIgnoreCase)) ?? parentRow;
            }
            SetSelection(new[] { selected }, scrollIntoView: true);
            UpdateEmptyState(baseItems.Count);
            UpdateStatus(baseItems.Count);
            UpdateNavigationButtons();
            UpdateItemContextMenu();
        }

        private void SetSelection(IEnumerable<BrowserItem> items, bool scrollIntoView)
        {
            var selection = items.Where(i => i != null && _items.Contains(i)).Distinct().ToList();
            if (selection.Count == 0 && _items.Count > 0) selection.Add(_items[0]);

            _suppressSelection = true;
            foreach (var lb in _lists)
            {
                lb.SelectedItems.Clear();
                foreach (var item in selection) lb.SelectedItems.Add(item);
            }
            _suppressSelection = false;

            _selectedItems = selection;
            _selectedItem = selection.Count > 0 ? selection[selection.Count - 1] : null;
            if (scrollIntoView && _selectedItem != null)
            {
                try { ActiveList.ScrollIntoView(_selectedItem); } catch { /* ignore */ }
            }
            UpdateDetails();
            UpdateStatusRight();
            UpdateItemContextMenu();
            UpdateNavigationButtons();
        }

        private ListBox ActiveList
        {
            get
            {
                switch (_viewMode)
                {
                    case ViewMode.Icons: return IconList;
                    case ViewMode.Compact: return CompactList;
                    default: return DetailsList;
                }
            }
        }

        private List<BrowserItem> GetNonParentSelection()
            => _selectedItems.Where(i => !i.IsParentRow).ToList();

        private void UpdateEmptyState(int baseCount)
        {
            if (baseCount > 0)
            {
                EmptyStatePanel.Visibility = Visibility.Collapsed;
                return;
            }
            EmptyStatePanel.Visibility = Visibility.Visible;
            EmptyStateIcon.Source = LoadIconSource(_searchActive ? "file_txt" : "folder");
            if (_searchActive)
            {
                EmptyStateTitle.Text = "未找到匹配项";
                EmptyStateHint.Text = _searchRecursive
                    ? $"没有找到与“{_searchQuery}”匹配的项目，请尝试其他关键词。"
                    : $"当前文件夹中没有与“{_searchQuery}”匹配的项目，可在“高级”中开启整包搜索。";
            }
            else if (_mode == BrowseMode.Archive)
            {
                EmptyStateTitle.Text = "此文件夹为空";
                EmptyStateHint.Text = "点击“添加”向当前压缩包文件夹中加入文件或文件夹。";
            }
            else
            {
                EmptyStateTitle.Text = "此文件夹为空";
                EmptyStateHint.Text = "此文件夹中没有文件或子文件夹。";
            }
        }

        private void UpdateStatus(int baseCount)
        {
            if (_mode == BrowseMode.Archive && _listing != null)
            {
                var format = FormatUtils.GetFormatDisplayName(_listing.Format, _archivePath);
                StatusText.Text = $"类型: {format}, 解压后大小: {FormatUtils.FormatSize(_listing.TotalUncompressedSize)}, 压缩比: {FormatUtils.FormatRatio(_listing.TotalUncompressedSize, _listing.TotalPackedSize)}";
            }
            else
            {
                if (_searchActive)
                {
                    StatusText.Text = $"类型: 文件夹, 搜索“{_searchQuery}”";
                }
                else
                {
                    var folders = _currentBaseItems.Count(i => i.IsDirectory);
                    var files = _currentBaseItems.Count(i => !i.IsDirectory);
                    StatusText.Text = $"类型: 文件夹, {folders} 个文件夹, {files} 个文件";
                }
            }
            UpdateStatusRight();
        }

        private void UpdateStatusRight()
        {
            var nonParent = GetNonParentSelection().Count;
            if (nonParent > 1)
                StatusRightText.Text = $"已选择 {nonParent} 项";
            else if (_searchActive)
                StatusRightText.Text = $"找到 {_currentBaseItems.Count} 个项目";
            else
                StatusRightText.Text = "";
        }

        // ====================================================================== details panel

        private void UpdateDetails()
        {
            var item = _selectedItem;
            if (item == null || item.IsParentRow)
            {
                ShowRootDetails();
                return;
            }

            DetailName.Text = item.Name;
            if (_mode == BrowseMode.Archive)
            {
                DetailSubtype.Text = item.TypeLabel + " · 压缩包内项目";
                DetailPath.Text = item.FullPath;
                DetailModified.Text = "修改时间: " + (item.Modified.HasValue ? FormatUtils.FormatDateTime(item.Modified) : "未知（压缩包未记录）");
                DetailSize.Visibility = Visibility.Visible;
                DetailSize.Text = item.IsDirectory
                    ? "大小: " + FormatUtils.FormatSize(item.Size) + "（包含全部子项）"
                    : "大小: " + FormatUtils.FormatSize(item.Size);
                DetailPacked.Visibility = Visibility.Visible;
                DetailPacked.Text = "压缩后大小: " + FormatUtils.FormatSize(item.PackedSize);
                DetailRatio.Visibility = Visibility.Visible;
                DetailRatio.Text = "压缩比: " + FormatUtils.FormatRatio(item.Size, item.PackedSize);
                if (item.IsDirectory)
                {
                    DetailExtra.Text = $"包含 {item.SubFileCount} 个文件，{item.SubFolderCount} 个文件夹。" +
                                       (item.Encrypted ? " 其中包含加密内容。" : "");
                }
                else
                {
                    DetailExtra.Text = item.Encrypted
                        ? "此文件已加密，解压或打开时需要输入密码。"
                        : "双击可直接解压到临时目录并用默认程序打开。";
                }
            }
            else
            {
                DetailSubtype.Text = item.TypeLabel + " · 本地文件系统";
                DetailPath.Text = item.FullPath;
                DetailModified.Text = "修改时间: " + (item.Modified.HasValue ? FormatUtils.FormatDateTime(item.Modified) : "未知");
                DetailSize.Visibility = item.IsDirectory ? Visibility.Collapsed : Visibility.Visible;
                DetailSize.Text = "大小: " + FormatUtils.FormatSize(item.Size);
                DetailPacked.Visibility = Visibility.Collapsed;
                DetailRatio.Visibility = Visibility.Collapsed;
                if (item.IsDirectory)
                    DetailExtra.Text = "双击打开此文件夹。";
                else if (FormatUtils.IsOpenableArchive(item.FullPath))
                    DetailExtra.Text = "双击可用 ZipKeeper 打开此压缩包。";
                else
                    DetailExtra.Text = "双击使用默认程序打开。";
                if (item.Encrypted) DetailExtra.Text += " 此文件带有 Windows 加密属性。";
            }
        }

        private void ShowRootDetails()
        {
            if (_mode == BrowseMode.Archive && _listing != null && File.Exists(_archivePath))
            {
                var info = new FileInfo(_archivePath);
                var format = FormatUtils.GetFormatDisplayName(_listing.Format, _archivePath);
                DetailName.Text = Path.GetFileName(_archivePath);
                DetailSubtype.Text = $"{format} 压缩文件 · {_listing.FileCount} 个文件，{_listing.FolderCount} 个文件夹";
                DetailPath.Text = _archivePath;
                DetailModified.Text = "修改时间: " + FormatUtils.FormatDateTime(info.LastWriteTime);
                DetailSize.Visibility = Visibility.Visible;
                DetailSize.Text = "大小: " + FormatUtils.FormatSize(info.Length);
                DetailPacked.Visibility = Visibility.Visible;
                DetailPacked.Text = "解压后大小: " + FormatUtils.FormatSize(_listing.TotalUncompressedSize);
                DetailRatio.Visibility = Visibility.Visible;
                DetailRatio.Text = "压缩比: " + FormatUtils.FormatRatio(_listing.TotalUncompressedSize, _listing.TotalPackedSize);
                DetailExtra.Text = string.IsNullOrEmpty(_archiveFolder)
                    ? "当前显示压缩包根目录。拖动文件到窗口可添加到压缩包。"
                    : $"当前位置：{_archiveFolder}。双击“..(上层目录)”返回上一级。";
                return;
            }

            if (_mode == BrowseMode.FileSystem)
            {
                var dir = _fsFolder;
                var leaf = Path.GetFileName(dir.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(leaf)) leaf = dir;
                DetailName.Text = leaf;
                DetailSubtype.Text = "文件夹 · 本地文件系统";
                DetailPath.Text = dir;
                try
                {
                    var di = new DirectoryInfo(dir);
                    DetailModified.Text = "修改时间: " + (di.Exists ? FormatUtils.FormatDateTime(di.LastWriteTime) : "未知");
                }
                catch { DetailModified.Text = "修改时间: 未知"; }
                DetailSize.Visibility = Visibility.Collapsed;
                DetailPacked.Visibility = Visibility.Collapsed;
                DetailRatio.Visibility = Visibility.Collapsed;
                var folders = _currentBaseItems.Count(i => i.IsDirectory);
                var files = _currentBaseItems.Count(i => !i.IsDirectory);
                DetailExtra.Text = _searchActive
                    ? $"搜索“{_searchQuery}”找到 {_currentBaseItems.Count} 个项目。"
                    : $"包含 {folders} 个文件夹，{files} 个文件。";
                return;
            }

            DetailName.Text = "ZipKeeper";
            DetailSubtype.Text = "未打开压缩包";
            DetailPath.Text = "";
            DetailModified.Text = "";
            DetailSize.Visibility = Visibility.Collapsed;
            DetailPacked.Visibility = Visibility.Collapsed;
            DetailRatio.Visibility = Visibility.Collapsed;
            DetailExtra.Text = "打开一个压缩包后，这里会显示压缩包及所选项目的详细信息。";
        }

        private void DetailsHeader_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            _detailsCollapsed = !_detailsCollapsed;
            DetailsBody.Visibility = _detailsCollapsed ? Visibility.Collapsed : Visibility.Visible;
            DetailsChevron.RenderTransform = new RotateTransform(_detailsCollapsed ? 180 : 0);
            if (_detailsCollapsed)
            {
                TreeRow.Height = new GridLength(1, GridUnitType.Star);
                DetailsRow.Height = GridLength.Auto;
            }
            else
            {
                TreeRow.Height = new GridLength(54, GridUnitType.Star);
                DetailsRow.Height = new GridLength(46, GridUnitType.Star);
            }
        }

        private void HideSidebarButton_Click(object sender, RoutedEventArgs e)
        {
            SidebarColumn.Width = new GridLength(0);
            Sidebar.Visibility = Visibility.Collapsed;
            ContentHost.Margin = new Thickness(24, 0, 0, 0);
            ShowSidebarButton.Visibility = Visibility.Visible;
        }

        private void ShowSidebarButton_Click(object sender, RoutedEventArgs e)
        {
            SidebarColumn.Width = new GridLength(292);
            Sidebar.Visibility = Visibility.Visible;
            ContentHost.Margin = new Thickness(0);
            ShowSidebarButton.Visibility = Visibility.Collapsed;
        }

        // ====================================================================== sorting

        private (GridViewColumn Column, string Key, string Title)[] SortColumns => new[]
        {
            (ColName, "Name", "名称"),
            (ColSize, "Size", "大小"),
            (ColPacked, "PackedSize", "压缩后大小"),
            (ColType, "Type", "类型"),
            (ColSecurity, "Security", "安全"),
            (ColModified, "Modified", "修改时间"),
        };

        private void UpdateSortIndicators()
        {
            foreach (var entry in SortColumns)
            {
                var panel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Tag = entry.Key,
                };
                panel.Children.Add(new TextBlock { Text = entry.Title, VerticalAlignment = VerticalAlignment.Center });
                if (entry.Key == _sortKey)
                {
                    var arrow = new System.Windows.Shapes.Path
                    {
                        Data = Geometry.Parse(_sortAscending ? "M 0 5 L 4 0 L 8 5 Z" : "M 0 0 L 4 5 L 8 0 Z"),
                        Fill = new SolidColorBrush(Color.FromRgb(0x1C, 0x7F, 0xE5)),
                        Width = 8,
                        Height = 5,
                        Stretch = Stretch.Fill,
                        Margin = new Thickness(6, 1, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    panel.Children.Add(arrow);
                }
                entry.Column.Header = panel;
            }
        }

        private void DetailsColumnHeader_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not GridViewColumnHeader header || header.Column == null) return;
            var entry = SortColumns.FirstOrDefault(c => ReferenceEquals(c.Column, header.Column));
            if (string.IsNullOrEmpty(entry.Key)) return;
            if (_sortKey == entry.Key) _sortAscending = !_sortAscending;
            else { _sortKey = entry.Key; _sortAscending = true; }
            UpdateSortIndicators();
            var keep = _selectedItem != null && !_selectedItem.IsParentRow ? _selectedItem.FullPath : null;
            ApplyCurrentListing(keep);
        }

        // ====================================================================== views

        private void UpdateViewVisibility()
        {
            DetailsList.Visibility = _viewMode == ViewMode.Details ? Visibility.Visible : Visibility.Collapsed;
            IconList.Visibility = _viewMode == ViewMode.Icons ? Visibility.Visible : Visibility.Collapsed;
            CompactList.Visibility = _viewMode == ViewMode.Compact ? Visibility.Visible : Visibility.Collapsed;
            UpdateViewMenuChecks();
        }

        private void UpdateViewMenuChecks()
        {
            if (ViewButton.ContextMenu == null) return;
            foreach (var mi in ViewButton.ContextMenu.Items.OfType<MenuItem>())
            {
                var tag = mi.Tag as string;
                mi.IsChecked = (tag == "Details" && _viewMode == ViewMode.Details) ||
                               (tag == "Icons" && _viewMode == ViewMode.Icons) ||
                               (tag == "Compact" && _viewMode == ViewMode.Compact);
            }
        }

        private void ViewButton_Click(object sender, RoutedEventArgs e)
        {
            UpdateViewMenuChecks();
            if (ViewButton.ContextMenu == null) return;
            ViewButton.ContextMenu.PlacementTarget = ViewButton;
            ViewButton.ContextMenu.Placement = PlacementMode.Bottom;
            ViewButton.ContextMenu.IsOpen = true;
        }

        private void ViewMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem mi || !(mi.Tag is string tag)) return;
            ViewMode mode;
            switch (tag)
            {
                case "Icons": mode = ViewMode.Icons; break;
                case "Compact": mode = ViewMode.Compact; break;
                default: mode = ViewMode.Details; break;
            }
            if (_viewMode == mode) return;
            _viewMode = mode;
            UpdateViewVisibility();
            var previous = _selectedItems.ToList();
            SetSelection(previous, scrollIntoView: true);
            ActiveList.Focus();
        }

        // ====================================================================== list events

        private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelection) return;
            if (sender is not ListBox lb) return;
            var selected = lb.SelectedItems.Cast<BrowserItem>().ToList();
            _suppressSelection = true;
            foreach (var other in _lists)
            {
                if (ReferenceEquals(other, lb)) continue;
                other.SelectedItems.Clear();
                foreach (var item in selected) other.SelectedItems.Add(item);
            }
            _suppressSelection = false;
            _selectedItems = selected;
            _selectedItem = lb.SelectedItem as BrowserItem ?? selected.LastOrDefault();
            UpdateDetails();
            UpdateItemContextMenu();
            UpdateStatusRight();
            UpdateNavigationButtons();
        }

        private void List_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ListBox lb) return;
            var container = ItemsControl.ContainerFromElement(lb, e.OriginalSource as DependencyObject) as ListBoxItem;
            if (container?.DataContext is BrowserItem item)
            {
                if (!lb.SelectedItems.Contains(item)) SetSelection(new[] { item }, false);
                lb.Focus();
            }
        }

        private async void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            if (sender is not ListBox lb) return;
            var container = ItemsControl.ContainerFromElement(lb, e.OriginalSource as DependencyObject) as ListBoxItem;
            var item = container?.DataContext as BrowserItem ?? lb.SelectedItem as BrowserItem;
            if (item == null) return;
            e.Handled = true;
            await ActivateItemAsync(item);
        }

        private async void List_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (_selectedItem != null) await ActivateItemAsync(_selectedItem);
            }
            else if (e.Key == Key.Back)
            {
                e.Handled = true;
                await GoUpAsync();
            }
            else if (e.Key == Key.Delete)
            {
                e.Handled = true;
                await DeleteSelectionAsync();
            }
            else if (e.Key == Key.F2)
            {
                e.Handled = true;
                await RenameSelectionAsync();
            }
            else if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                if (sender is ListBox lb) lb.SelectAll();
            }
        }

        private async Task ActivateItemAsync(BrowserItem item)
        {
            if (item.IsParentRow)
            {
                await GoUpAsync();
                return;
            }
            if (_mode == BrowseMode.Archive)
            {
                if (_searchActive)
                {
                    if (item.IsDirectory)
                    {
                        NavigateArchiveFolder(item.FullPath, true);
                    }
                    else
                    {
                        var parent = FormatUtils.GetArchiveFolderOfFile(item.FullPath);
                        NavigateArchiveFolder(parent, true, item.FullPath);
                    }
                    return;
                }
                if (item.IsDirectory)
                {
                    NavigateArchiveFolder(item.FullPath, true);
                    return;
                }
                await OpenArchiveEntryAsync(item);
            }
            else
            {
                if (_searchActive)
                {
                    if (item.IsDirectory)
                    {
                        NavigateToFsFolder(item.FullPath, true);
                    }
                    else
                    {
                        var dir = Path.GetDirectoryName(item.FullPath) ?? _fsFolder;
                        NavigateToFsFolder(dir, true, selectFullPath: item.FullPath);
                    }
                    return;
                }
                if (item.IsDirectory)
                {
                    NavigateToFsFolder(item.FullPath, true);
                    return;
                }
                if (FormatUtils.IsOpenableArchive(item.FullPath))
                {
                    await OpenArchiveAsync(item.FullPath);
                    return;
                }
                OpenWithShell(item.FullPath);
            }
        }

        private void OpenWithShell(string path)
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageDialog.Error(this, "打开失败", "无法使用默认程序打开此文件。", ex.Message);
            }
        }

        private async Task OpenArchiveEntryAsync(BrowserItem item)
        {
            if (_listing == null || string.IsNullOrEmpty(item.RawArchivePath)) return;
            var tempDir = Path.Combine(Path.GetTempPath(), "ZipKeeper", "open", Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempDir);
                var options = new ExtractOptions
                {
                    ArchivePath = _archivePath,
                    DestinationDirectory = tempDir,
                    EntryPaths = new List<string> { item.RawArchivePath! },
                    Password = _archivePassword,
                    OverwriteExisting = true,
                };
                await ExecuteExtractWithPasswordAsync(options, "正在打开文件", $"正在解压“{item.Name}”...");
                var extracted = Path.Combine(tempDir, item.RawArchivePath!.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(extracted))
                {
                    extracted = Directory.GetFiles(tempDir, "*", SearchOption.AllDirectories).FirstOrDefault() ?? "";
                }
                if (string.IsNullOrEmpty(extracted) || !File.Exists(extracted))
                {
                    ShowToast("解压完成，但没有找到可打开的文件。", true);
                    return;
                }
                OpenWithShell(extracted);
                ShowToast("已用默认程序打开：" + Path.GetFileName(extracted));
            }
            catch (OperationCanceledException)
            {
                ShowToast("已取消打开。");
            }
            catch (Exception ex)
            {
                MessageDialog.Error(this, "打开文件失败", ex.Message);
            }
        }

        // ====================================================================== open / close archive

        private async Task OpenArchiveDialogAsync()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "打开压缩包",
                Filter = "压缩文件 (*.zip;*.7z;*.rar;*.tar;*.tar.gz;*.tgz;*.gz;*.bz2;*.xz;*.iso;*.cab;*.wim)|*.zip;*.7z;*.rar;*.tar;*.tar.gz;*.tgz;*.gz;*.bz2;*.xz;*.iso;*.cab;*.wim;*.arj;*.lzh|所有文件 (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false,
            };
            if (dialog.ShowDialog(this) == true)
            {
                await OpenArchiveAsync(dialog.FileName);
            }
        }

        private async Task<bool> OpenArchiveAsync(string archivePath, bool silent = false)
        {
            string fullPath;
            try { fullPath = Path.GetFullPath(archivePath.Trim().Trim('"')); }
            catch
            {
                if (!silent) MessageDialog.Error(this, "打开压缩包失败", "无效的压缩包路径。");
                return false;
            }
            if (!File.Exists(fullPath))
            {
                if (!silent) MessageDialog.Error(this, "打开压缩包失败", "找不到文件：\n" + fullPath);
                return false;
            }

            var password = "";
            while (true)
            {
                try
                {
                    ArchiveListing? listing = null;
                    await RunBusyAsync("正在打开压缩包", "正在读取文件列表...", false, async (progress, ct) =>
                    {
                        listing = await _zip.ListAsync(fullPath, password, ct);
                    });
                    if (listing == null) return false;
                    _listing = listing;
                    _archivePassword = password;
                    _archivePath = fullPath;
                    _archiveFolder = "";
                    _mode = BrowseMode.Archive;
                    _backStack.Clear();
                    _forwardStack.Clear();
                    ClearSearchInternal();
                    ClearTreeSelection();
                    ApplyCurrentListing();
                    _settings.LastArchivePath = fullPath;
                    if (_settings.RestoreLastLocation) SettingsService.Save(_settings);
                    UpdatePathAndTitle();
                    return true;
                }
                catch (ArchiveOperationException ex) when (ex.IsPasswordError)
                {
                    if (silent) return false;
                    var entered = InputDialog.Show(this, "输入密码", $"压缩包“{Path.GetFileName(fullPath)}”已加密，请输入打开密码：", "", isPassword: true, okText: "打开");
                    if (entered == null) return false;
                    password = entered;
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
                catch (Exception ex)
                {
                    if (!silent)
                        MessageDialog.Error(this, "打开压缩包失败", "无法读取这个压缩包，文件可能已损坏或格式不受支持。", ex.Message);
                    return false;
                }
            }
        }

        private void CloseArchive()
        {
            if (_mode != BrowseMode.Archive || _listing == null) return;
            string dir;
            try { dir = Path.GetDirectoryName(_archivePath) ?? ""; }
            catch { dir = ""; }
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = GetDefaultStartFolder();
            _archivePath = "";
            _archivePassword = "";
            _archiveFolder = "";
            _listing = null;
            _backStack.Clear();
            _forwardStack.Clear();
            _settings.LastArchivePath = null;
            SettingsService.Save(_settings);
            NavigateToFsFolder(dir, false);
            ShowToast("已关闭压缩包，返回文件夹浏览。");
        }

        private async Task ReloadArchiveAsync(string? selectFullPath = null)
        {
            if (string.IsNullOrEmpty(_archivePath) || !File.Exists(_archivePath)) return;
            try
            {
                ArchiveListing? listing = null;
                await RunBusyAsync("正在刷新压缩包", "正在读取文件列表...", false, async (progress, ct) =>
                {
                    listing = await _zip.ListAsync(_archivePath, _archivePassword, ct);
                });
                if (listing == null) return;
                _listing = listing;
                if (!ArchiveFolderExists(_archiveFolder)) _archiveFolder = "";
                if (_searchActive) _searchQuery = SearchBox.Text.Trim();
                ApplyCurrentListing(selectFullPath);
            }
            catch (OperationCanceledException) { /* ignore */ }
            catch (Exception ex)
            {
                MessageDialog.Error(this, "刷新失败", ex.Message);
            }
        }

        private bool ArchiveFolderExists(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return true;
            if (_listing == null) return false;
            var prefix = folder + "/";
            return _listing.Entries.Any(e => e.Path.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
                                             e.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        private async Task RefreshCurrentAsync()
        {
            if (_mode == BrowseMode.Archive) await ReloadArchiveAsync();
            else
            {
                if (!Directory.Exists(_fsFolder)) ShowToast("当前文件夹不存在。", true);
                else ApplyCurrentListing();
            }
        }

        // ====================================================================== add / create / extract / delete / rename

        private void AddButton_Click(object sender, RoutedEventArgs e)
        {
            if (AddButton.ContextMenu == null) return;
            AddButton.ContextMenu.PlacementTarget = AddButton;
            AddButton.ContextMenu.Placement = PlacementMode.Bottom;
            AddButton.ContextMenu.IsOpen = true;
        }

        private async void AddFilesMenu_Click(object sender, RoutedEventArgs e) => await AddFromPickerAsync(false);

        private async void AddFolderMenu_Click(object sender, RoutedEventArgs e) => await AddFromPickerAsync(true);

        private async Task AddFromPickerAsync(bool folder)
        {
            var paths = new List<string>();
            if (folder)
            {
                var initial = _mode == BrowseMode.Archive ? Path.GetDirectoryName(_archivePath) : _fsFolder;
                var selected = DialogHelpers.PickFolder(this, "选择要添加到压缩包的文件夹", initial);
                if (!string.IsNullOrEmpty(selected)) paths.Add(selected!);
            }
            else
            {
                var initial = _mode == BrowseMode.Archive ? Path.GetDirectoryName(_archivePath) : _fsFolder;
                var selected = DialogHelpers.PickFiles(this, "选择要添加到压缩包的文件", "所有文件 (*.*)|*.*", initial);
                paths.AddRange(selected);
            }
            if (paths.Count == 0) return;
            if (_mode == BrowseMode.Archive && _listing != null)
                await AddSourcesToArchiveAsync(paths);
            else
                await CreateNewArchiveWithSourcesAsync(paths);
        }

        private async Task<string?> CreateNewArchiveWithSourcesAsync(List<string> sources)
        {
            string? suggested = null;
            try
            {
                if (sources.Count == 1)
                {
                    var src = sources[0].TrimEnd('\\', '/');
                    var parent = Path.GetDirectoryName(src);
                    var leaf = Path.GetFileName(src);
                    if (!string.IsNullOrEmpty(parent) && !string.IsNullOrEmpty(leaf))
                        suggested = Path.Combine(parent, leaf + ".zip");
                }
                else if (sources.Count > 1)
                {
                    var parent = Path.GetDirectoryName(sources[0]);
                    if (!string.IsNullOrEmpty(parent)) suggested = Path.Combine(parent, "新建压缩包.zip");
                }
            }
            catch { /* fall back to dialog defaults */ }
            var dialog = new NewArchiveDialog(sources, suggested) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                if (await CreateArchiveFromDialogAsync(dialog))
                    return dialog.ArchivePath;
            }
            return null;
        }

        private async Task NewArchiveAsync()
        {
            string? suggested = null;
            try
            {
                var dir = _mode == BrowseMode.Archive ? Path.GetDirectoryName(_archivePath) : _fsFolder;
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    suggested = Path.Combine(dir!, "新建压缩包.zip");
            }
            catch { /* ignore */ }
            var dialog = new NewArchiveDialog(null, suggested) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                await CreateArchiveFromDialogAsync(dialog);
            }
        }

        private async Task<bool> CreateArchiveFromDialogAsync(NewArchiveDialog dialog)
        {
            try
            {
                await RunBusyAsync("正在创建压缩包", $"正在压缩 {dialog.Sources.Count} 个项目...", true, async (progress, ct) =>
                {
                    await _zip.CreateAsync(new CreateArchiveOptions
                    {
                        ArchivePath = dialog.ArchivePath,
                        Format = dialog.Format,
                        Level = dialog.Level,
                        Password = dialog.Password,
                        EncryptNames = dialog.EncryptNames,
                        Sources = dialog.Sources,
                    }, progress, ct);
                });
                ShowToast("压缩包已创建：" + Path.GetFileName(dialog.ArchivePath));
                if (dialog.OpenAfterCreate)
                {
                    await OpenArchiveAsync(dialog.ArchivePath);
                }
                else if (_mode == BrowseMode.FileSystem)
                {
                    try
                    {
                        var dir = Path.GetDirectoryName(Path.GetFullPath(dialog.ArchivePath));
                        if (!string.IsNullOrEmpty(dir) &&
                            string.Equals(Path.GetFullPath(_fsFolder).TrimEnd('\\'), Path.GetFullPath(dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        {
                            ApplyCurrentListing(selectFullPath: dialog.ArchivePath);
                        }
                    }
                    catch { /* refreshing the list is best-effort */ }
                }
                return true;
            }
            catch (OperationCanceledException)
            {
                ShowToast("已取消创建压缩包。");
                return false;
            }
            catch (Exception ex)
            {
                MessageDialog.Error(this, "创建压缩包失败", ex.Message);
                return false;
            }
        }

        private async Task AddSourcesToArchiveAsync(List<string> paths)
        {
            if (_listing == null) return;
            if (paths.Count == 0) return;
            var names = paths.Select(p => Path.GetFileName(p.TrimEnd('\\', '/'))).Where(n => !string.IsNullOrEmpty(n)).ToList();
            try
            {
                await RunBusyAsync("正在添加到压缩包", "正在准备...", true, async (progress, ct) =>
                {
                    await _zip.AddAsync(_archivePath, paths, _archiveFolder, _archivePassword, 5, progress, ct);
                });
                if (_searchActive) ClearSearchInternal();
                var select = names.Count > 0 ? FormatUtils.CombineArchivePath(_archiveFolder, names[0]) : null;
                await ReloadArchiveAsync(select);
                ShowToast($"已添加 {paths.Count} 个项目到压缩包");
            }
            catch (OperationCanceledException)
            {
                ShowToast("已取消添加。");
            }
            catch (Exception ex)
            {
                MessageDialog.Error(this, "添加失败", ex.Message);
            }
        }

        private async void ExtractButton_Click(object sender, RoutedEventArgs e) => await ExtractToAsync();

        private async Task ExtractToAsync()
        {
            if (_mode != BrowseMode.Archive || _listing == null)
            {
                MessageDialog.Info(this, "解压到", "请先双击打开一个压缩包，再使用“解压到”。");
                return;
            }
            var selection = GetNonParentSelection();
            var dialog = new ExtractDialog(_archivePath, selection.Count, _settings.OpenFolderAfterExtract) { Owner = this };
            if (dialog.ShowDialog() != true) return;

            var entryPaths = dialog.SelectedOnly ? ExpandSelectionPathsForArchive(selection) : new List<string>();
            var options = new ExtractOptions
            {
                ArchivePath = _archivePath,
                DestinationDirectory = dialog.DestinationDirectory,
                EntryPaths = entryPaths,
                Password = _archivePassword,
                OverwriteExisting = dialog.OverwriteExisting,
            };
            try
            {
                await ExecuteExtractWithPasswordAsync(options, "正在解压", "正在准备解压...");
                ShowToast("解压完成：" + dialog.DestinationDirectory);
                if (dialog.OpenAfterExtract) DialogHelpers.OpenDirectory(dialog.DestinationDirectory);
            }
            catch (OperationCanceledException)
            {
                ShowToast("已取消解压。");
            }
            catch (Exception ex)
            {
                MessageDialog.Error(this, "解压失败", ex.Message);
            }
        }

        private List<string> ExpandSelectionPathsForArchive(List<BrowserItem> selection)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_listing == null) return paths.ToList();
            foreach (var item in selection)
            {
                if (item.IsDirectory)
                {
                    var prefix = item.FullPath.TrimEnd('/') + "/";
                    foreach (var entry in _listing.Entries)
                    {
                        if (!entry.IsDirectory && entry.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                            paths.Add(entry.Path);
                    }
                    if (!string.IsNullOrEmpty(item.FullPath)) paths.Add(item.FullPath);
                }
                else if (!string.IsNullOrEmpty(item.RawArchivePath))
                {
                    paths.Add(item.RawArchivePath!);
                }
            }
            return paths.ToList();
        }

        private async Task ExecuteExtractWithPasswordAsync(ExtractOptions options, string title, string initialStatus)
        {
            var isCurrentArchive = string.Equals(options.ArchivePath, _archivePath, StringComparison.OrdinalIgnoreCase);
            while (true)
            {
                try
                {
                    await RunBusyAsync(title, initialStatus, true, async (progress, ct) =>
                    {
                        await _zip.ExtractAsync(options, progress, ct);
                    });
                    return;
                }
                catch (ArchiveOperationException ex) when (ex.IsPasswordError)
                {
                    var password = InputDialog.Show(this, "输入密码", "该压缩包已加密，请输入解压密码：", options.Password ?? "", isPassword: true, okText: "解压");
                    if (password == null) throw new OperationCanceledException();
                    options.Password = password;
                    if (isCurrentArchive) _archivePassword = password;
                }
            }
        }

        private async void DeleteButton_Click(object sender, RoutedEventArgs e) => await DeleteSelectionAsync();

        private async Task DeleteSelectionAsync()
        {
            var selection = GetNonParentSelection();
            if (selection.Count == 0)
            {
                ShowToast("请先选择要删除的项目。");
                return;
            }
            if (_mode == BrowseMode.Archive && _listing != null)
            {
                if (_settings.ConfirmBeforeDelete &&
                    !MessageDialog.Confirm(this, "删除压缩包内容",
                        $"确定要从“{Path.GetFileName(_archivePath)}”中删除选中的 {selection.Count} 个项目吗？\n\n此操作会直接修改压缩包文件，无法撤销。",
                        "删除", danger: true))
                    return;

                var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in selection)
                {
                    if (item.IsDirectory)
                    {
                        var prefix = item.FullPath.TrimEnd('/') + "/";
                        foreach (var entry in _listing.Entries)
                        {
                            if (entry.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) paths.Add(entry.Path);
                        }
                        paths.Add(item.FullPath);
                    }
                    else if (!string.IsNullOrEmpty(item.RawArchivePath))
                    {
                        paths.Add(item.RawArchivePath!);
                    }
                }
                if (paths.Count == 0) return;
                try
                {
                    await RunBusyAsync("正在删除", "正在更新压缩包...", true, async (progress, ct) =>
                    {
                        await _zip.DeleteEntriesAsync(_archivePath, paths.ToList(), _archivePassword, progress, ct);
                    });
                    await ReloadArchiveAsync();
                    ShowToast($"已删除 {selection.Count} 个项目");
                }
                catch (OperationCanceledException)
                {
                    ShowToast("已取消删除。");
                }
                catch (Exception ex)
                {
                    MessageDialog.Error(this, "删除失败", ex.Message);
                }
            }
            else
            {
                if (_settings.ConfirmBeforeDelete &&
                    !MessageDialog.Confirm(this, "删除文件",
                        $"确定要删除选中的 {selection.Count} 个项目吗？\n\n它们将被移动到回收站。",
                        "删除", danger: true))
                    return;
                try
                {
                    var deleted = 0;
                    await RunBusyAsync("正在删除", "正在移动到回收站...", false, async (progress, ct) =>
                    {
                        await Task.Run(() =>
                        {
                            foreach (var item in selection)
                            {
                                ct.ThrowIfCancellationRequested();
                                var path = item.FileSystemPath ?? item.FullPath;
                                if (item.IsDirectory)
                                    VBFileIO.FileSystem.DeleteDirectory(path, VBFileIO.UIOption.OnlyErrorDialogs, VBFileIO.RecycleOption.SendToRecycleBin);
                                else
                                    VBFileIO.FileSystem.DeleteFile(path, VBFileIO.UIOption.OnlyErrorDialogs, VBFileIO.RecycleOption.SendToRecycleBin);
                                Interlocked.Increment(ref deleted);
                            }
                        }, ct);
                    });
                    ApplyCurrentListing();
                    ShowToast($"已将 {deleted} 个项目移到回收站");
                }
                catch (OperationCanceledException)
                {
                    ShowToast("已取消删除。");
                    ApplyCurrentListing();
                }
                catch (Exception ex)
                {
                    MessageDialog.Error(this, "删除失败", ex.Message);
                    ApplyCurrentListing();
                }
            }
        }

        private async Task RenameSelectionAsync()
        {
            var selection = GetNonParentSelection();
            if (selection.Count != 1)
            {
                MessageDialog.Info(this, "重命名", "请选择一个项目后再重命名。");
                return;
            }
            var item = selection[0];
            var newName = InputDialog.Show(this, "重命名", "请输入新的名称：", item.Name, okText: "重命名");
            if (newName == null) return;
            newName = newName.Trim();
            if (newName.Length == 0 || newName == item.Name) return;
            if (newName == "." || newName == ".." || newName.EndsWith(" ") || newName.EndsWith(".") ||
                newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || newName.Contains("/") || newName.Contains("\\"))
            {
                MessageDialog.Warn(this, "重命名", "名称无效，不能包含下列字符： \\ / : * ? \" < > |，也不能以点或空格结尾。");
                return;
            }

            if (_mode == BrowseMode.Archive && _listing != null)
            {
                if (string.IsNullOrEmpty(item.RawArchivePath)) return;
                var parent = FormatUtils.GetParentArchiveFolder(item.RawArchivePath!);
                var newRaw = FormatUtils.CombineArchivePath(parent, newName);
                var newFull = FormatUtils.CombineArchivePath(FormatUtils.GetParentArchiveFolder(item.FullPath), newName);
                try
                {
                    await RunBusyAsync("正在重命名", "正在更新压缩包...", false, async (progress, ct) =>
                    {
                        await _zip.RenameEntryAsync(_archivePath, item.RawArchivePath!, newRaw, _archivePassword, ct);
                    });
                    if (_searchActive) ApplyCurrentListing();
                    else await ReloadArchiveAsync(newFull);
                    ShowToast("已重命名为：" + newName);
                }
                catch (Exception ex)
                {
                    MessageDialog.Error(this, "重命名失败", ex.Message);
                }
            }
            else
            {
                var sourcePath = item.FileSystemPath ?? item.FullPath;
                var dir = Path.GetDirectoryName(sourcePath);
                if (string.IsNullOrEmpty(dir)) return;
                var target = Path.Combine(dir, newName);
                if (File.Exists(target) || Directory.Exists(target))
                {
                    MessageDialog.Warn(this, "重命名", "当前文件夹中已存在同名项目。");
                    return;
                }
                try
                {
                    if (item.IsDirectory) Directory.Move(sourcePath, target);
                    else File.Move(sourcePath, target);
                    ApplyCurrentListing(target);
                    ShowToast("已重命名为：" + newName);
                }
                catch (Exception ex)
                {
                    MessageDialog.Error(this, "重命名失败", ex.Message);
                }
            }
        }

        // ====================================================================== context menu

        private void BuildItemContextMenu()
        {
            _itemContextMenu = new ContextMenu();
            MenuItem Make(string header, RoutedEventHandler handler, string gesture = "")
            {
                var mi = new MenuItem { Header = header, InputGestureText = gesture };
                mi.Click += handler;
                return mi;
            }
            _ctxOpen = Make("打开", async (_, _) => { if (_selectedItem != null) await ActivateItemAsync(_selectedItem); });
            _ctxExtractHere = Make("解压到当前文件夹", async (_, _) =>
            {
                var archive = GetSingleSelectedArchivePath();
                if (archive != null) await QuickExtractArchiveAsync(archive, false);
            });
            _ctxExtractFolder = Make("解压到同名文件夹", async (_, _) =>
            {
                var archive = GetSingleSelectedArchivePath();
                if (archive != null) await QuickExtractArchiveAsync(archive, true);
            });
            _ctxExtract = Make("解压到...", async (_, _) =>
            {
                if (_mode == BrowseMode.Archive)
                {
                    await ExtractToAsync();
                    return;
                }
                var archive = GetSingleSelectedArchivePath();
                if (archive != null) await OpenArchiveAndExtractToAsync(archive);
            });
            _ctxRename = Make("重命名...", async (_, _) => await RenameSelectionAsync(), "F2");
            _ctxDelete = Make("删除", async (_, _) => await DeleteSelectionAsync(), "Delete");
            _ctxZip = Make("添加到新压缩包...", async (_, _) =>
            {
                var files = GetNonParentSelection().Where(i => !string.IsNullOrEmpty(i.FileSystemPath)).Select(i => i.FileSystemPath!).ToList();
                if (files.Count > 0) await CreateNewArchiveWithSourcesAsync(files);
            });
            _ctxCopyPath = Make("复制路径", (_, _) => CopySelectedPath());
            _ctxLocate = Make("在资源管理器中显示", (_, _) =>
            {
                var path = GetNonParentSelection().Select(i => i.FileSystemPath).FirstOrDefault(p => !string.IsNullOrEmpty(p));
                if (!string.IsNullOrEmpty(path)) DialogHelpers.RevealInExplorer(path!);
            });

            _itemContextMenu.Items.Add(_ctxOpen);
            _itemContextMenu.Items.Add(_ctxExtractHere);
            _itemContextMenu.Items.Add(_ctxExtractFolder);
            _itemContextMenu.Items.Add(_ctxExtract);
            _itemContextMenu.Items.Add(new Separator());
            _itemContextMenu.Items.Add(_ctxZip);
            _itemContextMenu.Items.Add(_ctxRename);
            _itemContextMenu.Items.Add(_ctxDelete);
            _itemContextMenu.Items.Add(new Separator());
            _itemContextMenu.Items.Add(_ctxCopyPath);
            _itemContextMenu.Items.Add(_ctxLocate);
            foreach (var lb in _lists) lb.ContextMenu = _itemContextMenu;
        }

        private void UpdateItemContextMenu()
        {
            if (_itemContextMenu == null) return;
            var selection = GetNonParentSelection();
            var count = selection.Count;
            var archiveMode = _mode == BrowseMode.Archive;
            if (archiveMode)
            {
                _ctxOpen.Visibility = Visibility.Visible;
                _ctxOpen.IsEnabled = count == 1;
                _ctxOpen.Header = count == 1 && selection[0].IsDirectory ? "打开文件夹" : "打开（解压后查看）";
                _ctxExtractHere.Visibility = Visibility.Collapsed;
                _ctxExtractFolder.Visibility = Visibility.Collapsed;
                _ctxExtract.Visibility = Visibility.Visible;
                _ctxExtract.IsEnabled = count > 0;
                _ctxExtract.Header = count > 1 ? $"解压选中的 {count} 个项目到..." : "解压到...";
                _ctxZip.Visibility = Visibility.Collapsed;
                _ctxRename.Visibility = Visibility.Visible;
                _ctxRename.IsEnabled = count == 1;
                _ctxDelete.Visibility = Visibility.Visible;
                _ctxDelete.IsEnabled = count > 0;
                _ctxCopyPath.Visibility = Visibility.Visible;
                _ctxCopyPath.IsEnabled = count > 0;
                _ctxLocate.Visibility = Visibility.Collapsed;
            }
            else
            {
                var singleArchive = count == 1 && !selection[0].IsDirectory && FormatUtils.IsOpenableArchive(selection[0].FullPath);
                _ctxOpen.Visibility = Visibility.Visible;
                _ctxOpen.IsEnabled = count == 1;
                _ctxOpen.Header = count == 1 && selection[0].IsDirectory ? "打开文件夹" : singleArchive ? "用 ZipKeeper 打开" : "打开";
                _ctxExtractHere.Visibility = singleArchive ? Visibility.Visible : Visibility.Collapsed;
                _ctxExtractFolder.Visibility = singleArchive ? Visibility.Visible : Visibility.Collapsed;
                _ctxExtract.Visibility = singleArchive ? Visibility.Visible : Visibility.Collapsed;
                _ctxExtract.IsEnabled = singleArchive;
                _ctxExtract.Header = "解压到...";
                if (singleArchive)
                {
                    var baseName = DialogHelpers.GetArchiveBaseName(selection[0].Name);
                    _ctxExtractFolder.Header = string.IsNullOrWhiteSpace(baseName) ? "解压到同名文件夹" : $"解压到“{baseName}”文件夹";
                }
                _ctxZip.Visibility = Visibility.Visible;
                _ctxZip.IsEnabled = count > 0;
                _ctxRename.Visibility = Visibility.Visible;
                _ctxRename.IsEnabled = count == 1;
                _ctxDelete.Visibility = Visibility.Visible;
                _ctxDelete.IsEnabled = count > 0;
                _ctxCopyPath.Visibility = Visibility.Visible;
                _ctxCopyPath.IsEnabled = count > 0;
                _ctxLocate.Visibility = Visibility.Visible;
                _ctxLocate.IsEnabled = count > 0;
            }
        }

        private void CopySelectedPath()
        {
            var selection = GetNonParentSelection();
            if (selection.Count == 0) return;
            var text = string.Join(Environment.NewLine, selection.Select(i => _mode == BrowseMode.Archive ? i.FullPath : (i.FileSystemPath ?? i.FullPath)));
            try
            {
                Clipboard.SetText(text);
                ShowToast("已复制路径");
            }
            catch (Exception ex)
            {
                ShowToast("复制失败：" + ex.Message, true);
            }
        }

        // ====================================================================== search

        private void FocusSearchBox()
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        }

        private void ClearSearchInternal()
        {
            _searchTimer.Stop();
            if (SearchBox.Text.Length > 0)
            {
                _suppressSearchTextChanged = true;
                SearchBox.Text = "";
                _suppressSearchTextChanged = false;
            }
            _searchQuery = "";
            _searchActive = false;
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressSearchTextChanged) return;
            var text = SearchBox.Text;
            if (string.IsNullOrWhiteSpace(text))
            {
                _searchTimer.Stop();
                if (_searchActive || _searchQuery.Length > 0)
                {
                    _searchQuery = "";
                    _searchActive = false;
                    ApplyCurrentListing();
                }
                return;
            }
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private void ApplySearchFromBox(bool force)
        {
            var query = SearchBox.Text.Trim();
            if (!force && query == _searchQuery && _searchActive == (query.Length > 0)) return;
            _searchQuery = query;
            _searchActive = query.Length > 0;
            ApplyCurrentListing();
        }

        private void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                _searchTimer.Stop();
                ApplySearchFromBox(true);
                ActiveList.Focus();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                ClearSearchInternal();
                ApplyCurrentListing();
            }
            else if (e.Key == Key.Down)
            {
                e.Handled = true;
                ActiveList.Focus();
            }
        }

        private void SearchButton_Click(object sender, RoutedEventArgs e)
        {
            _searchTimer.Stop();
            if (string.IsNullOrWhiteSpace(SearchBox.Text))
            {
                ShowToast("请输入要查找的关键词。");
                FocusSearchBox();
                return;
            }
            ApplySearchFromBox(true);
        }

        private void UpdateAdvancedMenuState()
        {
            if (AdvancedSearchButton.ContextMenu == null) return;
            foreach (var mi in AdvancedSearchButton.ContextMenu.Items.OfType<MenuItem>())
            {
                var tag = mi.Tag as string;
                if (tag == "Recursive") mi.IsChecked = _searchRecursive;
                else if (tag == "CaseSensitive") mi.IsChecked = _searchCaseSensitive;
            }
        }

        private void AdvancedSearchButton_Click(object sender, RoutedEventArgs e)
        {
            UpdateAdvancedMenuState();
            if (AdvancedSearchButton.ContextMenu == null) return;
            AdvancedSearchButton.ContextMenu.PlacementTarget = AdvancedSearchButton;
            AdvancedSearchButton.ContextMenu.Placement = PlacementMode.Bottom;
            AdvancedSearchButton.ContextMenu.IsOpen = true;
        }

        private void AdvancedSearchMenu_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem mi) return;
            var tag = mi.Tag as string;
            if (tag == "Clear")
            {
                ClearSearchInternal();
                ApplyCurrentListing();
                return;
            }
            if (tag == "Recursive")
            {
                _searchRecursive = mi.IsChecked;
                _settings.RecursiveSearch = _searchRecursive;
            }
            else if (tag == "CaseSensitive")
            {
                _searchCaseSensitive = mi.IsChecked;
                _settings.CaseSensitiveSearch = _searchCaseSensitive;
            }
            SettingsService.Save(_settings);
            if (_searchActive)
            {
                _searchQuery = SearchBox.Text.Trim();
                ApplyCurrentListing();
            }
            ShowToast(_searchRecursive ? "搜索范围：包含所有子文件夹（整包搜索）" : "搜索范围：仅当前目录");
        }

        // ====================================================================== busy overlay / toast

        private async Task ShowBusyDelayedAsync(CancellationTokenSource busyCts, CancellationToken token)
        {
            try { await Task.Delay(140, token); }
            catch (OperationCanceledException) { return; }
            if (ReferenceEquals(_busyCts, busyCts))
            {
                BusyOverlay.Visibility = Visibility.Visible;
            }
        }

        private async Task<T> RunBusyAsync<T>(string title, string initialStatus, bool allowCancel, Func<IProgress<OperationProgress>, CancellationToken, Task<T>> action)
        {
            var cts = new CancellationTokenSource();
            _busyCts = cts;
            BusyTitle.Text = title;
            BusyStatus.Text = initialStatus;
            BusyPercent.Text = "";
            BusyProgress.Value = 0;
            BusyCancelButton.Visibility = allowCancel ? Visibility.Visible : Visibility.Collapsed;
            BusyCancelButton.IsEnabled = true;
            BusyCancelButton.Content = "取消";

            var progress = new Progress<OperationProgress>(p =>
            {
                if (!ReferenceEquals(_busyCts, cts)) return;
                if (!string.IsNullOrEmpty(p.Message)) BusyStatus.Text = p.Message;
                if (p.Percent >= 0)
                {
                    var percent = Math.Max(0, Math.Min(100, p.Percent));
                    BusyProgress.Value = percent;
                    BusyPercent.Text = percent + "%";
                }
            });

            var delayTask = ShowBusyDelayedAsync(cts, cts.Token);
            try
            {
                return await action(progress, cts.Token);
            }
            finally
            {
                if (ReferenceEquals(_busyCts, cts)) _busyCts = null;
                cts.Cancel();
                BusyOverlay.Visibility = Visibility.Collapsed;
                _ = delayTask;
                cts.Dispose();
            }
        }

        private async Task RunBusyAsync(string title, string initialStatus, bool allowCancel, Func<IProgress<OperationProgress>, CancellationToken, Task> action)
        {
            await RunBusyAsync<object?>(title, initialStatus, allowCancel, async (progress, ct) =>
            {
                await action(progress, ct);
                return null;
            });
        }

        private void BusyCancelButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _busyCts?.Cancel();
                BusyStatus.Text = "正在取消...";
                BusyCancelButton.IsEnabled = false;
            }
            catch { /* ignore */ }
        }

        private void ShowToast(string message, bool isError = false)
        {
            ToastText.Text = message;
            ToastBorder.Background = new SolidColorBrush(isError ? Color.FromRgb(0x8E, 0x2F, 0x2A) : Color.FromRgb(0x1F, 0x2C, 0x3C));
            ToastBorder.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        // ====================================================================== toolbar tools / toolbox

        private bool EnsureArchiveOpen()
        {
            if (_mode == BrowseMode.Archive && _listing != null) return true;
            MessageDialog.Info(this, "提示", "请先打开一个压缩包，再使用此功能。");
            return false;
        }

        private async void ToolboxButton_Click(object sender, RoutedEventArgs e) => await ShowToolboxAsync();

        private async Task ShowToolboxAsync()
        {
            var dialog = new ToolboxDialog { Owner = this };
            if (dialog.ShowDialog() != true) return;
            switch (dialog.SelectedAction)
            {
                case ToolboxAction.NewArchive:
                    await NewArchiveAsync();
                    break;
                case ToolboxAction.BatchExtract:
                    await BatchExtractAsync();
                    break;
                case ToolboxAction.TestArchive:
                    await TestArchiveAsync();
                    break;
                case ToolboxAction.ImageCompress:
                    ShowImageCompressDialog();
                    break;
                case ToolboxAction.VideoCompress:
                    ShowVideoCompressDialog();
                    break;
                case ToolboxAction.PdfCompress:
                    ShowPdfCompressDialog();
                    break;
            }
        }

        private async Task TestArchiveAsync()
        {
            if (!EnsureArchiveOpen()) return;
            var password = _archivePassword;
            while (true)
            {
                try
                {
                    await RunBusyAsync("正在测试压缩包", "正在校验压缩包完整性...", true, async (progress, ct) =>
                    {
                        await _zip.TestAsync(_archivePath, password, progress, ct);
                    });
                    MessageDialog.Info(this, "测试完成", $"“{Path.GetFileName(_archivePath)}”完整无损，没有发现错误。");
                    return;
                }
                catch (OperationCanceledException)
                {
                    ShowToast("已取消测试。");
                    return;
                }
                catch (ArchiveOperationException ex) when (ex.IsPasswordError)
                {
                    var entered = InputDialog.Show(this, "输入密码", "该压缩包已加密，请输入测试密码：", password, isPassword: true, okText: "测试");
                    if (entered == null) return;
                    password = entered;
                    _archivePassword = entered;
                }
                catch (Exception ex)
                {
                    MessageDialog.Error(this, "测试失败", "压缩包可能已损坏，或包含无法读取的内容。", ex.Message);
                    return;
                }
            }
        }

        private void ShowArchiveInfo()
        {
            if (!EnsureArchiveOpen() || _listing == null) return;
            var info = new FileInfo(_archivePath);
            var format = FormatUtils.GetFormatDisplayName(_listing.Format, _archivePath);
            var lines = new List<string>
            {
                "压缩包：" + _archivePath,
                "格式：" + format + (string.IsNullOrEmpty(_listing.Method) ? "" : "（" + _listing.Method + "）"),
                "文件大小：" + FormatUtils.FormatSize(info.Length),
                "解压后大小：" + FormatUtils.FormatSize(_listing.TotalUncompressedSize),
                "压缩比：" + FormatUtils.FormatRatio(_listing.TotalUncompressedSize, _listing.TotalPackedSize),
                "文件数量：" + _listing.FileCount + " 个",
                "文件夹数量：" + _listing.FolderCount + " 个",
                "加密：" + (_listing.HasEncryptedEntries ? "是（部分或全部内容已加密）" : "否"),
                "修改时间：" + FormatUtils.FormatDateTime(info.LastWriteTime),
            };
            MessageDialog.Info(this, "压缩包信息", $"“{Path.GetFileName(_archivePath)}”的信息如下：", string.Join("\n", lines));
        }

        private void ShowSettings()
        {
            var dialog = new SettingsDialog(_settings) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            _settings.OpenFolderAfterExtract = dialog.Settings.OpenFolderAfterExtract;
            _settings.ConfirmBeforeDelete = dialog.Settings.ConfirmBeforeDelete;
            _settings.RestoreLastLocation = dialog.Settings.RestoreLastLocation;
            _settings.RecursiveSearch = dialog.Settings.RecursiveSearch;
            _settings.CaseSensitiveSearch = dialog.Settings.CaseSensitiveSearch;
            _settings.LastArchivePath = dialog.Settings.LastArchivePath;
            _searchRecursive = _settings.RecursiveSearch;
            _searchCaseSensitive = _settings.CaseSensitiveSearch;
            UpdateAdvancedMenuState();
            SettingsService.Save(_settings);

            var integrationError = false;
            var modernWarning = (string?)null;
            try
            {
                var shell = new ShellIntegrationService();
                shell.Apply(dialog.AssociateArchives, dialog.ShellContextMenu, ShellIntegrationService.CurrentExecutablePath);
                if (dialog.ShellContextMenu && !string.IsNullOrEmpty(shell.LastModernMenuError) && !shell.IsModernMenuInstalled(true))
                    modernWarning = shell.LastModernMenuError;
            }
            catch (Exception ex)
            {
                integrationError = true;
                MessageDialog.Error(this, "资源管理器集成设置失败", "无法更新文件关联或右键菜单。", ex.Message);
            }

            if (_searchActive)
            {
                _searchQuery = SearchBox.Text.Trim();
                ApplyCurrentListing();
            }
            if (integrationError) ShowToast("设置已保存，但资源管理器集成更新失败。", true);
            else if (modernWarning != null)
            {
                MessageDialog.Warn(this, "Windows 11 现代右键菜单未启用",
                    "经典右键菜单已启用，但 Windows 11 一级菜单与二级子菜单未能注册。",
                    modernWarning + "\n\n可尝试：在 Windows 设置中开启“开发者模式”，或运行 installer\\trust-dev-cert.ps1 信任开发证书后重新保存设置。");
                ShowToast("设置已保存；现代右键菜单注册失败", true);
            }
            else if (dialog.AssociateArchives) ShowToast("设置已保存，已启用压缩包文件关联");
            else ShowToast("设置已保存");
        }

        private void ShowFeedback()
        {
            var ffmpeg = MediaToolsService.FindFfmpeg();
            var qpdf = MediaToolsService.FindQpdf();
            var archivePart = _mode == BrowseMode.Archive && _listing != null
                ? $"当前压缩包：{Path.GetFileName(_archivePath)}（{FormatUtils.GetFormatDisplayName(_listing.Format, _archivePath)}，{_listing.FileCount} 个文件）"
                : "当前压缩包：未打开";
            var diagnostics = string.Join("\n", new[]
            {
                "程序：ZipKeeper " + AppInfo.Version + "（WPF / .NET 5 · 自包含版）",
                "系统：" + Environment.OSVersion.VersionString + " · " + (Environment.Is64BitOperatingSystem ? "64 位" : "32 位"),
                "内置 7-Zip：" + SafeSevenZipPath(),
                archivePart,
                "内置 FFmpeg（视频压缩）：" + (ffmpeg ?? "内置组件缺失"),
                "内置 qpdf（PDF 压缩）：" + (qpdf ?? "内置组件缺失"),
            });
            var dialog = new FeedbackDialog(diagnostics) { Owner = this };
            dialog.ShowDialog();
        }

        private static string SafeSevenZipPath()
        {
            try { return SevenZipService.SevenZipPath; }
            catch (Exception ex) { return "未找到（" + ex.Message + "）"; }
        }

        private async Task BatchExtractAsync()
        {
            var initial = _mode == BrowseMode.Archive ? Path.GetDirectoryName(_archivePath) : _fsFolder;
            var folder = DialogHelpers.PickFolder(this, "选择包含压缩包的文件夹", initial);
            if (string.IsNullOrEmpty(folder)) return;
            List<string> archives;
            try
            {
                archives = Directory.GetFiles(folder!, "*", SearchOption.TopDirectoryOnly)
                    .Where(FormatUtils.IsOpenableArchive)
                    .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
            catch (Exception ex)
            {
                MessageDialog.Error(this, "批量解压", "无法读取所选文件夹：" + ex.Message);
                return;
            }
            if (archives.Count == 0)
            {
                MessageDialog.Info(this, "批量解压", "所选文件夹中没有找到支持的压缩包文件。");
                return;
            }
            if (!MessageDialog.Confirm(this, "批量解压", $"找到 {archives.Count} 个压缩包。\n将分别解压到各自同名的子文件夹中，是否继续？", "开始解压"))
                return;

            var succeeded = 0;
            var failed = 0;
            var errors = new List<string>();
            try
            {
                await RunBusyAsync("批量解压", "正在准备...", true, async (progress, ct) =>
                {
                    for (int i = 0; i < archives.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        var archive = archives[i];
                        var destName = DialogHelpers.GetArchiveBaseName(archive);
                        if (string.IsNullOrWhiteSpace(destName)) destName = Path.GetFileNameWithoutExtension(archive) + "_extracted";
                        var destination = Path.Combine(folder!, destName);
                        var index = i;
                        var count = archives.Count;
                        var mapped = new DelegatingProgress(p =>
                        {
                            var percent = p.Percent < 0 ? 0 : Math.Max(0, Math.Min(100, p.Percent));
                            progress.Report(new OperationProgress((int)((index * 100.0 + percent) / count),
                                $"正在解压 ({index + 1}/{count})：{Path.GetFileName(archive)}"));
                        });
                        try
                        {
                            await _zip.ExtractAsync(new ExtractOptions
                            {
                                ArchivePath = archive,
                                DestinationDirectory = destination,
                                OverwriteExisting = true,
                            }, mapped, ct);
                            succeeded++;
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            failed++;
                            errors.Add($"{Path.GetFileName(archive)}：{ex.Message}");
                        }
                    }
                    progress.Report(new OperationProgress(100, "批量解压完成"));
                });
                var summary = $"批量解压完成：成功 {succeeded} 个" + (failed > 0 ? $"，失败 {failed} 个。" : "。");
                MessageDialog.Info(this, "批量解压", summary, errors.Count > 0 ? string.Join("\n", errors.Take(10)) : null);
            }
            catch (OperationCanceledException)
            {
                ShowToast($"已取消批量解压（已完成 {succeeded} 个）");
            }
        }

        private List<string> GetSelectedFileSystemFiles(params string[] extensions)
        {
            if (_mode != BrowseMode.FileSystem) return new List<string>();
            var list = new List<string>();
            foreach (var item in GetNonParentSelection())
            {
                if (item.IsDirectory) continue;
                var path = item.FileSystemPath ?? item.FullPath;
                if (!File.Exists(path)) continue;
                if (extensions.Length == 0 || extensions.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                    list.Add(path);
            }
            return list;
        }

        private void ShowImageCompressDialog()
        {
            var initial = GetSelectedFileSystemFiles(".jpg", ".jpeg", ".png", ".bmp");
            var dialog = new ImageCompressDialog(initial) { Owner = this };
            dialog.ShowDialog();
        }

        private void ShowVideoCompressDialog()
        {
            var initial = GetSelectedFileSystemFiles(".mp4", ".mov", ".mkv", ".avi", ".wmv", ".flv", ".webm", ".m4v", ".ts", ".mpg", ".mpeg");
            var dialog = new VideoCompressDialog(initial) { Owner = this };
            dialog.ShowDialog();
        }

        private void ShowPdfCompressDialog()
        {
            var initial = GetSelectedFileSystemFiles(".pdf");
            var dialog = new PdfCompressDialog(initial) { Owner = this };
            dialog.ShowDialog();
        }

        private void VideoCompressButton_Click(object sender, RoutedEventArgs e) => ShowVideoCompressDialog();
        private void ImageCompressButton_Click(object sender, RoutedEventArgs e) => ShowImageCompressDialog();
        private void PdfCompressButton_Click(object sender, RoutedEventArgs e) => ShowPdfCompressDialog();

        // ====================================================================== menus & path dropdown

        private async void OpenArchiveMenu_Click(object sender, RoutedEventArgs e) => await OpenArchiveDialogAsync();
        private async void NewArchiveMenu_Click(object sender, RoutedEventArgs e) => await NewArchiveAsync();
        private void CloseArchiveMenu_Click(object sender, RoutedEventArgs e) => CloseArchive();
        private async void TestArchiveMenu_Click(object sender, RoutedEventArgs e) => await TestArchiveAsync();
        private void ArchiveInfoMenu_Click(object sender, RoutedEventArgs e) => ShowArchiveInfo();
        private void SettingsMenu_Click(object sender, RoutedEventArgs e) => ShowSettings();
        private void FeedbackButton_Click(object sender, RoutedEventArgs e) => ShowFeedback();
        private void AboutMenu_Click(object sender, RoutedEventArgs e) => new AboutDialog { Owner = this }.ShowDialog();

        private void MenuButton_Click(object sender, RoutedEventArgs e)
        {
            if (MenuButton.ContextMenu == null) return;
            MenuButton.ContextMenu.PlacementTarget = MenuButton;
            MenuButton.ContextMenu.Placement = PlacementMode.Bottom;
            MenuButton.ContextMenu.IsOpen = true;
        }

        private void PathDropDownButton_Click(object sender, RoutedEventArgs e)
        {
            if (PathDropDownButton.ContextMenu == null) return;
            foreach (var mi in PathDropDownButton.ContextMenu.Items.OfType<MenuItem>())
            {
                var tag = mi.Tag as string;
                switch (tag)
                {
                    case "root":
                        mi.IsEnabled = _mode == BrowseMode.Archive && _listing != null && !string.IsNullOrEmpty(_archiveFolder);
                        break;
                    case "up":
                        mi.IsEnabled = CanGoUp();
                        break;
                    case "explorer":
                        mi.Header = _mode == BrowseMode.Archive ? "在资源管理器中显示压缩包" : "在资源管理器中打开当前文件夹";
                        break;
                }
            }
            PathDropDownButton.ContextMenu.PlacementTarget = PathDropDownButton;
            PathDropDownButton.ContextMenu.Placement = PlacementMode.Bottom;
            PathDropDownButton.ContextMenu.IsOpen = true;
        }

        private async void PathMenu_Open_Click(object sender, RoutedEventArgs e) => await OpenArchiveDialogAsync();

        private void PathMenu_Copy_Click(object sender, RoutedEventArgs e)
        {
            var text = _mode == BrowseMode.Archive
                ? _archivePath + (string.IsNullOrEmpty(_archiveFolder) ? "" : "\\" + _archiveFolder.Replace("/", "\\"))
                : _fsFolder;
            try
            {
                Clipboard.SetText(text);
                ShowToast("已复制当前路径");
            }
            catch (Exception ex) { ShowToast("复制失败：" + ex.Message, true); }
        }

        private void PathMenu_Root_Click(object sender, RoutedEventArgs e)
        {
            if (_mode == BrowseMode.Archive && _listing != null) NavigateArchiveFolder("", true);
        }

        private async void PathMenu_Up_Click(object sender, RoutedEventArgs e) => await GoUpAsync();

        private void PathMenu_Explorer_Click(object sender, RoutedEventArgs e)
        {
            if (_mode == BrowseMode.Archive) DialogHelpers.RevealInExplorer(_archivePath);
            else DialogHelpers.OpenDirectory(_fsFolder);
        }

        private async void PathMenu_Refresh_Click(object sender, RoutedEventArgs e) => await RefreshCurrentAsync();

        // ====================================================================== window chrome & drag/drop & shortcuts

        private void Window_DragEnter(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private async void Window_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] paths) || paths.Length == 0) return;
            if (_mode == BrowseMode.Archive && _listing != null)
            {
                await AddSourcesToArchiveAsync(paths.ToList());
                return;
            }
            if (paths.Length == 1 && File.Exists(paths[0]) && FormatUtils.IsOpenableArchive(paths[0]))
            {
                await OpenArchiveAsync(paths[0]);
                return;
            }
            await CreateNewArchiveWithSourcesAsync(paths.ToList());
        }

        private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            if (ctrl && e.Key == Key.O)
            {
                e.Handled = true;
                await OpenArchiveDialogAsync();
            }
            else if (ctrl && e.Key == Key.N)
            {
                e.Handled = true;
                await NewArchiveAsync();
            }
            else if (ctrl && e.Key == Key.F)
            {
                e.Handled = true;
                FocusSearchBox();
            }
            else if (e.Key == Key.F5)
            {
                e.Handled = true;
                await RefreshCurrentAsync();
            }
        }

        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                return;
            }
            if (e.ButtonState != MouseButtonState.Pressed) return;
            try
            {
                if (WindowState == WindowState.Maximized)
                {
                    var pos = e.GetPosition(this);
                    var screenPoint = PointToScreen(pos);
                    var dpi = VisualTreeHelper.GetDpi(this);
                    var screenX = screenPoint.X / dpi.DpiScaleX;
                    var screenY = screenPoint.Y / dpi.DpiScaleY;
                    var restore = RestoreBounds;
                    var ratioX = pos.X / Math.Max(1.0, ActualWidth);
                    WindowState = WindowState.Normal;
                    Left = screenX - restore.Width * ratioX;
                    Top = screenY - Math.Min(pos.Y, 18);
                }
                DragMove();
            }
            catch { /* dragging is optional */ }
        }

        private void ToggleMaximize()
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void Window_StateChanged(object? sender, EventArgs e)
        {
            var maximized = WindowState == WindowState.Maximized;
            MaxIcon.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
            RestoreIcon.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
            MaximizeButton.ToolTip = maximized ? "还原" : "最大化";
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void MaximizeButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleMaximize();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        // ====================================================================== helpers

        private static ImageSource? LoadIconSource(string key)
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri($"pack://application:,,,/Assets/Icons/{key}.png", UriKind.Absolute);
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch
            {
                return null;
            }
        }
    }
}
