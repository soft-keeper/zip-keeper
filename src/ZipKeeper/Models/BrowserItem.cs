using System;
using ZipKeeper.Helpers;

namespace ZipKeeper.Models
{
    public sealed class BrowserItem
    {
        public string Name { get; set; } = "";
        /// <summary>Normalized archive path (forward slashes) or absolute filesystem path.</summary>
        public string FullPath { get; set; } = "";
        public string? RawArchivePath { get; set; }
        public string? FileSystemPath { get; set; }
        public bool IsDirectory { get; set; }
        public bool IsParentRow { get; set; }
        public bool IsSearchResult { get; set; }
        public long Size { get; set; }
        public long PackedSize { get; set; }
        public bool ShowSize { get; set; } = true;
        public bool ShowPackedSize { get; set; } = true;
        public DateTime? Modified { get; set; }
        public bool Encrypted { get; set; }
        public string TypeLabel { get; set; } = "";
        public string IconKey { get; set; } = "file_generic";
        public int SubFileCount { get; set; }
        public int SubFolderCount { get; set; }

        public string SizeText => !ShowSize || IsParentRow ? "" : FormatUtils.FormatSize(Size);
        public string PackedSizeText => !ShowPackedSize || IsParentRow ? "" : FormatUtils.FormatSize(PackedSize);
        public string TypeText => IsParentRow ? "" : TypeLabel;
        public string ModifiedText => IsParentRow || !Modified.HasValue ? "" : FormatUtils.FormatDateTime(Modified);
        public string RatioText => Size > 0 ? FormatUtils.FormatRatio(Size, PackedSize) : "";
    }
}
