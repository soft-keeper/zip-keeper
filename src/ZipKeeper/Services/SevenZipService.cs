using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ZipKeeper.Helpers;
using ZipKeeper.Models;

namespace ZipKeeper.Services
{
    /// <summary>
    /// Wraps the bundled 7-Zip console engine. All operations are asynchronous and stream
    /// progress percentages from 7-Zip's -bsp1 output.
    /// </summary>
    public sealed class SevenZipService
    {
        private static readonly Lazy<string> LazySevenZipPath = new Lazy<string>(LocateSevenZip);
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly Regex PercentRegex = new Regex(@"(\d{1,3})%", RegexOptions.Compiled);

        public static string SevenZipPath => LazySevenZipPath.Value;

        private static string LocateSevenZip()
        {
            // Only the engine bundled with the application is used; never rely on software installed on the machine.
            var bundled = Path.Combine(AppContext.BaseDirectory, "Tools", "7z", "7z.exe");
            if (File.Exists(bundled)) return bundled;
            throw new FileNotFoundException("内置压缩引擎缺失（Tools\\7z\\7z.exe）。请重新解压完整的程序包后重试。");
        }

        public static bool IsTarGzName(string path)
        {
            var lower = path.ToLowerInvariant();
            return lower.EndsWith(".tar.gz", StringComparison.Ordinal) || lower.EndsWith(".tgz", StringComparison.Ordinal);
        }

        // ------------------------------------------------------------------ listing

        public async Task<ArchiveListing> ListAsync(string archivePath, string? password = null, CancellationToken ct = default)
        {
            if (!File.Exists(archivePath))
                throw new ArchiveOperationException("找不到压缩包文件：" + archivePath);

            var listing = await ListSingleArchiveAsync(archivePath, password, ct).ConfigureAwait(false);

            // 7-Zip CLI treats .tar.gz as a single stream. Unwrap it so the user sees the real tar entries.
            if (IsTarGzName(archivePath) && string.Equals(listing.Format, "gzip", StringComparison.OrdinalIgnoreCase))
            {
                var tempDir = CreateTempDirectory();
                try
                {
                    var innerTar = await ExtractGzipToTarAsync(archivePath, tempDir, null, ct).ConfigureAwait(false);
                    var inner = await ListSingleArchiveAsync(innerTar, null, ct).ConfigureAwait(false);
                    inner.ArchivePath = archivePath;
                    inner.Format = "tar.gz";
                    inner.PhysicalSize = new FileInfo(archivePath).Length;
                    return inner;
                }
                finally
                {
                    TryDeleteDirectory(tempDir);
                }
            }

            return listing;
        }

        private async Task<ArchiveListing> ListSingleArchiveAsync(string archivePath, string? password, CancellationToken ct)
        {
            var args = new List<string> { "l", "-slt", "-sccUTF-8", "-y" };
            if (!string.IsNullOrEmpty(password)) args.Add("-p" + password);
            args.Add("--");
            args.Add(archivePath);
            var result = await RunAsync(args, null, null, "", ct).ConfigureAwait(false);
            if (result.ExitCode != 0) throw CreateException(result);
            return ParseListing(result.StdOut, archivePath);
        }

        public static ArchiveListing ParseListing(string output, string archivePath)
        {
            var listing = new ArchiveListing { ArchivePath = archivePath };
            var lines = (output ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            var separatorIndex = -1;
            var headerStart = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].Trim();
                if (headerStart < 0 && trimmed == "--") headerStart = i;
                if (headerStart >= 0 && trimmed.StartsWith("----------", StringComparison.Ordinal))
                {
                    separatorIndex = i;
                    break;
                }
            }

            if (headerStart >= 0 && separatorIndex > headerStart)
            {
                var header = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = headerStart + 1; i < separatorIndex; i++) AddKeyValue(header, lines[i]);
                if (header.TryGetValue("Type", out var type)) listing.Format = type.Trim();
                if (header.TryGetValue("Method", out var method)) listing.Method = method.Trim();
                if (header.TryGetValue("Solid", out var solid)) listing.Solid = solid.Trim() == "+";
                if (header.TryGetValue("Physical Size", out var physical) && long.TryParse(physical.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size))
                    listing.PhysicalSize = size;
            }

            if (string.IsNullOrEmpty(listing.Format))
                listing.Format = FormatUtils.GetArchiveFormatFromPath(archivePath);

            if (separatorIndex < 0)
            {
                // A technically valid empty listing (or an output we did not expect).
                if (!string.IsNullOrWhiteSpace(output) && output.IndexOf("Everything is Ok", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    // Leave entries empty; the caller has already checked the exit code.
                }
                return listing;
            }

            var block = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void Flush()
            {
                if (block.Count == 0) return;
                if (block.TryGetValue("Path", out var rawPath) && !string.IsNullOrWhiteSpace(rawPath))
                {
                    var normalized = FormatUtils.NormalizeArchivePath(rawPath.Trim());
                    if (!string.IsNullOrEmpty(normalized) && normalized != ".")
                    {
                        var isDir = block.TryGetValue("Folder", out var folder) && folder.Trim() == "+";
                        var entry = new ArchiveEntry
                        {
                            Path = normalized,
                            IsDirectory = isDir,
                            Modified = ParseDate(block, "Modified"),
                            Encrypted = block.TryGetValue("Encrypted", out var enc) && enc.Trim() == "+",
                            Method = block.TryGetValue("Method", out var m) ? m.Trim() : "",
                            Attributes = block.TryGetValue("Attributes", out var a) ? a.Trim() : "",
                            Crc = block.TryGetValue("CRC", out var c) ? c.Trim() : "",
                        };
                        if (block.TryGetValue("Size", out var sizeText) && long.TryParse(sizeText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var uncompressed))
                            entry.Size = uncompressed;
                        if (block.TryGetValue("Packed Size", out var packedText) && long.TryParse(packedText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var packed))
                            entry.PackedSize = packed;
                        if (isDir)
                        {
                            entry.Size = 0;
                            entry.PackedSize = 0;
                        }
                        listing.Entries.Add(entry);
                    }
                }
                block.Clear();
            }

            for (int i = separatorIndex + 1; i < lines.Length; i++)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    Flush();
                    continue;
                }
                if (line.StartsWith("Path = ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("Path=", StringComparison.OrdinalIgnoreCase))
                {
                    if (block.ContainsKey("Path")) Flush();
                }
                AddKeyValue(block, line);
            }
            Flush();
            return listing;
        }

        private static void AddKeyValue(Dictionary<string, string> dict, string line)
        {
            var idx = line.IndexOf('=');
            if (idx <= 0) return;
            var key = line.Substring(0, idx).Trim();
            var value = line.Substring(idx + 1).Trim();
            if (key.Length == 0) return;
            dict[key] = value;
        }

        private static DateTime? ParseDate(Dictionary<string, string> block, string key)
        {
            if (!block.TryGetValue(key, out var text) || string.IsNullOrWhiteSpace(text)) return null;
            text = text.Trim();
            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var dt)) return dt;
            if (text.Length >= 19 && DateTime.TryParseExact(text.Substring(0, 19), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) return dt;
            return null;
        }

        // ------------------------------------------------------------------ extraction

        public async Task ExtractAsync(ExtractOptions options, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        {
            if (!File.Exists(options.ArchivePath)) throw new ArchiveOperationException("找不到压缩包文件：" + options.ArchivePath);
            if (string.IsNullOrWhiteSpace(options.DestinationDirectory)) throw new ArchiveOperationException("请选择解压目标文件夹。");
            Directory.CreateDirectory(options.DestinationDirectory);

            if (IsTarGzName(options.ArchivePath))
            {
                var tempDir = CreateTempDirectory();
                try
                {
                    progress?.Report(new OperationProgress(2, "正在解压 GZIP 数据..."));
                    var innerTar = await ExtractGzipToTarAsync(options.ArchivePath, tempDir, progress, ct, 2, 35).ConfigureAwait(false);
                    string? innerListFile = null;
                    try
                    {
                        var args = BuildExtractArgs(innerTar, options, null, out innerListFile);
                        var result = await RunAsync(args, null, WrapProgress(progress, 35, 100, "正在解压文件..."), "正在解压文件...", ct).ConfigureAwait(false);
                        if (result.ExitCode != 0) throw CreateException(result);
                    }
                    finally
                    {
                        TryDeleteFile(innerListFile);
                    }
                    progress?.Report(new OperationProgress(100, "解压完成"));
                    return;
                }
                finally
                {
                    TryDeleteDirectory(tempDir);
                }
            }

            string? listFile = null;
            try
            {
                var normalArgs = BuildExtractArgs(options.ArchivePath, options, options.Password, out listFile);
                var normalResult = await RunAsync(normalArgs, null, progress, "正在解压文件...", ct).ConfigureAwait(false);
                if (normalResult.ExitCode != 0) throw CreateException(normalResult);
                progress?.Report(new OperationProgress(100, "解压完成"));
            }
            finally
            {
                TryDeleteFile(listFile);
            }
        }

        private static List<string> BuildExtractArgs(string archivePath, ExtractOptions options, string? password, out string? listFile)
        {
            listFile = null;
            var args = new List<string> { "x", "-y", "-bb0", "-bsp1", "-sccUTF-8" };
            if (!string.IsNullOrEmpty(password)) args.Add("-p" + password);
            args.Add(options.OverwriteExisting ? "-aoa" : "-aos");
            args.Add("-o" + options.DestinationDirectory);
            args.Add("--");
            args.Add(archivePath);
            var names = options.EntryPaths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Replace('/', '\\')).Distinct(StringComparer.Ordinal).ToList();
            if (names.Count > 0)
            {
                if (names.Count > 60 || names.Sum(n => n.Length + 1) > 6000)
                {
                    listFile = Path.Combine(Path.GetTempPath(), "ZipKeeper", "list_" + Guid.NewGuid().ToString("N") + ".txt");
                    Directory.CreateDirectory(Path.GetDirectoryName(listFile)!);
                    File.WriteAllLines(listFile, names, Utf8NoBom);
                    args.Add("-scsUTF-8");
                    args.Add("@" + listFile);
                }
                else
                {
                    args.AddRange(names);
                }
            }
            return args;
        }

        // ------------------------------------------------------------------ add / create / delete / rename

        public async Task CreateAsync(CreateArchiveOptions options, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        {
            if (options.Sources == null || options.Sources.Count == 0) throw new ArchiveOperationException("请至少添加一个文件或文件夹。");
            var sources = options.Sources.Select(s => Path.GetFullPath(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var source in sources)
            {
                if (!File.Exists(source) && !Directory.Exists(source))
                    throw new ArchiveOperationException("找不到要压缩的文件或文件夹：" + source);
            }
            if (string.IsNullOrWhiteSpace(options.ArchivePath)) throw new ArchiveOperationException("请指定压缩包保存路径。");

            var targetPath = Path.GetFullPath(options.ArchivePath);
            var targetDir = Path.GetDirectoryName(targetPath) ?? Environment.CurrentDirectory;
            Directory.CreateDirectory(targetDir);
            var format = (options.Format ?? "zip").ToLowerInvariant();
            var isTarGz = format == "tar.gz" || format == "tgz";
            var coreFormat = isTarGz ? "tar" : format;
            if (!string.IsNullOrEmpty(options.Password) && coreFormat == "zip" && options.Password.Any(c => c > 127))
                throw new ArchiveOperationException("ZIP AES 加密仅支持 ASCII 密码（英文、数字和常见符号）。请改用 7Z 格式，或修改密码。");
            var token = Guid.NewGuid().ToString("N").Substring(0, 10);
            var baseName = Path.GetFileNameWithoutExtension(targetPath);

            string workingArchive;
            string? tempTar = null;
            if (isTarGz)
            {
                tempTar = Path.Combine(targetDir, $".{baseName}.{token}.tar");
                workingArchive = Path.Combine(targetDir, $".{baseName}.{token}.tar.gz");
            }
            else
            {
                workingArchive = Path.Combine(targetDir, $".{baseName}.{token}.tmp.{format}");
            }

            try
            {
                var groups = sources.GroupBy(s => Path.GetDirectoryName(s) ?? "", StringComparer.OrdinalIgnoreCase).ToList();
                for (int gi = 0; gi < groups.Count; gi++)
                {
                    var group = groups[gi];
                    var cwd = group.Key;
                    var names = group.Select(s => Path.GetFileName(s.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))).ToList();
                    var args = new List<string>
                    {
                        "a", "-y", "-bb0", "-bsp1", "-sccUTF-8", $"-mx{Math.Max(0, Math.Min(9, options.Level))}", "-t" + coreFormat
                    };
                    if (!string.IsNullOrEmpty(options.Password) && coreFormat != "tar")
                    {
                        args.Add("-p" + options.Password);
                        if (coreFormat == "zip") args.Add("-mem=AES256");
                        if (coreFormat == "7z" && options.EncryptNames) args.Add("-mhe=on");
                    }
                    args.Add("--");
                    args.Add(isTarGz ? tempTar! : workingArchive);
                    args.AddRange(names);

                    var totalGroups = groups.Count;
                    var currentGroup = gi;
                    var mappedProgress = progress == null ? null : new Progress<OperationProgress>(p =>
                    {
                        var raw = p.Percent < 0 ? 0 : p.Percent;
                        var mapped = (int)((currentGroup * 100.0 + raw) / Math.Max(1, totalGroups));
                        progress.Report(new OperationProgress(Math.Min(100, mapped), p.Message));
                    });
                    var message = groups.Count > 1 ? $"正在压缩 ({gi + 1}/{groups.Count})..." : "正在压缩文件...";
                    var result = await RunAsync(args, cwd, mappedProgress, message, ct).ConfigureAwait(false);
                    if (result.ExitCode != 0) throw CreateException(result);
                }

                if (isTarGz)
                {
                    var gzName = Path.GetFileName(workingArchive);
                    var tarName = Path.GetFileName(tempTar!);
                    var gzArgs = new List<string> { "a", "-tgzip", "-y", "-bb0", "-sccUTF-8", "-mx" + options.Level, "--", gzName, tarName };
                    var gzResult = await RunAsync(gzArgs, targetDir, progress, "正在生成 GZIP 压缩包...", ct).ConfigureAwait(false);
                    if (gzResult.ExitCode != 0) throw CreateException(gzResult);
                }

                if (File.Exists(targetPath)) File.Delete(targetPath);
                File.Move(workingArchive, targetPath);
                progress?.Report(new OperationProgress(100, "压缩完成"));
            }
            catch
            {
                TryDeleteFile(workingArchive);
                throw;
            }
            finally
            {
                TryDeleteFile(tempTar);
            }
        }

        public async Task AddAsync(string archivePath, IReadOnlyList<string> sourcePaths, string archivePrefix = "",
            string? password = null, int level = 5, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        {
            if (!File.Exists(archivePath)) throw new ArchiveOperationException("找不到压缩包文件：" + archivePath);
            if (IsTarGzName(archivePath)) throw new ArchiveOperationException("TAR.GZ 压缩包暂不支持直接添加，请解压后重新创建压缩包。");
            if (sourcePaths.Count == 0) throw new ArchiveOperationException("请选择要添加的文件或文件夹。");

            var sources = sourcePaths.Select(s => Path.GetFullPath(s).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                .Where(s => File.Exists(s) || Directory.Exists(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (sources.Count == 0) throw new ArchiveOperationException("找不到要添加的文件或文件夹。");

            var prefix = FormatUtils.NormalizeArchivePath(archivePrefix);
            var groups = sources.GroupBy(s => Path.GetDirectoryName(s) ?? "", StringComparer.OrdinalIgnoreCase).ToList();
            for (int gi = 0; gi < groups.Count; gi++)
            {
                var group = groups[gi];
                var cwd = group.Key;
                var names = group.Select(s => Path.GetFileName(s)).Where(n => !string.IsNullOrEmpty(n)).ToList();
                var args = new List<string> { "a", "-y", "-bb0", "-bsp1", "-sccUTF-8", "-mx" + Math.Max(0, Math.Min(9, level)) };
                if (!string.IsNullOrEmpty(password)) args.Add("-p" + password);
                args.Add("--");
                args.Add(archivePath);
                args.AddRange(names);
                var mapped = progress == null ? null : WrapProgress(progress, (int)(gi * 100.0 / groups.Count), (int)((gi + 1) * 100.0 / groups.Count), "正在添加到压缩包...");
                var result = await RunAsync(args, cwd, mapped, "正在添加到压缩包...", ct).ConfigureAwait(false);
                if (result.ExitCode != 0) throw CreateException(result);

                if (!string.IsNullOrEmpty(prefix))
                {
                    foreach (var name in names)
                    {
                        await RenameEntryInternalAsync(archivePath, name, prefix + "/" + name, password, ct).ConfigureAwait(false);
                    }
                }
            }
            progress?.Report(new OperationProgress(100, "添加完成"));
        }

        public async Task DeleteEntriesAsync(string archivePath, IReadOnlyList<string> entryPaths, string? password = null,
            IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        {
            if (!File.Exists(archivePath)) throw new ArchiveOperationException("找不到压缩包文件：" + archivePath);
            if (IsTarGzName(archivePath)) throw new ArchiveOperationException("TAR.GZ 压缩包暂不支持直接删除，请解压后重新创建压缩包。");
            var names = entryPaths.Select(p => p.Replace('/', '\\')).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.Ordinal).ToList();
            if (names.Count == 0) throw new ArchiveOperationException("请选择要删除的项目。");

            var args = new List<string> { "d", "-y", "-bb0", "-bsp1", "-sccUTF-8" };
            if (!string.IsNullOrEmpty(password)) args.Add("-p" + password);
            args.Add("--");
            args.Add(archivePath);
            string? listFile = null;
            if (names.Count > 60 || names.Sum(n => n.Length + 1) > 6000)
            {
                listFile = Path.Combine(Path.GetTempPath(), "ZipKeeper", "list_" + Guid.NewGuid().ToString("N") + ".txt");
                Directory.CreateDirectory(Path.GetDirectoryName(listFile)!);
                File.WriteAllLines(listFile, names, Utf8NoBom);
                args.Add("-scsUTF-8");
                args.Add("@" + listFile);
            }
            else
            {
                args.AddRange(names);
            }
            try
            {
                var result = await RunAsync(args, null, progress, "正在删除...", ct).ConfigureAwait(false);
                if (result.ExitCode != 0) throw CreateException(result);
                progress?.Report(new OperationProgress(100, "删除完成"));
            }
            finally
            {
                TryDeleteFile(listFile);
            }
        }

        public async Task RenameEntryAsync(string archivePath, string oldPath, string newPath, string? password = null, CancellationToken ct = default)
        {
            if (IsTarGzName(archivePath)) throw new ArchiveOperationException("TAR.GZ 压缩包暂不支持直接重命名。");
            oldPath = oldPath.Replace('/', '\\');
            newPath = FormatUtils.NormalizeArchivePath(newPath).Replace('/', '\\');
            await RenameEntryInternalAsync(archivePath, oldPath, newPath, password, ct).ConfigureAwait(false);
        }

        private async Task RenameEntryInternalAsync(string archivePath, string oldPath, string newPath, string? password, CancellationToken ct)
        {
            var args = new List<string> { "rn", "-y", "-bb0", "-sccUTF-8" };
            if (!string.IsNullOrEmpty(password)) args.Add("-p" + password);
            args.Add("--");
            args.Add(archivePath);
            args.Add(oldPath.Replace('/', '\\'));
            args.Add(newPath.Replace('/', '\\'));
            var result = await RunAsync(args, null, null, "", ct).ConfigureAwait(false);
            if (result.ExitCode != 0) throw CreateException(result);
        }

        public async Task<SevenZipResult> TestAsync(string archivePath, string? password = null, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        {
            if (!File.Exists(archivePath)) throw new ArchiveOperationException("找不到压缩包文件：" + archivePath);
            if (IsTarGzName(archivePath))
            {
                var tempDir = CreateTempDirectory();
                try
                {
                    var innerTar = await ExtractGzipToTarAsync(archivePath, tempDir, progress, ct, 2, 35).ConfigureAwait(false);
                    var tarResult = await RunAsync(new List<string> { "t", "-y", "-bb0", "-bsp1", "-sccUTF-8", "--", innerTar }, null,
                        WrapProgress(progress, 35, 100, "正在测试压缩包..."), "正在测试压缩包...", ct).ConfigureAwait(false);
                    if (tarResult.ExitCode != 0) throw CreateException(tarResult);
                    progress?.Report(new OperationProgress(100, "测试完成"));
                    return tarResult;
                }
                finally
                {
                    TryDeleteDirectory(tempDir);
                }
            }

            var args = new List<string> { "t", "-y", "-bb0", "-bsp1", "-sccUTF-8" };
            if (!string.IsNullOrEmpty(password)) args.Add("-p" + password);
            args.Add("--");
            args.Add(archivePath);
            var result = await RunAsync(args, null, progress, "正在测试压缩包...", ct).ConfigureAwait(false);
            if (result.ExitCode != 0) throw CreateException(result);
            progress?.Report(new OperationProgress(100, "测试完成"));
            return result;
        }

        // ------------------------------------------------------------------ helpers

        private async Task<string> ExtractGzipToTarAsync(string archivePath, string tempDir, IProgress<OperationProgress>? progress,
            CancellationToken ct, int progressFrom = 0, int progressTo = 100)
        {
            var args = new List<string> { "x", "-y", "-bb0", "-bsp1", "-sccUTF-8", "-o" + tempDir, "--", archivePath };
            var result = await RunAsync(args, null, WrapProgress(progress, progressFrom, progressTo, "正在解压 GZIP 数据..."), "正在解压 GZIP 数据...", ct).ConfigureAwait(false);
            if (result.ExitCode != 0) throw CreateException(result);
            Directory.CreateDirectory(tempDir);
            var files = Directory.GetFiles(tempDir);
            if (files.Length == 0) throw new ArchiveOperationException("GZIP 压缩包中没有可读取的文件。");
            var tar = files.OrderByDescending(f => new FileInfo(f).Length).First();
            if (!tar.EndsWith(".tar", StringComparison.OrdinalIgnoreCase))
            {
                var renamed = Path.Combine(tempDir, "inner.tar");
                if (File.Exists(renamed)) File.Delete(renamed);
                File.Move(tar, renamed);
                tar = renamed;
            }
            return tar;
        }

        private static IProgress<OperationProgress>? WrapProgress(IProgress<OperationProgress>? target, int from, int to, string message)
        {
            if (target == null) return null;
            return new Progress<OperationProgress>(p =>
            {
                var raw = p.Percent < 0 ? 0 : Math.Min(100, p.Percent);
                var mapped = from + (int)Math.Round((to - from) * raw / 100.0);
                target.Report(new OperationProgress(Math.Min(to, mapped), string.IsNullOrEmpty(message) ? p.Message : message));
            });
        }

        private static string CreateTempDirectory()
        {
            var dir = Path.Combine(Path.GetTempPath(), "ZipKeeper", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void TryDeleteDirectory(string? dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* best-effort temp cleanup */ }
        }

        private static void TryDeleteFile(string? path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { if (File.Exists(path)) File.Delete(path); } catch { /* best-effort cleanup */ }
        }

        private static bool LooksLikePasswordError(string output)
        {
            var lower = (output ?? "").ToLowerInvariant();
            return lower.Contains("wrong password") || lower.Contains("cannot open encrypted archive") ||
                   lower.Contains("enter password") || output!.Contains("密码错误") || output.Contains("输入密码");
        }

        private static string ExtractErrorMessage(SevenZipResult result)
        {
            var lines = (result.Combined ?? "").Replace("\r", "").Split('\n')
                .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var errorLine = lines.LastOrDefault(l => l.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
                            ?? lines.LastOrDefault(l => l.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
                            ?? lines.LastOrDefault(l => l.IndexOf("Can't open", StringComparison.OrdinalIgnoreCase) >= 0)
                            ?? lines.LastOrDefault(l => l.IndexOf("Cannot open", StringComparison.OrdinalIgnoreCase) >= 0);
            if (!string.IsNullOrWhiteSpace(errorLine)) return errorLine;
            var last = lines.LastOrDefault();
            if (!string.IsNullOrWhiteSpace(last) && last.Length < 300) return last;
            return $"7-Zip 操作失败（错误代码 {result.ExitCode}）";
        }

        private static ArchiveOperationException CreateException(SevenZipResult result)
        {
            if (LooksLikePasswordError(result.Combined))
                return new ArchiveOperationException("密码错误或压缩包已加密，请输入正确密码。", true, result.ExitCode);
            return new ArchiveOperationException(ExtractErrorMessage(result), false, result.ExitCode);
        }

        private async Task<SevenZipResult> RunAsync(IReadOnlyList<string> args, string? workingDirectory,
            IProgress<OperationProgress>? progress, string progressMessage, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var psi = new ProcessStartInfo
            {
                FileName = SevenZipPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                StandardOutputEncoding = Utf8NoBom,
                StandardErrorEncoding = Utf8NoBom,
            };
            if (!string.IsNullOrEmpty(workingDirectory)) psi.WorkingDirectory = workingDirectory;
            foreach (var arg in args) psi.ArgumentList.Add(arg);

            using var process = new Process { StartInfo = psi };
            if (!process.Start()) throw new ArchiveOperationException("无法启动 7-Zip 引擎。");
            try { process.StandardInput.Close(); } catch { /* ignore */ }

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();
            var gate = new object();
            var tail = new StringBuilder();
            var lastPercent = -2;

            void HandleChunk(string chunk, bool isError)
            {
                if (string.IsNullOrEmpty(chunk)) return;
                lock (gate)
                {
                    if (isError) stderr.Append(chunk); else stdout.Append(chunk);
                    if (progress != null)
                    {
                        tail.Append(chunk);
                        if (tail.Length > 96) tail.Remove(0, tail.Length - 96);
                        var matches = PercentRegex.Matches(tail.ToString());
                        if (matches.Count > 0)
                        {
                            var last = matches[matches.Count - 1];
                            if (int.TryParse(last.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var percent))
                            {
                                percent = Math.Max(0, Math.Min(100, percent));
                                if (percent != lastPercent)
                                {
                                    lastPercent = percent;
                                    progress.Report(new OperationProgress(percent, progressMessage));
                                }
                            }
                        }
                    }
                }
            }

            async Task PumpAsync(StreamReader reader, bool isError)
            {
                var buffer = new char[2048];
                try
                {
                    while (true)
                    {
                        var count = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                        if (count <= 0) break;
                        HandleChunk(new string(buffer, 0, count), isError);
                    }
                }
                catch { /* process ended or stream closed */ }
            }

            var stdoutTask = Task.Run(() => PumpAsync(process.StandardOutput, false));
            var stderrTask = Task.Run(() => PumpAsync(process.StandardError, true));

            using var registration = ct.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(true); } catch { /* ignore */ }
            });

            try
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
                await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(true); } catch { /* ignore */ }
                try { await process.WaitForExitAsync().ConfigureAwait(false); } catch { /* ignore */ }
                throw;
            }

            string outText, errText;
            lock (gate)
            {
                outText = stdout.ToString();
                errText = stderr.ToString();
            }
            return new SevenZipResult { ExitCode = process.ExitCode, StdOut = outText, StdErr = errText };
        }
    }
}
