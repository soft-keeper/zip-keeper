using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ZipKeeper.Helpers;
using ZipKeeper.Models;

namespace ZipKeeper.Services
{
    public static class ArchiveBrowserService
    {
        private sealed class FolderAccumulator
        {
            public string Name { get; }
            public string FullPath { get; }
            public long Size { get; set; }
            public long Packed { get; set; }
            public DateTime? Modified { get; set; }
            public int FileCount { get; set; }
            public int FolderCount { get; set; }
            public bool Encrypted { get; set; }

            public FolderAccumulator(string name, string fullPath)
            {
                Name = name;
                FullPath = fullPath;
            }
        }

        public static List<BrowserItem> GetArchiveChildren(ArchiveListing listing, string currentFolder)
        {
            currentFolder = FormatUtils.NormalizeArchivePath(currentFolder);
            var prefix = string.IsNullOrEmpty(currentFolder) ? "" : currentFolder + "/";
            var folders = new Dictionary<string, FolderAccumulator>(StringComparer.OrdinalIgnoreCase);
            var files = new List<ArchiveEntry>();

            foreach (var entry in listing.Entries)
            {
                var path = entry.Path;
                if (string.IsNullOrEmpty(path)) continue;
                string rel;
                if (prefix.Length > 0)
                {
                    if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    rel = path.Substring(prefix.Length);
                }
                else
                {
                    rel = path;
                }
                if (string.IsNullOrEmpty(rel)) continue;

                var slash = rel.IndexOf('/');
                if (slash >= 0)
                {
                    var folderName = rel.Substring(0, slash);
                    var full = FormatUtils.CombineArchivePath(currentFolder, folderName);
                    if (!folders.ContainsKey(full)) folders[full] = new FolderAccumulator(folderName, full);
                }
                else if (entry.IsDirectory)
                {
                    var full = FormatUtils.CombineArchivePath(currentFolder, rel);
                    if (!folders.ContainsKey(full)) folders[full] = new FolderAccumulator(rel, full);
                }
                else
                {
                    files.Add(entry);
                }
            }

            var result = new List<BrowserItem>();
            foreach (var folder in folders.Values)
            {
                result.Add(CreateFolderItem(folder.Name, folder.FullPath, listing));
            }
            foreach (var file in files)
            {
                result.Add(CreateFileItem(file));
            }
            return result;
        }

        private static BrowserItem CreateFolderItem(string name, string folderPath, ArchiveListing listing, FolderAccumulator? acc = null)
        {
            acc ??= AggregateFolder(folderPath, listing);
            return new BrowserItem
            {
                Name = name,
                FullPath = folderPath,
                RawArchivePath = folderPath,
                IsDirectory = true,
                Size = acc.Size,
                PackedSize = acc.Packed,
                ShowSize = true,
                ShowPackedSize = true,
                Modified = acc.Modified,
                Encrypted = acc.Encrypted,
                TypeLabel = "文件夹",
                IconKey = "file_folder",
                SubFileCount = acc.FileCount,
                SubFolderCount = acc.FolderCount,
            };
        }

        private static FolderAccumulator AggregateFolder(string folderPath, ArchiveListing listing)
        {
            var folder = new FolderAccumulator(Path.GetFileName(folderPath.Replace('/', Path.DirectorySeparatorChar)) is { Length: > 0 } n ? n : folderPath, folderPath);
            var prefix = folderPath + "/";
            var subDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in listing.Entries)
            {
                if (!entry.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                var rel = entry.Path.Substring(prefix.Length);
                if (entry.IsDirectory)
                {
                    if (!string.IsNullOrEmpty(rel)) subDirs.Add(rel.TrimEnd('/'));
                    continue;
                }
                folder.Size += entry.Size;
                folder.Packed += entry.PackedSize;
                folder.FileCount++;
                folder.Encrypted |= entry.Encrypted;
                if (entry.Modified.HasValue && (!folder.Modified.HasValue || entry.Modified.Value > folder.Modified.Value))
                    folder.Modified = entry.Modified;
                var idx = rel.LastIndexOf('/');
                if (idx > 0) subDirs.Add(rel.Substring(0, idx));
            }
            folder.FolderCount = subDirs.Count;
            return folder;
        }

        public static BrowserItem CreateFileItem(ArchiveEntry entry)
        {
            return new BrowserItem
            {
                Name = entry.Name,
                FullPath = entry.Path,
                RawArchivePath = entry.Path,
                IsDirectory = false,
                Size = entry.Size,
                PackedSize = entry.PackedSize,
                ShowSize = true,
                ShowPackedSize = true,
                Modified = entry.Modified,
                Encrypted = entry.Encrypted,
                TypeLabel = FormatUtils.GetTypeLabel(entry.Name, false),
                IconKey = FormatUtils.GetFileIconKey(entry.Name, false),
            };
        }

        public static List<string> GetAllFolderPaths(ArchiveListing listing)
        {
            var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in listing.Entries)
            {
                var path = entry.Path;
                if (string.IsNullOrEmpty(path)) continue;
                if (entry.IsDirectory) dirs.Add(path);
                var idx = path.LastIndexOf('/');
                while (idx > 0)
                {
                    var parent = path.Substring(0, idx);
                    if (!dirs.Add(parent)) break;
                    idx = parent.LastIndexOf('/');
                }
            }
            return dirs.OrderBy(d => d, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static List<BrowserItem> SearchArchive(ArchiveListing listing, string currentFolder, string query, bool recursive, bool caseSensitive)
        {
            query = (query ?? "").Trim();
            if (query.Length == 0) return new List<BrowserItem>();
            var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            currentFolder = FormatUtils.NormalizeArchivePath(currentFolder);

            if (!recursive)
            {
                return GetArchiveChildren(listing, currentFolder)
                    .Where(i => i.Name.IndexOf(query, comparison) >= 0)
                    .ToList();
            }

            var results = new List<BrowserItem>();
            var basePrefix = string.IsNullOrEmpty(currentFolder) ? "" : currentFolder + "/";

            // Files across the entire archive.
            foreach (var entry in listing.Entries)
            {
                if (entry.IsDirectory) continue;
                if (entry.Name.IndexOf(query, comparison) < 0) continue;
                var item = CreateFileItem(entry);
                item.IsSearchResult = true;
                item.Name = RelativeDisplayName(entry.Path, basePrefix);
                results.Add(item);
            }

            // Directories across the entire archive.
            foreach (var dir in GetAllFolderPaths(listing))
            {
                var leaf = dir.Contains('/') ? dir.Substring(dir.LastIndexOf('/') + 1) : dir;
                if (leaf.IndexOf(query, comparison) < 0) continue;
                var item = CreateFolderItem(leaf, dir, listing);
                item.IsSearchResult = true;
                item.Name = RelativeDisplayName(dir, basePrefix);
                results.Add(item);
            }
            return results;
        }

        private static string RelativeDisplayName(string path, string basePrefix)
        {
            if (basePrefix.Length > 0 && path.StartsWith(basePrefix, StringComparison.OrdinalIgnoreCase))
                return path.Substring(basePrefix.Length);
            return path;
        }

        public static void SortItems(List<BrowserItem> items, string sortKey, bool ascending)
        {
            Comparison<BrowserItem> cmp;
            switch ((sortKey ?? "Name").ToLowerInvariant())
            {
                case "size":
                    cmp = (a, b) => a.Size.CompareTo(b.Size);
                    break;
                case "packedsize":
                    cmp = (a, b) => a.PackedSize.CompareTo(b.PackedSize);
                    break;
                case "type":
                    cmp = (a, b) => string.Compare(a.TypeLabel, b.TypeLabel, StringComparison.CurrentCultureIgnoreCase);
                    break;
                case "security":
                    cmp = (a, b) => a.Encrypted.CompareTo(b.Encrypted);
                    break;
                case "modified":
                    cmp = (a, b) => Nullable.Compare(a.Modified, b.Modified);
                    break;
                default:
                    cmp = (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
                    break;
            }
            items.Sort((a, b) =>
            {
                if (a.IsDirectory != b.IsDirectory) return a.IsDirectory ? -1 : 1;
                var c = cmp(a, b);
                if (c == 0) c = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
                return ascending ? c : -c;
            });
        }

        public static List<BrowserItem> GetFileSystemChildren(string directory)
        {
            var results = new List<BrowserItem>();
            if (!Directory.Exists(directory)) return results;
            IEnumerable<FileSystemInfo> infos;
            try
            {
                infos = new DirectoryInfo(directory).EnumerateFileSystemInfos();
            }
            catch
            {
                return results;
            }

            foreach (var info in infos)
            {
                try
                {
                    var isDir = (info.Attributes & FileAttributes.Directory) != 0;
                    var isDrive = false;
                    long size = 0;
                    var modified = info.LastWriteTime;
                    if (!isDir && info is FileInfo fi) size = fi.Length;
                    results.Add(new BrowserItem
                    {
                        Name = info.Name,
                        FullPath = info.FullName,
                        FileSystemPath = info.FullName,
                        IsDirectory = isDir,
                        Size = size,
                        PackedSize = 0,
                        ShowSize = !isDir,
                        ShowPackedSize = false,
                        Modified = modified,
                        Encrypted = (info.Attributes & FileAttributes.Encrypted) != 0,
                        TypeLabel = FormatUtils.GetTypeLabel(info.Name, isDir, isDrive),
                        IconKey = FormatUtils.GetFileIconKey(info.Name, isDir, isDrive),
                    });
                }
                catch
                {
                    // Skip entries that disappear or cannot be inspected while enumerating.
                }
            }
            return results;
        }

        public static string GetFileSystemTypeLabel(string directory, bool isDriveRoot)
        {
            if (isDriveRoot) return "本地磁盘";
            return "文件夹";
        }
    }
}
