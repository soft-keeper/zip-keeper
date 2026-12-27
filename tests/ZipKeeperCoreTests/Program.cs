using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using ZipKeeper.Helpers;
using ZipKeeper.Models;
using ZipKeeper.Services;

namespace ZipKeeperCoreTests
{
    internal sealed class SyncProgress : IProgress<OperationProgress>
    {
        public List<OperationProgress> Events { get; } = new List<OperationProgress>();
        public void Report(OperationProgress value)
        {
            lock (Events) Events.Add(value);
        }
    }

    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static void Check(bool condition, string name)
        {
            if (condition)
            {
                _passed++;
                Console.WriteLine("  [PASS] " + name);
            }
            else
            {
                _failed++;
                Console.WriteLine("  [FAIL] " + name);
            }
        }

        private static async Task<int> Main()
        {
            try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { /* redirected output may not support changing the console encoding */ }
            var root = Path.Combine(Path.GetTempPath(), "ZipKeeperTests_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(root);
            Console.WriteLine("Test root: " + root);
            try
            {
                await RunAllAsync(root);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("  [FAIL] Unhandled exception: " + ex);
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { Console.WriteLine("Could not clean up test root: " + root); }
            }

            Console.WriteLine();
            Console.WriteLine($"Result: {_passed} passed, {_failed} failed");
            return _failed == 0 ? 0 : 1;
        }

        private static async Task<int> RunToolAsync(string exe, string[] args)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            try { p.StandardInput.Close(); } catch { }
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(20000)) { try { p.Kill(true); } catch { } return -1; }
            await Task.WhenAll(o, e);
            return p.ExitCode;
        }

        private static void CreateSimplePdf(string path)
        {
            var content = new StringBuilder();
            content.Append("BT /F1 12 Tf 72 740 Td ");
            for (int i = 0; i < 260; i++)
            {
                content.Append("(").Append("ZipKeeper PDF compression test line ").Append(i.ToString("000"))
                    .Append(" - the quick brown fox jumps over the lazy dog.) Tj 0 -12 Td ");
            }
            content.Append("ET");
            var contentText = content.ToString();
            var objects = new List<string>
            {
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
                "<< /Length " + Encoding.ASCII.GetByteCount(contentText) + " >>\nstream\n" + contentText + "\nendstream",
                "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            };
            var sb = new StringBuilder();
            sb.Append("%PDF-1.4\n");
            var offsets = new List<int>();
            for (int i = 0; i < objects.Count; i++)
            {
                offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
                sb.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
            }
            var xrefOffset = Encoding.ASCII.GetByteCount(sb.ToString());
            sb.Append("xref\n0 ").Append(objects.Count + 1).Append("\n0000000000 65535 f \n");
            foreach (var off in offsets) sb.Append(off.ToString("0000000000")).Append(" 00000 n \n");
            sb.Append("trailer\n<< /Size ").Append(objects.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n").Append(xrefOffset).Append("\n%%EOF\n");
            File.WriteAllText(path, sb.ToString(), Encoding.ASCII);
        }

        private static async Task RunAllAsync(string root)
        {
            var svc = new SevenZipService();
            var srcDir = Path.Combine(root, "src");
            Directory.CreateDirectory(Path.Combine(srcDir, "sub"));
            Directory.CreateDirectory(Path.Combine(srcDir, "empty dir"));
            File.WriteAllText(Path.Combine(srcDir, "a.txt"), "hello");
            File.WriteAllText(Path.Combine(srcDir, "sub", "b.txt"), "world world world");
            File.WriteAllText(Path.Combine(srcDir, "中文 文件.txt"), "内容测试");

            // ---------------------------------------------------------- ZIP create / list
            Console.WriteLine("\n[1] Create ZIP, listing, folder aggregation");
            var zipPath = Path.Combine(root, "out", "sample.zip");
            var progress = new SyncProgress();
            await svc.CreateAsync(new CreateArchiveOptions
            {
                ArchivePath = zipPath,
                Format = "zip",
                Level = 5,
                Sources = new List<string> { srcDir },
            }, progress);
            Check(File.Exists(zipPath), "ZIP archive created");
            Check(progress.Events.Count > 0 && progress.Events.Last().Percent == 100, "Progress reports completion");

            var listing = await svc.ListAsync(zipPath);
            Check(listing.Format == "zip", "Listing format is zip");
            Check(listing.Entries.Any(e => e.Path == "src/a.txt" && e.Size == 5), "a.txt listed with size 5");
            Check(listing.Entries.Any(e => e.Path == "src/中文 文件.txt"), "Unicode entry name parsed");
            Check(!listing.Entries.Any(e => e.Path.StartsWith("output", StringComparison.OrdinalIgnoreCase)), "No bogus entries in listing");

            var rootChildren = ArchiveBrowserService.GetArchiveChildren(listing, "");
            Check(rootChildren.Count == 1 && rootChildren[0].Name == "src" && rootChildren[0].IsDirectory, "Root has single folder src");
            var srcFolder = rootChildren[0];
            Check(srcFolder.Size == 5 + 17 + 12, "Folder size aggregates recursive file sizes");
            var srcChildren = ArchiveBrowserService.GetArchiveChildren(listing, "src");
            Check(srcChildren.Any(i => i.Name == "sub" && i.IsDirectory), "Subfolder shown in src");
            Check(srcChildren.Any(i => i.Name == "empty dir" && i.IsDirectory), "Empty directory shown in src");
            Check(srcChildren.Count(i => !i.IsDirectory) == 2, "Two direct files in src");

            var sorted = ArchiveBrowserService.GetArchiveChildren(listing, "src");
            ArchiveBrowserService.SortItems(sorted, "Size", false);
            Check(sorted.First().IsDirectory && sorted.First().Name == "sub", "Descending sort keeps folders first and picks largest folder");

            // ---------------------------------------------------------- Extract all
            Console.WriteLine("\n[2] Extract all");
            var extractDir = Path.Combine(root, "extracted");
            await svc.ExtractAsync(new ExtractOptions { ArchivePath = zipPath, DestinationDirectory = extractDir });
            Check(File.ReadAllText(Path.Combine(extractDir, "src", "a.txt")) == "hello", "Extracted a.txt content matches");
            Check(File.ReadAllText(Path.Combine(extractDir, "src", "sub", "b.txt")) == "world world world", "Extracted b.txt content matches");
            Check(Directory.Exists(Path.Combine(extractDir, "src", "empty dir")), "Empty directory extracted");
            Check(File.Exists(Path.Combine(extractDir, "src", "中文 文件.txt")), "Unicode file extracted");

            // ---------------------------------------------------------- Extract selected
            Console.WriteLine("\n[3] Extract selected entry and folder");
            var selectedDir = Path.Combine(root, "selected");
            await svc.ExtractAsync(new ExtractOptions
            {
                ArchivePath = zipPath,
                DestinationDirectory = selectedDir,
                EntryPaths = new List<string> { "src/sub" },
            });
            Check(File.Exists(Path.Combine(selectedDir, "src", "sub", "b.txt")), "Selected folder extracted recursively");
            Check(!File.Exists(Path.Combine(selectedDir, "src", "a.txt")), "Unselected file not extracted");

            // ---------------------------------------------------------- Add / rename / delete
            Console.WriteLine("\n[4] Add, rename, delete inside archive");
            var extra = Path.Combine(root, "extra.txt");
            File.WriteAllText(extra, "extra-data");
            await svc.AddAsync(zipPath, new[] { extra }, "src", level: 5);
            listing = await svc.ListAsync(zipPath);
            Check(listing.Entries.Any(e => e.Path == "src/extra.txt" && e.Size == 10), "File added into subfolder prefix");

            await svc.RenameEntryAsync(zipPath, "src/extra.txt", "src/renamed.txt");
            listing = await svc.ListAsync(zipPath);
            Check(listing.Entries.Any(e => e.Path == "src/renamed.txt"), "Entry renamed");
            Check(!listing.Entries.Any(e => e.Path == "src/extra.txt"), "Old entry gone after rename");

            await svc.DeleteEntriesAsync(zipPath, new[] { "src/renamed.txt" });
            listing = await svc.ListAsync(zipPath);
            Check(!listing.Entries.Any(e => e.Path == "src/renamed.txt"), "Entry deleted");

            // Add folder with prefix
            var extraDir = Path.Combine(root, "assets");
            Directory.CreateDirectory(Path.Combine(extraDir, "nested"));
            File.WriteAllText(Path.Combine(extraDir, "nested", "c.txt"), "ccc");
            await svc.AddAsync(zipPath, new[] { extraDir }, "src", level: 5);
            listing = await svc.ListAsync(zipPath);
            Check(listing.Entries.Any(e => e.Path == "src/assets/nested/c.txt"), "Folder added under prefix");

            // ---------------------------------------------------------- Search
            Console.WriteLine("\n[5] Search");
            var flat = ArchiveBrowserService.SearchArchive(listing, "src", "b", false, false);
            Check(flat.Any(i => i.Name == "sub"), "Non-recursive search finds direct folder");
            var recursive = ArchiveBrowserService.SearchArchive(listing, "src", "b.txt", true, false);
            Check(recursive.Any(i => i.Name.EndsWith("b.txt", StringComparison.Ordinal)), "Recursive search finds nested file");
            var caseSensitive = ArchiveBrowserService.SearchArchive(listing, "", "B.TXT", true, true);
            Check(caseSensitive.Count == 0, "Case-sensitive search excludes mismatched case");

            // ---------------------------------------------------------- Encrypted ZIP
            Console.WriteLine("\n[6] Encrypted ZIP");
            var encZip = Path.Combine(root, "enc.zip");
            await svc.CreateAsync(new CreateArchiveOptions
            {
                ArchivePath = encZip,
                Format = "zip",
                Level = 5,
                Password = "s3cret!pass",
                Sources = new List<string> { srcDir },
            });
            var encList = await svc.ListAsync(encZip);
            Check(encList.HasEncryptedEntries, "Encrypted entries flagged in listing");
            var wrongPwd = false;
            try
            {
                await svc.ExtractAsync(new ExtractOptions { ArchivePath = encZip, DestinationDirectory = Path.Combine(root, "bad_out"), Password = "wrong" });
            }
            catch (ArchiveOperationException ex) when (ex.IsPasswordError)
            {
                wrongPwd = true;
            }
            Check(wrongPwd, "Wrong ZIP password reports password error");
            var encOut = Path.Combine(root, "enc_out");
            await svc.ExtractAsync(new ExtractOptions { ArchivePath = encZip, DestinationDirectory = encOut, Password = "s3cret!pass" });
            Check(File.ReadAllText(Path.Combine(encOut, "src", "a.txt")) == "hello", "ZIP extracted with correct password");

            // ---------------------------------------------------------- Header-encrypted 7Z
            Console.WriteLine("\n[7] Header-encrypted 7Z");
            var enc7z = Path.Combine(root, "enc.7z");
            await svc.CreateAsync(new CreateArchiveOptions
            {
                ArchivePath = enc7z,
                Format = "7z",
                Level = 3,
                Password = "7z密码",
                EncryptNames = true,
                Sources = new List<string> { srcDir },
            });
            var noPwd = false;
            try
            {
                await svc.ListAsync(enc7z);
            }
            catch (ArchiveOperationException ex) when (ex.IsPasswordError)
            {
                noPwd = true;
            }
            Check(noPwd, "Header-encrypted 7Z listing asks for password");
            var listing7z = await svc.ListAsync(enc7z, "7z密码");
            Check(listing7z.Format == "7z" && listing7z.Entries.Any(e => e.Path == "src/sub/b.txt"), "7Z listing with password works");
            var out7z = Path.Combine(root, "out7z");
            await svc.ExtractAsync(new ExtractOptions { ArchivePath = enc7z, DestinationDirectory = out7z, Password = "7z密码" });
            Check(File.ReadAllText(Path.Combine(out7z, "src", "sub", "b.txt")) == "world world world", "7Z extracted with password");

            // ---------------------------------------------------------- TAR.GZ
            Console.WriteLine("\n[8] TAR.GZ create/list/extract/test");
            var tgzPath = Path.Combine(root, "archive.tar.gz");
            await svc.CreateAsync(new CreateArchiveOptions
            {
                ArchivePath = tgzPath,
                Format = "tar.gz",
                Level = 5,
                Sources = new List<string> { srcDir },
            });
            Check(File.Exists(tgzPath), "tar.gz created");
            var tgzListing = await svc.ListAsync(tgzPath);
            Check(tgzListing.Format == "tar.gz", "tar.gz unwrapped format reported");
            Check(tgzListing.Entries.Any(e => e.Path == "src/a.txt"), "tar.gz listing contains files");
            var tgzOut = Path.Combine(root, "tgz_out");
            await svc.ExtractAsync(new ExtractOptions { ArchivePath = tgzPath, DestinationDirectory = tgzOut });
            Check(File.ReadAllText(Path.Combine(tgzOut, "src", "a.txt")) == "hello", "tar.gz extracted to files");
            await svc.TestAsync(tgzPath);
            Check(true, "tar.gz test succeeds");

            // ---------------------------------------------------------- Integrity test + corrupt archive
            Console.WriteLine("\n[9] Integrity test and corrupt archive");
            await svc.TestAsync(zipPath);
            Check(true, "ZIP test succeeds");
            var corrupt = Path.Combine(root, "corrupt.zip");
            File.WriteAllText(corrupt, "this is not a zip file");
            var corruptFailed = false;
            try
            {
                await svc.ListAsync(corrupt);
            }
            catch (ArchiveOperationException)
            {
                corruptFailed = true;
            }
            Check(corruptFailed, "Corrupt archive raises ArchiveOperationException");

            // ---------------------------------------------------------- Cancellation
            Console.WriteLine("\n[10] Cancellation");
            var bigDir = Path.Combine(root, "big");
            Directory.CreateDirectory(bigDir);
            var random = new Random(42);
            var data = new byte[200_000];
            for (int i = 0; i < 60; i++)
            {
                random.NextBytes(data);
                File.WriteAllBytes(Path.Combine(bigDir, "f" + i + ".bin"), data);
            }
            var bigZip = Path.Combine(root, "big.zip");
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel();
                var canceled = false;
                try
                {
                    await svc.CreateAsync(new CreateArchiveOptions { ArchivePath = bigZip, Format = "7z", Level = 9, Sources = new List<string> { bigDir } }, null, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    canceled = true;
                }
                Check(canceled, "Cancelled operation throws OperationCanceledException");
                Check(!File.Exists(bigZip), "No partial archive left behind after cancellation");
            }

            // ---------------------------------------------------------- Image compression
            Console.WriteLine("\n[11] Image compression");
            var imgInput = Path.Combine(root, "photo.jpg");
            using (var bmp = new Bitmap(1200, 800))
            using (var g = Graphics.FromImage(bmp))
            {
                using var brush = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 1200, 800), Color.SteelBlue, Color.OrangeRed, 35f);
                g.FillRectangle(brush, 0, 0, 1200, 800);
                using var font = new Font("Segoe UI", 72, FontStyle.Bold);
                g.DrawString("ZIPKEEPER", font, Brushes.White, 120, 300);
                bmp.Save(imgInput, ImageFormat.Jpeg);
            }
            var imgOutDir = Path.Combine(root, "img_out");
            var imgResult = await ImageCompressor.CompressAsync(new ImageCompressionOptions
            {
                InputFiles = new List<string> { imgInput },
                OutputDirectory = imgOutDir,
                Quality = 70,
                MaxDimension = 600,
            });
            Check(imgResult.Succeeded == 1 && imgResult.Failed == 0, "Image compressed successfully");
            var imgOut = Path.Combine(imgOutDir, "photo.jpg");
            using (var check = Image.FromFile(imgOut))
            {
                Check(check.Width == 600 && check.Height == 400, "Image resized to max dimension 600");
            }
            Check(new FileInfo(imgOut).Length < new FileInfo(imgInput).Length, "Compressed image smaller than source");

            // ---------------------------------------------------------- Video compression (bundled FFmpeg)
            Console.WriteLine("\n[13] Video compression (bundled FFmpeg)");
            var ffmpeg = MediaToolsService.FindFfmpeg();
            Check(ffmpeg != null, "Bundled FFmpeg found");
            if (ffmpeg != null)
            {
                var videoIn = Path.Combine(root, "video_in.mp4");
                var videoOut = Path.Combine(root, "video_out.mp4");
                var genPsi = new ProcessStartInfo
                {
                    FileName = ffmpeg,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = true,
                };
                foreach (var a in new[] { "-y", "-nostdin", "-f", "lavfi", "-i", "testsrc=duration=2:size=640x360:rate=30", "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
                                 "-c:v", "libx264", "-preset", "ultrafast", "-b:v", "3000k", "-c:a", "aac", "-shortest", videoIn })
                    genPsi.ArgumentList.Add(a);
                using (var gen = Process.Start(genPsi)!)
                {
                    try { gen.StandardInput.Close(); } catch { }
                    var genOut = gen.StandardOutput.ReadToEndAsync();
                    var genErr = gen.StandardError.ReadToEndAsync();
                    if (!gen.WaitForExit(20000)) { try { gen.Kill(true); } catch { } }
                }
                Check(File.Exists(videoIn) && new FileInfo(videoIn).Length > 1000, "Generated test video with FFmpeg");
                var duration = await MediaToolsService.GetVideoDurationAsync(videoIn, ffmpeg);
                Check(duration > 1.5 && duration < 2.6, "Video duration probed");
                var vprogress = new SyncProgress();
                var vres = await MediaToolsService.CompressVideoAsync(videoIn, videoOut, MediaToolsService.VideoPresets.Last(), ffmpeg, duration, vprogress);
                Check(File.Exists(videoOut) && vres.OutputBytes > 1000, "Compressed video created");
                Check(vres.OutputBytes < vres.InputBytes, "Compressed video is smaller than source");
                Check(vprogress.Events.Count > 0 && vprogress.Events.Last().Percent == 100, "Video progress reaches 100%");
                var outDuration = await MediaToolsService.GetVideoDurationAsync(videoOut, ffmpeg);
                Check(Math.Abs(outDuration - duration) < 0.6, "Compressed video duration preserved");
            }
            else
            {
                Check(false, "Bundled FFmpeg should be present in Tools\\ffmpeg");
            }

            // ---------------------------------------------------------- PDF compression (bundled qpdf)
            Console.WriteLine("\n[14] PDF compression (bundled qpdf)");
            var qpdf = MediaToolsService.FindQpdf();
            Check(qpdf != null, "Bundled qpdf found");
            if (qpdf != null)
            {
                var pdfOriginal = Path.Combine(root, "original.pdf");
                CreateSimplePdf(pdfOriginal);
                Check(new FileInfo(pdfOriginal).Length > 8000, "Generated uncompressed test PDF");
                var pdfLossless = Path.Combine(root, "lossless.pdf");
                var pdfProgress = new SyncProgress();
                var pdfRes = await MediaToolsService.CompressPdfAsync(pdfOriginal, pdfLossless, MediaToolsService.PdfPresets[0], qpdf, null, pdfProgress);
                Check(File.Exists(pdfLossless) && pdfRes.OutputBytes > 500, "Lossless PDF output created");
                Check(pdfRes.OutputBytes < pdfRes.InputBytes, "Lossless PDF is smaller than source");
                Check(pdfProgress.Events.Count > 0 && pdfProgress.Events.Last().Percent == 100, "PDF progress reaches 100%");
                Check(File.ReadAllText(pdfLossless).StartsWith("%PDF-", StringComparison.Ordinal), "PDF output has valid header");
                var pdfStrong = Path.Combine(root, "strong.pdf");
                var strongRes = await MediaToolsService.CompressPdfAsync(pdfOriginal, pdfStrong, MediaToolsService.PdfPresets[2], qpdf);
                Check(File.Exists(pdfStrong) && strongRes.OutputBytes <= strongRes.InputBytes, "Strong PDF preset produces valid output");

                var pdfEnc = Path.Combine(root, "encrypted.pdf");
                var pdfDec = Path.Combine(root, "encrypted_out.pdf");
                var encExit = await RunToolAsync(qpdf, new[] { "--encrypt", "secret123", "owner123", "256", "--", pdfOriginal, pdfEnc });
                Check(encExit == 0 && File.Exists(pdfEnc), "Encrypted PDF prepared with bundled qpdf");
                var pdfPwdRequired = false;
                try
                {
                    await MediaToolsService.CompressPdfAsync(pdfEnc, pdfDec, MediaToolsService.PdfPresets[0], qpdf);
                }
                catch (PdfPasswordException)
                {
                    pdfPwdRequired = true;
                }
                Check(pdfPwdRequired, "Encrypted PDF reports password required");
                var decRes = await MediaToolsService.CompressPdfAsync(pdfEnc, pdfDec, MediaToolsService.PdfPresets[0], qpdf, "secret123");
                Check(File.Exists(pdfDec) && decRes.OutputBytes > 500, "Encrypted PDF compressed with password");
            }

            // ---------------------------------------------------------- Explorer shell integration (isolated registry root)
            Console.WriteLine("\n[15] Explorer shell integration (isolated test registry root)");
            var testRegistryRoot = "Software\\ZipKeeperTests\\" + Guid.NewGuid().ToString("N");
            var shell = new ShellIntegrationService(testRegistryRoot);
            var fakeExe = Path.Combine(root, "ZipKeeper.exe");
            File.WriteAllText(fakeExe, "stub");
            var fakeExeFull = Path.GetFullPath(fakeExe);
            try
            {
                shell.EnableAssociations(fakeExe);
                Check(shell.AreAssociationsEnabled(), "Associations report enabled after registration");
                Check(string.Equals(shell.GetRegisteredExecutablePath(), fakeExeFull, StringComparison.OrdinalIgnoreCase), "Registered executable path parsed from ProgID command");
                Check(shell.MatchesCurrentExecutable(fakeExe), "Registered executable matches current path");
                using (var command = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\ZipKeeper.Archive\shell\open\command"))
                    Check(command?.GetValue("") as string == "\"" + fakeExeFull + "\" \"%1\"", "ProgID open command uses quoted exe and %1");
                using (var capabilities = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\ZipKeeper\Capabilities"))
                    Check(capabilities?.GetValue("ApplicationName") as string == "ZipKeeper", "Capabilities application name registered");
                using (var fileAssociations = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\ZipKeeper\Capabilities\FileAssociations"))
                    Check(fileAssociations?.GetValue(".zip") as string == "ZipKeeper.Archive" &&
                          fileAssociations?.GetValue(".7z") as string == "ZipKeeper.Archive" &&
                          fileAssociations?.GetValue(".rar") as string == "ZipKeeper.Archive", "Capabilities file associations registered");
                using (var registeredApps = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\RegisteredApplications"))
                    Check(registeredApps?.GetValue("ZipKeeper") as string == testRegistryRoot + @"\ZipKeeper\Capabilities", "RegisteredApplications entry written");
                var allExtensionsRegistered = true;
                foreach (var ext in ShellIntegrationService.ArchiveExtensions)
                {
                    using var extKey = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\" + ext);
                    using var openWith = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\" + ext + @"\OpenWithProgids");
                    if (extKey?.GetValue("") as string != "ZipKeeper.Archive" || openWith?.GetValue("ZipKeeper.Archive") == null)
                        allExtensionsRegistered = false;
                }
                Check(allExtensionsRegistered, "All archive extensions registered for Open With and best-effort default");
                using (var applications = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\Applications\ZipKeeper.exe\shell\open\command"))
                    Check(applications?.GetValue("") as string == "\"" + fakeExeFull + "\" \"%1\"", "Open With application entry registered");

                shell.EnableContextMenu(fakeExe);
                Check(shell.IsContextMenuEnabled(), "Context menu reports enabled after registration");
                using (var verb = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\.zip\shell\ZipKeeperOpen\command"))
                    Check(verb?.GetValue("") as string == "\"" + fakeExeFull + "\" \"%1\"", "Archive open-with-ZipKeeper verb registered");
                using (var verb = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\.zip\shell\ZipKeeperExtractHere\command"))
                    Check(verb?.GetValue("") as string == "\"" + fakeExeFull + "\" --extract-here \"%1\"", "Archive extract-here verb registered");
                using (var verb = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\.7z\shell\ZipKeeperExtractFolder\command"))
                    Check(verb?.GetValue("") as string == "\"" + fakeExeFull + "\" --extract-folder \"%1\"", "Archive extract-folder verb registered");
                using (var verb = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\.rar\shell\ZipKeeperExtractTo\command"))
                    Check(verb?.GetValue("") as string == "\"" + fakeExeFull + "\" --extract-to \"%1\"", "Archive extract-to verb registered");
                using (var verb = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\*\shell\ZipKeeperCompress\command"))
                    Check(verb?.GetValue("") as string == "\"" + fakeExeFull + "\" --compress \"%1\"", "File compress verb registered");
                using (var verb = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\Directory\shell\ZipKeeperCompress\command"))
                    Check(verb?.GetValue("") as string == "\"" + fakeExeFull + "\" --compress \"%1\"", "Folder compress verb registered");
                using (var verb = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\Directory\Background\shell\ZipKeeperNew\command"))
                    Check(verb?.GetValue("") as string == "\"" + fakeExeFull + "\" --new-archive \"%V\"", "Folder background new-archive verb registered");
                Check(string.Equals(shell.GetContextMenuExecutablePath(), fakeExeFull, StringComparison.OrdinalIgnoreCase), "Context menu executable path parsed");

                shell.Apply(false, false, fakeExe);
                Check(!shell.AreAssociationsEnabled(), "Associations disabled after Apply(false, false)");
                Check(!shell.IsContextMenuEnabled(), "Context menu disabled after Apply(false, false)");
                Check(Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\ZipKeeper.Archive") == null, "ProgID key removed on disable");
                Check(Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\Applications\ZipKeeper.exe") == null, "Open With application key removed on disable");
                Check(Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\ZipKeeper\Capabilities") == null, "Capabilities key removed on disable");
                using (var registeredApps = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\RegisteredApplications"))
                    Check(registeredApps?.GetValue("ZipKeeper") == null, "RegisteredApplications entry removed on disable");
                using (var openWith = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\.zip\OpenWithProgids"))
                    Check(openWith?.GetValue("ZipKeeper.Archive") == null, "OpenWithProgids entry removed on disable");
                using (var extKey = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\.zip"))
                    Check((extKey?.GetValue("") as string) != "ZipKeeper.Archive", "Best-effort default association removed on disable");
                Check(Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\.zip\shell\ZipKeeperExtractHere") == null, "Archive extract verb keys removed on disable");
                Check(Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\*\shell\ZipKeeperCompress") == null, "File compress verb removed on disable");
                Check(Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\Directory\Background\shell\ZipKeeperNew") == null, "Folder background verb removed on disable");

                // Existing per-user default for an extension must not be clobbered or removed.
                using (var foreign = Registry.CurrentUser.CreateSubKey(testRegistryRoot + @"\Classes\.zip"))
                    foreign.SetValue("", "OtherApp.Zip");
                shell.EnableAssociations(fakeExe);
                using (var extKey = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\.zip"))
                    Check(extKey?.GetValue("") as string == "OtherApp.Zip", "Existing per-user extension default preserved");
                shell.DisableAssociations();
                using (var extKey = Registry.CurrentUser.OpenSubKey(testRegistryRoot + @"\Classes\.zip"))
                    Check(extKey?.GetValue("") as string == "OtherApp.Zip", "Foreign extension default preserved after disable");

                Check(ShellIntegrationService.ExtractExecutableFromCommand("\"C:\\A B\\ZipKeeper.exe\" \"%1\"") == @"C:\A B\ZipKeeper.exe", "Command executable parser handles quoted paths and spaces");
                Check(ShellIntegrationService.ExtractExecutableFromCommand("ZipKeeper.exe --open") == "ZipKeeper.exe", "Command executable parser handles unquoted paths");
            }
            finally
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(testRegistryRoot, false); } catch { /* ignore */ }
                try { Registry.CurrentUser.DeleteSubKeyTree("Software\\ZipKeeperTests", false); } catch { /* ignore */ }
            }

            // ---------------------------------------------------------- Startup argument parsing
            Console.WriteLine("\n[16] Startup argument parsing");
            var argCases = new (string[] Args, StartupAction Action, string? Path)[]
            {
                (new[] { @"C:\demo.zip" }, StartupAction.OpenPath, @"C:\demo.zip"),
                (new[] { "--extract-here", @"C:\a b.zip" }, StartupAction.ExtractHere, @"C:\a b.zip"),
                (new[] { "--extract-folder", @"C:\c.7z" }, StartupAction.ExtractFolder, @"C:\c.7z"),
                (new[] { "--extract-to", @"C:\d.rar" }, StartupAction.ExtractTo, @"C:\d.rar"),
                (new[] { "--compress", @"C:\folder with space" }, StartupAction.Compress, @"C:\folder with space"),
                (new[] { "--new-archive", @"C:\out" }, StartupAction.NewArchiveInFolder, @"C:\out"),
                (new[] { "--test-archive", @"C:\e.zip" }, StartupAction.TestArchive, @"C:\e.zip"),
                (new[] { "--archive-info", @"C:\f.7z" }, StartupAction.ArchiveInfo, @"C:\f.7z"),
                (new[] { "--extract-here=C:\\inline.zip" }, StartupAction.ExtractHere, @"C:\inline.zip"),
                (new[] { "--register-associations" }, StartupAction.RegisterAssociations, null),
                (new[] { "--register-context-menu" }, StartupAction.RegisterContextMenu, null),
                (new[] { "--unregister-shell" }, StartupAction.UnregisterShell, null),
            };
            foreach (var c in argCases)
            {
                var parsed = StartupArgumentParser.Parse(c.Args);
                Check(parsed.Action == c.Action && parsed.Path == c.Path, $"Parsed {string.Join(" ", c.Args)} -> {c.Action}");
            }
            var headlessParsed = StartupArgumentParser.Parse(new[] { "--register-shell" });
            Check(headlessParsed.IsHeadless && !StartupArgumentParser.Parse(new[] { "--extract-here", "x.zip" }).IsHeadless, "Headless flag only set for registration switches");
            var multiCompress = StartupArgumentParser.Parse(new[] { "--compress", @"C:\a.txt", @"C:\b c.txt", @"C:\dir" });
            Check(multiCompress.Action == StartupAction.Compress && multiCompress.Paths.Count == 3 &&
                  multiCompress.Path == @"C:\a.txt" && multiCompress.Paths[2] == @"C:\dir",
                  "Multi-path --compress parses all selected paths");
            var noArgs = StartupArgumentParser.Parse(Array.Empty<string>());
            Check(noArgs.Action == StartupAction.Default && noArgs.Path == null, "No arguments -> default startup");
            var unknown = StartupArgumentParser.Parse(new[] { "--unknown" });
            Check(unknown.Action == StartupAction.Default, "Unknown switch -> default startup");

            // ---------------------------------------------------------- Bundled sample archive (read-only)
            Console.WriteLine("\n[12] Bundled sample archive (read-only)");
            var sample = (string?)null;
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && sample == null)
            {
                var candidate = Path.Combine(dir.FullName, "samples", "demo.zip");
                if (File.Exists(candidate)) sample = candidate;
                dir = dir.Parent;
            }
            if (sample == null)
            {
                var cwdCandidate = Path.Combine(Directory.GetCurrentDirectory(), "samples", "demo.zip");
                if (File.Exists(cwdCandidate)) sample = cwdCandidate;
            }
            if (sample != null)
            {
                var sampleListing = await svc.ListAsync(sample);
                var sampleRoot = ArchiveBrowserService.GetArchiveChildren(sampleListing, "");
                Check(sampleRoot.Any(n => n.IsDirectory && n.Name == "DemoProject"), "Bundled sample root folder parsed");
                Check(sampleListing.TotalUncompressedSize == 36753, "Bundled sample uncompressed size matches");
                var folder = sampleRoot.First(n => n.IsDirectory && n.Name == "DemoProject");
                var children = ArchiveBrowserService.GetArchiveChildren(sampleListing, folder.FullPath);
                Console.WriteLine($"    Sample folder: {folder.Name}, size={FormatUtils.FormatSize(folder.Size)}, children={children.Count}, folderRatio={FormatUtils.FormatRatio(folder.Size, folder.PackedSize)}");
            }
            else
            {
                Check(false, "Bundled sample archive found");
                Check(false, "Bundled sample archive parsed");
            }
        }
    }
}
