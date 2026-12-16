using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ZipKeeper.Helpers
{
    public static class FormatUtils
    {
        private static readonly HashSet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".ico", ".tif", ".tiff", ".svg", ".psd", ".raw", ".heic"
        };

        private static readonly HashSet<string> VideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v", ".mpg", ".mpeg", ".ts", ".3gp", ".rmvb"
        };

        private static readonly HashSet<string> AudioExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".wav", ".flac", ".aac", ".ogg", ".wma", ".m4a", ".ape", ".mid", ".midi"
        };

        private static readonly HashSet<string> CodeExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cs", ".js", ".ts", ".jsx", ".tsx", ".py", ".json", ".xml", ".html", ".htm", ".css", ".scss", ".shader", ".hlsl",
            ".cginc", ".c", ".cpp", ".h", ".hpp", ".java", ".kt", ".go", ".rs", ".rb", ".php", ".vb", ".ps1", ".bat", ".cmd",
            ".yaml", ".yml", ".toml", ".ini", ".cfg", ".sql", ".vue", ".sln", ".csproj", ".lua", ".r"
        };

        private static readonly HashSet<string> ArchiveExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".iso", ".cab", ".wim", ".arj", ".lzh", ".z", ".lzma", ".zst"
        };

        public static string FormatSize(long bytes)
        {
            if (bytes < 0) return "";
            if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            double value = bytes;
            string[] units = { "KB", "MB", "GB", "TB", "PB" };
            int index = -1;
            do
            {
                value /= 1024.0;
                index++;
            } while (value >= 1024.0 && index < units.Length - 1);
            return value.ToString("0.00", CultureInfo.InvariantCulture) + " " + units[index];
        }

        public static string FormatDateTime(DateTime? value)
            => value.HasValue ? value.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "";

        public static string FormatRatio(long uncompressed, long packed)
        {
            if (uncompressed <= 0) return "0.00%";
            if (packed <= 0) return "0.00%";
            var ratio = (double)packed / uncompressed * 100.0;
            return ratio.ToString("0.00", CultureInfo.InvariantCulture) + "%";
        }

        public static string NormalizeArchivePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            var normalized = path.Replace('\\', '/');
            while (normalized.StartsWith("./", StringComparison.Ordinal)) normalized = normalized.Substring(2);
            normalized = normalized.TrimStart('/');
            while (normalized.Contains("//")) normalized = normalized.Replace("//", "/");
            return normalized.TrimEnd('/');
        }

        public static string CombineArchivePath(string folder, string name)
        {
            folder = NormalizeArchivePath(folder);
            name = NormalizeArchivePath(name);
            if (string.IsNullOrEmpty(folder)) return name;
            if (string.IsNullOrEmpty(name)) return folder;
            return folder + "/" + name;
        }

        public static string GetParentArchiveFolder(string folder)
        {
            folder = NormalizeArchivePath(folder);
            var idx = folder.LastIndexOf('/');
            return idx < 0 ? "" : folder.Substring(0, idx);
        }

        public static string GetArchiveFolderOfFile(string path)
        {
            path = NormalizeArchivePath(path);
            var idx = path.LastIndexOf('/');
            return idx < 0 ? "" : path.Substring(0, idx);
        }

        public static string GetTypeLabel(string name, bool isDirectory, bool isDrive = false)
        {
            if (isDrive) return "本地磁盘";
            if (isDirectory) return "文件夹";
            var ext = Path.GetExtension(name).ToLowerInvariant();
            switch (ext)
            {
                case ".jpg":
                case ".jpeg": return "JPG 图片";
                case ".png": return "PNG 图片";
                case ".gif": return "GIF 图片";
                case ".bmp": return "BMP 图片";
                case ".webp": return "WEBP 图片";
                case ".ico": return "ICO 图标";
                case ".svg": return "SVG 图片";
                case ".tif":
                case ".tiff": return "TIFF 图片";
                case ".psd": return "PSD 文件";
                case ".mp4": return "MP4 视频";
                case ".mkv": return "MKV 视频";
                case ".avi": return "AVI 视频";
                case ".mov": return "MOV 视频";
                case ".wmv": return "WMV 视频";
                case ".flv": return "FLV 视频";
                case ".webm": return "WEBM 视频";
                case ".m4v": return "M4V 视频";
                case ".mp3": return "MP3 音频";
                case ".wav": return "WAV 音频";
                case ".flac": return "FLAC 音频";
                case ".aac": return "AAC 音频";
                case ".ogg": return "OGG 音频";
                case ".wma": return "WMA 音频";
                case ".m4a": return "M4A 音频";
                case ".zip": return "ZIP 压缩文件";
                case ".7z": return "7Z 压缩文件";
                case ".rar": return "RAR 压缩文件";
                case ".tar": return "TAR 压缩文件";
                case ".gz": return "GZ 压缩文件";
                case ".tgz": return "TGZ 压缩文件";
                case ".bz2": return "BZ2 压缩文件";
                case ".xz": return "XZ 压缩文件";
                case ".iso": return "光盘映像文件";
                case ".cab": return "CAB 压缩文件";
                case ".wim": return "WIM 映像文件";
                case ".pdf": return "PDF 文档";
                case ".doc": return "DOC 文档";
                case ".docx": return "WORD 文档";
                case ".xls": return "XLS 表格";
                case ".xlsx": return "EXCEL 表格";
                case ".csv": return "CSV 文件";
                case ".ppt": return "PPT 演示文稿";
                case ".pptx": return "PPTX 演示文稿";
                case ".txt": return "文本文档";
                case ".md": return "Markdown 文档";
                case ".log": return "日志文件";
                case ".exe": return "应用程序";
                case ".msi": return "安装包";
                case ".dll": return "应用程序扩展";
                case ".sys": return "系统文件";
                case ".lnk": return "快捷方式";
                case ".url": return "Internet 快捷方式";
                case ".ttf":
                case ".otf": return "字体文件";
                case ".unity": return "Unity 场景";
                case ".prefab": return "Unity 预制体";
                case ".asset": return "Unity 资源";
                case ".mat": return "Unity 材质";
                case ".fbx": return "FBX 模型";
                case ".blend": return "Blender 工程";
                default:
                    if (CodeExtensions.Contains(ext)) return (string.IsNullOrEmpty(ext) ? "代码" : ext.TrimStart('.').ToUpperInvariant() + " 文件");
                    if (string.IsNullOrEmpty(ext)) return "文件";
                    return ext.TrimStart('.').ToUpperInvariant() + " 文件";
            }
        }

        public static string GetFileIconKey(string name, bool isDirectory, bool isDrive = false)
        {
            if (isDrive) return "tree_drive";
            if (isDirectory) return "file_folder";
            var ext = Path.GetExtension(name).ToLowerInvariant();
            if (ImageExtensions.Contains(ext)) return "file_image";
            if (VideoExtensions.Contains(ext)) return "file_video";
            if (AudioExtensions.Contains(ext)) return "file_audio";
            if (ArchiveExtensions.Contains(ext)) return ext == ".iso" ? "file_iso" : "file_archive";
            switch (ext)
            {
                case ".pdf": return "file_pdf";
                case ".doc":
                case ".docx":
                case ".rtf":
                case ".odt": return "file_doc";
                case ".xls":
                case ".xlsx":
                case ".csv":
                case ".ods": return "file_xls";
                case ".ppt":
                case ".pptx":
                case ".odp": return "file_ppt";
                case ".txt":
                case ".md":
                case ".log": return "file_txt";
                case ".exe":
                case ".msi":
                case ".bat":
                case ".cmd":
                case ".com":
                case ".dll":
                case ".sys": return "file_exe";
                case ".ttf":
                case ".otf": return "file_generic";
                default:
                    if (CodeExtensions.Contains(ext)) return "file_code";
                    return "file_generic";
            }
        }

        public static string GetArchiveFormatFromPath(string path)
        {
            var lower = path.ToLowerInvariant();
            if (lower.EndsWith(".tar.gz", StringComparison.Ordinal)) return "tar.gz";
            if (lower.EndsWith(".tar.bz2", StringComparison.Ordinal)) return "tar.bz2";
            if (lower.EndsWith(".tar.xz", StringComparison.Ordinal)) return "tar.xz";
            var ext = Path.GetExtension(lower);
            switch (ext)
            {
                case ".zip": return "zip";
                case ".7z": return "7z";
                case ".rar": return "rar";
                case ".tar": return "tar";
                case ".tgz": return "tar.gz";
                case ".gz": return "gzip";
                case ".bz2": return "bzip2";
                case ".xz": return "xz";
                case ".iso": return "iso";
                case ".cab": return "cab";
                case ".wim": return "wim";
                case ".arj": return "arj";
                case ".lzh": return "lzh";
                case ".001": return "split";
                default: return ext.TrimStart('.');
            }
        }

        public static string GetFormatDisplayName(string? rawFormat, string? archivePath = null)
        {
            var fmt = (rawFormat ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(fmt) && !string.IsNullOrEmpty(archivePath)) fmt = GetArchiveFormatFromPath(archivePath);
            switch (fmt)
            {
                case "7z": return "7Z";
                case "zip": return "ZIP";
                case "rar": return "RAR";
                case "tar": return "TAR";
                case "gzip":
                case "gz": return "GZ";
                case "bzip2":
                case "bz2": return "BZ2";
                case "xz": return "XZ";
                case "tar.gz":
                case "tgz": return "TAR.GZ";
                case "iso": return "ISO";
                case "cab": return "CAB";
                case "wim": return "WIM";
                case "split": return "分卷压缩包";
                default: return fmt.ToUpperInvariant();
            }
        }

        public static string FormatBytes(uint bytes) => FormatSize(bytes);

        public static bool IsOpenableArchive(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".tar" || ext == ".zip" || ext == ".7z" || ext == ".rar" || ext == ".tgz" || ext == ".gz" ||
                ext == ".bz2" || ext == ".xz" || ext == ".iso" || ext == ".cab" || ext == ".wim" || ext == ".arj" || ext == ".lzh")
                return true;
            var lower = path.ToLowerInvariant();
            return lower.EndsWith(".tar.gz", StringComparison.Ordinal) || lower.EndsWith(".tar.bz2", StringComparison.Ordinal) ||
                   lower.EndsWith(".tar.xz", StringComparison.Ordinal);
        }
    }
}
