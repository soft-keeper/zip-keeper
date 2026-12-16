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
using ZipKeeper.Models;

namespace ZipKeeper.Services
{
    public sealed class VideoPreset
    {
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public int Crf { get; set; } = 28;
        public int MaxHeight { get; set; }
        public string EncoderPreset { get; set; } = "medium";
        public string AudioBitrate { get; set; } = "128k";

        public override string ToString() => Name;
    }

    public sealed class PdfPreset
    {
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public bool OptimizeImages { get; set; }
        public int JpegQuality { get; set; } = 78;
        public int MinImageSize { get; set; }
        public int CompressionLevel { get; set; } = 9;

        public override string ToString() => Name;
    }

    public sealed class MediaCompressionResult
    {
        public string OutputPath { get; set; } = "";
        public long InputBytes { get; set; }
        public long OutputBytes { get; set; }
    }

    public sealed class PdfPasswordException : Exception
    {
        public PdfPasswordException(string message) : base(message) { }
    }

    /// <summary>
    /// Local media compression powered exclusively by engines bundled with the application
    /// (Tools\ffmpeg for video, Tools\qpdf for PDF). Nothing is downloaded or installed at runtime.
    /// </summary>
    public static class MediaToolsService
    {
        private static readonly Regex DurationRegex = new Regex(@"Duration:\s*(\d+):(\d+):([\d.]+)", RegexOptions.Compiled);
        private static readonly Regex OutTimeRegex = new Regex(@"out_time=(\d+):(\d+):([\d.]+)", RegexOptions.Compiled);

        public static IReadOnlyList<VideoPreset> VideoPresets { get; } = new List<VideoPreset>
        {
            new VideoPreset { Name = "高画质", Description = "H.264 CRF 23 · 保留原始分辨率", Crf = 23, MaxHeight = 0, EncoderPreset = "medium", AudioBitrate = "160k" },
            new VideoPreset { Name = "标准（推荐）", Description = "H.264 CRF 28 · 最大 1080p", Crf = 28, MaxHeight = 1080, EncoderPreset = "medium", AudioBitrate = "128k" },
            new VideoPreset { Name = "高压缩", Description = "H.264 CRF 32 · 最大 720p", Crf = 32, MaxHeight = 720, EncoderPreset = "fast", AudioBitrate = "112k" },
            new VideoPreset { Name = "极限压缩", Description = "H.264 CRF 36 · 最大 720p", Crf = 36, MaxHeight = 720, EncoderPreset = "fast", AudioBitrate = "96k" },
        };

        public static IReadOnlyList<PdfPreset> PdfPresets { get; } = new List<PdfPreset>
        {
            new PdfPreset { Name = "无损压缩（推荐）", Description = "重压缩数据流并生成对象流，不改变图片内容，画质无损", OptimizeImages = false, CompressionLevel = 9 },
            new PdfPreset { Name = "平衡压缩", Description = "在无损压缩基础上将符合条件的图片优化为 JPEG（质量 78）", OptimizeImages = true, JpegQuality = 78, MinImageSize = 0, CompressionLevel = 9 },
            new PdfPreset { Name = "强力压缩", Description = "较低的图片质量（55）并忽略微小图片，体积优先", OptimizeImages = true, JpegQuality = 55, MinImageSize = 32, CompressionLevel = 9 },
        };

        // ------------------------------------------------------------------ bundled engines

        /// <summary>Path of the bundled FFmpeg executable. Never searches the system PATH or installed software.</summary>
        public static string? FindFfmpeg()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Tools", "ffmpeg", "ffmpeg.exe");
            return File.Exists(path) ? path : null;
        }

        /// <summary>Path of the bundled qpdf executable used for PDF compression.</summary>
        public static string? FindQpdf()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Tools", "qpdf", "qpdf.exe");
            return File.Exists(path) ? path : null;
        }

        // ------------------------------------------------------------------ video (bundled FFmpeg)

        public static async Task<double> GetVideoDurationAsync(string inputPath, string ffmpegPath, CancellationToken ct = default)
        {
            var run = await RunSimpleAsync(ffmpegPath, new[] { "-nostdin", "-hide_banner", "-i", inputPath }, null, ct).ConfigureAwait(false);
            var match = DurationRegex.Match(run.StdErr + run.StdOut);
            if (match.Success)
            {
                var h = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                var m = double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                var s = double.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
                return h * 3600 + m * 60 + s;
            }
            return 0;
        }

        public static async Task<MediaCompressionResult> CompressVideoAsync(string inputPath, string outputPath, VideoPreset preset, string ffmpegPath,
            double durationSeconds, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        {
            if (!File.Exists(inputPath)) throw new FileNotFoundException("找不到视频文件。", inputPath);
            var outputDir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(outputDir)) Directory.CreateDirectory(outputDir);
            var tempOutput = Path.Combine(string.IsNullOrEmpty(outputDir) ? "." : outputDir, "." + Path.GetFileName(outputPath) + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".part.mp4");

            var args = new List<string>
            {
                "-y", "-nostdin", "-hide_banner", "-loglevel", "error", "-i", inputPath,
                "-c:v", "libx264", "-preset", preset.EncoderPreset, "-crf", preset.Crf.ToString(CultureInfo.InvariantCulture)
            };
            if (preset.MaxHeight > 0)
            {
                args.Add("-vf");
                args.Add($"scale=-2:'min({preset.MaxHeight},ih)',scale=trunc(iw/2)*2:trunc(ih/2)*2");
            }
            args.AddRange(new[]
            {
                "-c:a", "aac", "-b:a", preset.AudioBitrate, "-movflags", "+faststart",
                "-progress", "pipe:1", "-nostats", tempOutput
            });

            try
            {
                progress?.Report(new OperationProgress(0, "正在压缩视频..."));
                var result = await RunFfmpegAsync(ffmpegPath, args, durationSeconds, progress, ct).ConfigureAwait(false);
                if (result.ExitCode != 0)
                {
                    throw new InvalidOperationException("视频压缩失败：" + ExtractErrorTail(result.StdErr, result.StdOut));
                }
                if (!File.Exists(tempOutput)) throw new InvalidOperationException("视频压缩未生成输出文件。");
                if (File.Exists(outputPath)) File.Delete(outputPath);
                File.Move(tempOutput, outputPath);
                progress?.Report(new OperationProgress(100, "视频压缩完成"));
                return new MediaCompressionResult
                {
                    OutputPath = outputPath,
                    InputBytes = new FileInfo(inputPath).Length,
                    OutputBytes = new FileInfo(outputPath).Length,
                };
            }
            catch
            {
                try { if (File.Exists(tempOutput)) File.Delete(tempOutput); } catch { /* ignore */ }
                throw;
            }
        }

        private static async Task<ProcessOutput> RunFfmpegAsync(string ffmpegPath, IReadOnlyList<string> args, double durationSeconds,
            IProgress<OperationProgress>? progress, CancellationToken ct)
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var process = new Process { StartInfo = psi };
            if (!process.Start()) throw new InvalidOperationException("无法启动内置视频压缩组件。");
            try { process.StandardInput.Close(); } catch { /* ignore */ }

            var outBuilder = new StringBuilder();
            var errBuilder = new StringBuilder();
            var gate = new object();
            var lastPercent = -1;

            async Task PumpOut()
            {
                string? line;
                try
                {
                    while ((line = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false)) != null)
                    {
                        lock (gate) outBuilder.AppendLine(line);
                        if (line.StartsWith("out_time=", StringComparison.Ordinal))
                        {
                            var m = OutTimeRegex.Match(line);
                            if (m.Success && durationSeconds > 0.2)
                            {
                                var sec = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 3600 +
                                          double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 60 +
                                          double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                                var pct = (int)Math.Max(0, Math.Min(99, sec / durationSeconds * 100.0));
                                if (pct != lastPercent)
                                {
                                    lastPercent = pct;
                                    progress?.Report(new OperationProgress(pct, $"正在压缩视频... {pct}%"));
                                }
                            }
                        }
                    }
                }
                catch { /* stream closed */ }
            }

            async Task PumpErr()
            {
                try
                {
                    var buffer = new char[2048];
                    while (true)
                    {
                        var n = await process.StandardError.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                        if (n <= 0) break;
                        lock (gate) errBuilder.Append(new string(buffer, 0, n));
                    }
                }
                catch { /* stream closed */ }
            }

            var outTask = Task.Run(PumpOut);
            var errTask = Task.Run(PumpErr);
            using var reg = ct.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { /* ignore */ } });
            try
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
                await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(true); } catch { /* ignore */ }
                throw;
            }
            string o, e;
            lock (gate) { o = outBuilder.ToString(); e = errBuilder.ToString(); }
            return new ProcessOutput { ExitCode = process.ExitCode, StdOut = o, StdErr = e };
        }

        // ------------------------------------------------------------------ PDF (bundled qpdf)

        /// <summary>
        /// Compresses a PDF with the bundled qpdf engine: recompresses Flate streams, generates
        /// compressed object streams and optionally optimizes embedded images to JPEG.
        /// </summary>
        public static async Task<MediaCompressionResult> CompressPdfAsync(string inputPath, string outputPath, PdfPreset preset, string qpdfPath,
            string? password = null, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        {
            if (!File.Exists(inputPath)) throw new FileNotFoundException("找不到 PDF 文件。", inputPath);
            var outputDir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(outputDir)) Directory.CreateDirectory(outputDir);
            var tempOutput = Path.Combine(string.IsNullOrEmpty(outputDir) ? "." : outputDir, "." + Path.GetFileName(outputPath) + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".part.pdf");

            var args = new List<string>
            {
                "--compress-streams=y",
                "--decode-level=generalized",
                "--recompress-flate",
                "--compression-level=" + Math.Max(1, Math.Min(9, preset.CompressionLevel)).ToString(CultureInfo.InvariantCulture),
                "--object-streams=generate",
            };
            if (preset.OptimizeImages)
            {
                args.Add("--optimize-images");
                args.Add("--jpeg-quality=" + Math.Max(1, Math.Min(100, preset.JpegQuality)).ToString(CultureInfo.InvariantCulture));
                if (preset.MinImageSize > 0)
                {
                    args.Add("--oi-min-width=" + preset.MinImageSize.ToString(CultureInfo.InvariantCulture));
                    args.Add("--oi-min-height=" + preset.MinImageSize.ToString(CultureInfo.InvariantCulture));
                }
            }
            if (!string.IsNullOrEmpty(password)) args.Add("--password=" + password);
            args.Add(inputPath);
            args.Add(tempOutput);

            try
            {
                progress?.Report(new OperationProgress(15, "正在压缩 PDF..."));
                var result = await RunSimpleAsync(qpdfPath, args, progress, ct, "正在优化 PDF 对象与数据流...").ConfigureAwait(false);
                if (result.ExitCode == 0)
                {
                    progress?.Report(new OperationProgress(90, "正在写入压缩后的 PDF..."));
                }
                var combined = result.StdErr + "\n" + result.StdOut;
                if (combined.IndexOf("invalid password", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (combined.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0 && result.ExitCode != 0))
                {
                    throw new PdfPasswordException("此 PDF 已加密，请输入正确的打开密码后重试。");
                }
                if (result.ExitCode != 0)
                {
                    throw new InvalidOperationException("PDF 压缩失败：" + ExtractErrorTail(result.StdErr, result.StdOut));
                }
                if (!File.Exists(tempOutput)) throw new InvalidOperationException("PDF 压缩未生成输出文件。");

                var inputSize = new FileInfo(inputPath).Length;
                var outputSize = new FileInfo(tempOutput).Length;
                // Never return a larger file: if the PDF is already fully optimized, keep the original bytes.
                if (outputSize >= inputSize)
                {
                    File.Copy(inputPath, tempOutput, true);
                    outputSize = inputSize;
                }
                if (File.Exists(outputPath)) File.Delete(outputPath);
                File.Move(tempOutput, outputPath);
                progress?.Report(new OperationProgress(100, "PDF 压缩完成"));
                return new MediaCompressionResult
                {
                    OutputPath = outputPath,
                    InputBytes = inputSize,
                    OutputBytes = outputSize,
                };
            }
            catch
            {
                try { if (File.Exists(tempOutput)) File.Delete(tempOutput); } catch { /* ignore */ }
                throw;
            }
        }

        // ------------------------------------------------------------------ process helpers

        private sealed class ProcessOutput
        {
            public int ExitCode { get; set; }
            public string StdOut { get; set; } = "";
            public string StdErr { get; set; } = "";
        }

        private static async Task<ProcessOutput> RunSimpleAsync(string fileName, IReadOnlyList<string> args, IProgress<OperationProgress>? progress,
            CancellationToken ct, string? progressMessage = null)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var process = new Process { StartInfo = psi };
            if (!process.Start()) throw new InvalidOperationException("无法启动内置组件：" + Path.GetFileName(fileName));
            try { process.StandardInput.Close(); } catch { /* ignore */ }
            var outTask = process.StandardOutput.ReadToEndAsync();
            var errTask = process.StandardError.ReadToEndAsync();
            using var reg = ct.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { /* ignore */ } });
            try
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(true); } catch { /* ignore */ }
                throw;
            }
            var stdout = await outTask.ConfigureAwait(false);
            var stderr = await errTask.ConfigureAwait(false);
            if (progress != null && !string.IsNullOrEmpty(progressMessage) && process.ExitCode == 0)
                progress.Report(new OperationProgress(85, progressMessage));
            return new ProcessOutput { ExitCode = process.ExitCode, StdOut = stdout, StdErr = stderr };
        }

        private static string ExtractErrorTail(string stderr, string stdout)
        {
            var text = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            var lines = text.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            if (lines.Count == 0) return "未知错误";
            var useful = lines.Where(l => !l.StartsWith("WARNING:", StringComparison.OrdinalIgnoreCase)).ToList();
            if (useful.Count == 0) useful = lines;
            return string.Join(" ", useful.TakeLast(2));
        }
    }
}
