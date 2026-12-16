using System;
using System.Collections.Generic;
using System.Linq;

namespace ZipKeeper.Models
{
    public sealed class ArchiveEntry
    {
        public string Path { get; set; } = "";
        public bool IsDirectory { get; set; }
        public long Size { get; set; }
        public long PackedSize { get; set; }
        public DateTime? Modified { get; set; }
        public bool Encrypted { get; set; }
        public string Method { get; set; } = "";
        public string Attributes { get; set; } = "";
        public string Crc { get; set; } = "";

        public string Name
        {
            get
            {
                var idx = Path.LastIndexOf('/');
                return idx >= 0 ? Path.Substring(idx + 1) : Path;
            }
        }
    }

    public sealed class ArchiveListing
    {
        public string ArchivePath { get; set; } = "";
        public string Format { get; set; } = "";
        public string Method { get; set; } = "";
        public bool Solid { get; set; }
        public long PhysicalSize { get; set; }
        public List<ArchiveEntry> Entries { get; set; } = new List<ArchiveEntry>();

        public bool HasEncryptedEntries => Entries.Any(e => e.Encrypted);

        public long TotalUncompressedSize => Entries.Where(e => !e.IsDirectory).Sum(e => e.Size);
        public long TotalPackedSize => Entries.Where(e => !e.IsDirectory).Sum(e => e.PackedSize);
        public int FileCount => Entries.Count(e => !e.IsDirectory);

        public int FolderCount
        {
            get
            {
                var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in Entries)
                {
                    if (entry.IsDirectory && !string.IsNullOrEmpty(entry.Path)) dirs.Add(entry.Path);
                    var idx = entry.Path.LastIndexOf('/');
                    while (idx > 0)
                    {
                        var parent = entry.Path.Substring(0, idx);
                        if (dirs.Add(parent)) idx = parent.LastIndexOf('/');
                        else break;
                    }
                }
                return dirs.Count;
            }
        }
    }

    public sealed class CreateArchiveOptions
    {
        public string ArchivePath { get; set; } = "";
        public string Format { get; set; } = "zip";
        public int Level { get; set; } = 5;
        public string? Password { get; set; }
        public bool EncryptNames { get; set; }
        public List<string> Sources { get; set; } = new List<string>();
    }

    public sealed class ExtractOptions
    {
        public string ArchivePath { get; set; } = "";
        public string DestinationDirectory { get; set; } = "";
        public List<string> EntryPaths { get; set; } = new List<string>();
        public string? Password { get; set; }
        public bool OverwriteExisting { get; set; } = true;
    }

    public sealed class OperationProgress
    {
        public int Percent { get; set; } = -1;
        public string Message { get; set; } = "";

        public OperationProgress() { }

        public OperationProgress(int percent, string message)
        {
            Percent = percent;
            Message = message;
        }
    }

    public sealed class SevenZipResult
    {
        public int ExitCode { get; set; }
        public string StdOut { get; set; } = "";
        public string StdErr { get; set; } = "";
        public string Combined => string.IsNullOrEmpty(StdErr) ? StdOut : StdOut + "\n" + StdErr;
        public bool Success => ExitCode == 0;
    }

    public sealed class ArchiveOperationException : Exception
    {
        public bool IsPasswordError { get; }
        public int ExitCode { get; }

        public ArchiveOperationException(string message, bool isPasswordError = false, int exitCode = -1, Exception? inner = null)
            : base(message, inner)
        {
            IsPasswordError = isPasswordError;
            ExitCode = exitCode;
        }
    }
}
