using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ZipKeeper.Models;

namespace ZipKeeper.Services
{
    public sealed class ImageCompressionOptions
    {
        public List<string> InputFiles { get; set; } = new List<string>();
        public string OutputDirectory { get; set; } = "";
        public int Quality { get; set; } = 82;
        public int MaxDimension { get; set; } // 0 keeps original dimensions
    }

    public sealed class ImageCompressionResult
    {
        public int Succeeded { get; set; }
        public int Failed { get; set; }
        public long OriginalBytes { get; set; }
        public long OutputBytes { get; set; }
        public List<string> OutputFiles { get; set; } = new List<string>();
        public List<string> Errors { get; set; } = new List<string>();
    }

    public static class ImageCompressor
    {
        private static readonly HashSet<string> SupportedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".bmp"
        };

        public static bool IsSupported(string path) => SupportedExtensions.Contains(Path.GetExtension(path));

        public static Task<ImageCompressionResult> CompressAsync(ImageCompressionOptions options, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        {
            return Task.Run(() => CompressCore(options, progress, ct), ct);
        }

        private static ImageCompressionResult CompressCore(ImageCompressionOptions options, IProgress<OperationProgress>? progress, CancellationToken ct)
        {
            var result = new ImageCompressionResult();
            Directory.CreateDirectory(options.OutputDirectory);
            var outputDir = Path.GetFullPath(options.OutputDirectory);
            var files = options.InputFiles.Where(File.Exists).ToList();
            var total = Math.Max(1, files.Count);
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var input = Path.GetFullPath(files[i]);
                progress?.Report(new OperationProgress((int)(i * 100.0 / total), $"正在压缩 ({i + 1}/{files.Count})：{Path.GetFileName(input)}"));
                try
                {
                    var originalSize = new FileInfo(input).Length;
                    var isPng = input.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
                    var outputExt = isPng ? ".png" : ".jpg";
                    var baseName = Path.GetFileNameWithoutExtension(input);
                    var outputPath = Path.Combine(outputDir, baseName + outputExt);
                    if (string.Equals(Path.GetFullPath(outputPath), input, StringComparison.OrdinalIgnoreCase))
                        outputPath = Path.Combine(outputDir, baseName + "_compressed" + outputExt);
                    var suffix = 2;
                    while (!usedNames.Add(Path.GetFullPath(outputPath)) && !string.Equals(Path.GetFullPath(outputPath), input, StringComparison.OrdinalIgnoreCase))
                    {
                        outputPath = Path.Combine(outputDir, baseName + "_" + suffix + outputExt);
                        suffix++;
                    }

                    ct.ThrowIfCancellationRequested();
                    CompressSingle(input, outputPath, options.Quality, options.MaxDimension, isPng);
                    var outputSize = new FileInfo(outputPath).Length;

                    // If re-encoding made the file larger without resizing, keep the original bytes.
                    if (outputSize > originalSize && options.MaxDimension <= 0)
                    {
                        File.Copy(input, outputPath, true);
                        outputSize = originalSize;
                    }

                    result.Succeeded++;
                    result.OriginalBytes += originalSize;
                    result.OutputBytes += outputSize;
                    result.OutputFiles.Add(outputPath);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    result.Failed++;
                    result.Errors.Add($"{Path.GetFileName(input)}：{ex.Message}");
                }
            }

            progress?.Report(new OperationProgress(100, "图片压缩完成"));
            return result;
        }

        private static void CompressSingle(string inputPath, string outputPath, int quality, int maxDimension, bool isPng)
        {
            quality = Math.Max(10, Math.Min(100, quality));
            using var source = Image.FromFile(inputPath);
            var sourceWidth = source.Width;
            var sourceHeight = source.Height;

            var scale = 1.0;
            if (maxDimension > 0)
            {
                var longest = Math.Max(sourceWidth, sourceHeight);
                if (longest > maxDimension) scale = (double)maxDimension / longest;
            }
            var targetWidth = Math.Max(1, (int)Math.Round(sourceWidth * scale));
            var targetHeight = Math.Max(1, (int)Math.Round(sourceHeight * scale));

            var pixelFormat = isPng ? PixelFormat.Format32bppArgb : PixelFormat.Format24bppRgb;
            using var target = new Bitmap(targetWidth, targetHeight, pixelFormat);
            if (isPng) target.SetResolution(source.HorizontalResolution > 0 ? source.HorizontalResolution : 96f, source.VerticalResolution > 0 ? source.VerticalResolution : 96f);
            using (var graphics = Graphics.FromImage(target))
            {
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.CompositingQuality = CompositingQuality.HighQuality;
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.SmoothingMode = SmoothingMode.HighQuality;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.Clear(isPng ? Color.Transparent : Color.White);
                using var attributes = new ImageAttributes();
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                var destRect = new Rectangle(0, 0, targetWidth, targetHeight);
                graphics.DrawImage(source, destRect, 0, 0, sourceWidth, sourceHeight, GraphicsUnit.Pixel, attributes);
            }

            if (isPng)
            {
                target.Save(outputPath, ImageFormat.Png);
            }
            else
            {
                var codec = GetEncoder(ImageFormat.Jpeg) ?? throw new InvalidOperationException("系统中未找到 JPEG 编码器。");
                using var parameters = new EncoderParameters(1);
                parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                target.Save(outputPath, codec, parameters);
            }
        }

        private static ImageCodecInfo? GetEncoder(ImageFormat format)
        {
            return ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == format.Guid);
        }
    }
}
