using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ImageFolderToPdfA.Models;
using ImageMagick;
using IronOcr;
using iText.IO.Font;
using iText.IO.Image;
using iText.Kernel.Font;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Layout;
using iText.Layout.Element;
using iText.Pdfa;
using Path = System.IO.Path;

namespace ImageFolderToPdfA.Services
{
    public sealed class HybridPdfAConversionService : IConversionService
    {
        public async Task<ConversionResult> ConvertAsync(ImageJob job, AppSettings settings, CancellationToken cancellationToken)
        {
            if (job == null)
            {
                return new ConversionResult
                {
                    Success = false,
                    Message = "Το job είναι null."
                };
            }

            if (job.SourcePaths != null && job.SourcePaths.Count > 0)
            {
                return await ConvertManyToSinglePdfAAsync(
                    new BatchPdfARequest
                    {
                        SourcePaths = job.SourcePaths,
                        OutputPdfPath = job.OutputPdfPath
                    },
                    settings,
                    cancellationToken);
            }

            if (string.IsNullOrWhiteSpace(job.SourcePath))
            {
                return new ConversionResult
                {
                    Success = false,
                    Message = "Δεν δόθηκε source path."
                };
            }

            return await ConvertManyToSinglePdfAAsync(
                new BatchPdfARequest
                {
                    SourcePaths = new List<string> { job.SourcePath },
                    OutputPdfPath = job.OutputPdfPath
                },
                settings,
                cancellationToken);
        }

        public async Task<ConversionResult> ConvertManyToSinglePdfAAsync(
            BatchPdfARequest request,
            AppSettings settings,
            CancellationToken cancellationToken)
        {
            return await Task.Run(() =>
            {
                var sw = Stopwatch.StartNew();

                var result = new ConversionResult
                {
                    OutputPdfPath = request != null ? request.OutputPdfPath : string.Empty
                };

                string tempFolder = null;
                var tempFiles = new List<string>();

                try
                {
                    if (request == null)
                    {
                        result.Success = false;
                        result.Message = "Το request είναι null.";
                        return result;
                    }

                    if (request.SourcePaths == null || request.SourcePaths.Count == 0)
                    {
                        result.Success = false;
                        result.Message = "Δεν δόθηκαν αρχεία εισόδου.";
                        return result;
                    }

                    var validSourcePaths = request.SourcePaths
                        .Where(x => !string.IsNullOrWhiteSpace(x))
                        .Where(File.Exists)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    if (validSourcePaths.Count == 0)
                    {
                        result.Success = false;
                        result.Message = "Δεν βρέθηκαν έγκυρα αρχεία εισόδου.";
                        return result;
                    }

                    if (string.IsNullOrWhiteSpace(request.OutputPdfPath))
                    {
                        result.Success = false;
                        result.Message = "Δεν δόθηκε output path.";
                        return result;
                    }

                    if (!File.Exists(settings.IccProfilePath))
                    {
                        result.Success = false;
                        result.Message = "Δεν βρέθηκε το ICC profile.";
                        return result;
                    }

                    var outputDirectory = Path.GetDirectoryName(request.OutputPdfPath);
                    if (string.IsNullOrWhiteSpace(outputDirectory))
                    {
                        result.Success = false;
                        result.Message = "Μη έγκυρο output directory.";
                        return result;
                    }

                    Directory.CreateDirectory(outputDirectory);

                    if (File.Exists(request.OutputPdfPath))
                    {
                        if (settings.SkipIfOutputExists && !settings.OverwriteExisting)
                        {
                            result.Success = true;
                            result.Message = "Παραλείφθηκε επειδή υπάρχει ήδη output.";
                            return result;
                        }

                        if (settings.OverwriteExisting)
                        {
                            File.Delete(request.OutputPdfPath);
                        }
                    }

                    var licenseKey = ConfigurationManager.AppSettings["IronOcr.LicenseKey"];
                    if (!string.IsNullOrWhiteSpace(licenseKey))
                    {
                        IronOcr.License.LicenseKey = licenseKey;
                    }

                    tempFolder = Path.Combine(
                        Path.GetTempPath(),
                        "ImageFolderToPdfA_Hybrid",
                        Guid.NewGuid().ToString("N"));

                    Directory.CreateDirectory(tempFolder);

                    var overlayFontPath = ResolveOverlayFontPath(settings);
                    if (string.IsNullOrWhiteSpace(overlayFontPath) || !File.Exists(overlayFontPath))
                    {
                        result.Success = false;
                        result.Message = "Δεν βρέθηκε κατάλληλη γραμματοσειρά για το OCR overlay.";
                        return result;
                    }

                    var ocr = new IronTesseract();
                    ConfigureLanguage(ocr, settings);
                    ConfigureEngine(ocr);

                    using (var iccStream = new FileStream(settings.IccProfilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (var writer = new PdfWriter(request.OutputPdfPath))
                    {
                        var outputIntent = new PdfOutputIntent(
                            "Custom",
                            "",
                            "http://www.color.org",
                            "sRGB IEC61966-2.1",
                            iccStream);

                        var pdf = new PdfADocument(
                            writer,
                            PdfAConformance.PDF_A_3A,
                            outputIntent);

                        pdf.SetTagged();
                        pdf.GetCatalog().SetLang(new PdfString("el-GR"));
                        pdf.GetDocumentInfo().SetTitle(Path.GetFileNameWithoutExtension(request.OutputPdfPath));
                        pdf.GetDocumentInfo().SetCreator("ImageFolderToPdfA");
                        pdf.GetDocumentInfo().SetAuthor("ImageFolderToPdfA");

                        var document = new Document(pdf);
                        document.SetMargins(0, 0, 0, 0);

                        var overlayFont = PdfFontFactory.CreateFont(
                            overlayFontPath,
                            PdfEncodings.IDENTITY_H,
                            PdfFontFactory.EmbeddingStrategy.FORCE_EMBEDDED);

                        int totalPages = 0;

                        foreach (var sourcePath in validSourcePaths)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
                            bool isTiff = extension == ".tif" || extension == ".tiff";

                            if (isTiff)
                            {
                                using (var collection = new MagickImageCollection(sourcePath))
                                {
                                    for (int i = 0; i < collection.Count; i++)
                                    {
                                        cancellationToken.ThrowIfCancellationRequested();

                                        using (var frame = (MagickImage)collection[i].Clone())
                                        {
                                            AppendPageFromImage(
                                                frame,
                                                sourcePath,
                                                i + 1,
                                                ocr,
                                                pdf,
                                                document,
                                                overlayFont,
                                                tempFolder,
                                                tempFiles,
                                                cancellationToken);

                                            totalPages++;
                                        }
                                    }
                                }
                            }
                            else
                            {
                                using (var image = new MagickImage(sourcePath))
                                {
                                    AppendPageFromImage(
                                        image,
                                        sourcePath,
                                        1,
                                        ocr,
                                        pdf,
                                        document,
                                        overlayFont,
                                        tempFolder,
                                        tempFiles,
                                        cancellationToken);

                                    totalPages++;
                                }
                            }
                        }

                        document.Close();

                        result.Success = true;
                        result.Message = "ΟΚ - Σελίδες: " + totalPages;
                        return result;
                    }
                }
                catch (OperationCanceledException)
                {
                    result.Success = false;
                    result.Message = "Ακυρώθηκε.";
                    return result;
                }
                catch (Exception ex)
                {
                    result.Success = false;
                    result.Message = ex.ToString();
                    return result;
                }
                finally
                {
                    sw.Stop();
                    result.Duration = sw.Elapsed;

                    foreach (var tempFile in tempFiles)
                    {
                        try
                        {
                            if (File.Exists(tempFile))
                            {
                                File.Delete(tempFile);
                            }
                        }
                        catch
                        {
                        }
                    }

                    try
                    {
                        if (!string.IsNullOrWhiteSpace(tempFolder) && Directory.Exists(tempFolder))
                        {
                            Directory.Delete(tempFolder, true);
                        }
                    }
                    catch
                    {
                    }
                }
            }, cancellationToken);
        }

        private static void AppendPageFromImage(
            MagickImage originalImage,
            string sourcePath,
            int sourcePageIndex,
            IronTesseract ocr,
            PdfADocument pdf,
            Document document,
            PdfFont overlayFont,
            string tempFolder,
            List<string> tempFiles,
            CancellationToken cancellationToken)
        {
            var visiblePath = Path.Combine(
                tempFolder,
                Path.GetFileNameWithoutExtension(sourcePath) + "_p" + sourcePageIndex.ToString("0000") + "_visible.png");

            var softOcrPath = Path.Combine(
                tempFolder,
                Path.GetFileNameWithoutExtension(sourcePath) + "_p" + sourcePageIndex.ToString("0000") + "_soft.png");

            var hardOcrPath = Path.Combine(
                tempFolder,
                Path.GetFileNameWithoutExtension(sourcePath) + "_p" + sourcePageIndex.ToString("0000") + "_hard.png");

            int width;
            int height;
            double dpiX;
            double dpiY;

            using (var image = (MagickImage)originalImage.Clone())
            {
                image.AutoOrient();
                image.Strip();

                width = (int)image.Width;
                height = (int)image.Height;

                dpiX = GetSafeDpi(image.Density != null ? image.Density.X : 0);
                dpiY = GetSafeDpi(image.Density != null ? image.Density.Y : 0);

                image.Format = MagickFormat.Png;
                image.Write(visiblePath);
            }

            tempFiles.Add(visiblePath);

            using (var soft = (MagickImage)originalImage.Clone())
            {
                ApplySoftOcrPreprocessing(soft);
                soft.Format = MagickFormat.Png;
                soft.Write(softOcrPath);
            }

            tempFiles.Add(softOcrPath);

            using (var hard = (MagickImage)originalImage.Clone())
            {
                ApplyHardOcrPreprocessing(hard);
                hard.Format = MagickFormat.Png;
                hard.Write(hardOcrPath);
            }

            tempFiles.Add(hardOcrPath);

            var softResult = ocr.Read(new OcrImageInput(softOcrPath));
            var hardResult = ocr.Read(new OcrImageInput(hardOcrPath));

            var mergedLines = MergeLines(softResult, hardResult);
            if (mergedLines.Count == 0)
            {
                mergedLines = ExtractLines(softResult);
            }

            float pageWidth = PixelsToPoints(width, (float)dpiX);
            float pageHeight = PixelsToPoints(height, (float)dpiY);

            var pageSize = new PageSize(pageWidth, pageHeight);
            var page = pdf.AddNewPage(pageSize);

            var imageData = ImageDataFactory.Create(visiblePath);
            var imageElement = new Image(imageData);
            imageElement.ScaleAbsolute(pageWidth, pageHeight);
            imageElement.SetFixedPosition(pdf.GetNumberOfPages(), 0, 0);
            document.Add(imageElement);

            if (mergedLines.Count == 0)
            {
                return;
            }

            var pagePixelWidth = mergedLines.Max(x => x.Right);
            var pagePixelHeight = mergedLines.Max(x => x.Bottom);

            if (pagePixelWidth <= 0 || pagePixelHeight <= 0)
            {
                pagePixelWidth = width;
                pagePixelHeight = height;
            }

            var pdfCanvas = new PdfCanvas(page);

            float scaleX = pageWidth / pagePixelWidth;
            float scaleY = pageHeight / pagePixelHeight;

            foreach (var line in mergedLines)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (string.IsNullOrWhiteSpace(line.Text))
                {
                    continue;
                }

                float x = line.X * scaleX;
                float yTop = line.Y * scaleY;
                float w = line.Width * scaleX;
                float h = line.Height * scaleY;

                if (w <= 0.5f || h <= 0.5f)
                {
                    continue;
                }

                float y = pageHeight - (yTop + h);
                float fontSize = Math.Max(6f, h * 0.82f);

                float textWidth = overlayFont.GetWidth(line.Text, fontSize);
                float horizontalScaling = 100f;

                if (textWidth > 0.01f)
                {
                    horizontalScaling = (w / textWidth) * 100f;
                    if (horizontalScaling < 50f) horizontalScaling = 50f;
                    if (horizontalScaling > 220f) horizontalScaling = 220f;
                }

                pdfCanvas.BeginText();
                pdfCanvas.SetFontAndSize(overlayFont, fontSize);
                pdfCanvas.SetTextRenderingMode(PdfCanvasConstants.TextRenderingMode.INVISIBLE);
                pdfCanvas.SetHorizontalScaling(horizontalScaling);
                pdfCanvas.MoveText(x, y + (h * 0.10f));
                pdfCanvas.ShowText(line.Text);
                pdfCanvas.EndText();
            }
        }

        private static void ApplySoftOcrPreprocessing(MagickImage image)
        {
            image.AutoOrient();
            image.Strip();
            image.ColorType = ColorType.Grayscale;

            try
            {
                image.ContrastStretch(new Percentage(0.5));
            }
            catch
            {
            }

            try
            {
                image.Normalize();
            }
            catch
            {
            }

            try
            {
                image.Sharpen(0, 0.8);
            }
            catch
            {
            }
        }

        private static void ApplyHardOcrPreprocessing(MagickImage image)
        {
            image.AutoOrient();
            image.Strip();
            image.ColorType = ColorType.Grayscale;

            try
            {
                image.ContrastStretch(new Percentage(0.5));
            }
            catch
            {
            }

            try
            {
                image.Normalize();
            }
            catch
            {
            }

            try
            {
                image.Sharpen(0, 1.0);
            }
            catch
            {
            }

            try
            {
                image.Despeckle();
            }
            catch
            {
            }

            try
            {
                image.Threshold(new Percentage(60));
            }
            catch
            {
            }
        }

        private static List<OcrLineInfo> MergeLines(OcrResult softResult, OcrResult hardResult)
        {
            var primary = ExtractLines(softResult);
            var secondary = ExtractLines(hardResult);

            if (primary.Count == 0 && secondary.Count == 0)
            {
                return new List<OcrLineInfo>();
            }

            if (primary.Count == 0)
            {
                return secondary;
            }

            if (secondary.Count == 0)
            {
                return primary;
            }

            var merged = new List<OcrLineInfo>(primary);

            foreach (var candidate in secondary)
            {
                var bestIndex = -1;
                double bestOverlap = 0;

                for (int i = 0; i < merged.Count; i++)
                {
                    var overlap = GetOverlapRatio(merged[i], candidate);
                    if (overlap > bestOverlap)
                    {
                        bestOverlap = overlap;
                        bestIndex = i;
                    }
                }

                if (bestIndex < 0 || bestOverlap < 0.30)
                {
                    merged.Add(candidate);
                    continue;
                }

                var existing = merged[bestIndex];

                if (IsBetterLine(candidate, existing))
                {
                    merged[bestIndex] = candidate;
                }
            }

            return merged
                .OrderBy(x => x.Y)
                .ThenBy(x => x.X)
                .ToList();
        }

        private static bool IsBetterLine(OcrLineInfo candidate, OcrLineInfo existing)
        {
            var candidateScore = ScoreLine(candidate);
            var existingScore = ScoreLine(existing);
            return candidateScore > existingScore;
        }

        private static double ScoreLine(OcrLineInfo line)
        {
            if (line == null || string.IsNullOrWhiteSpace(line.Text))
            {
                return 0;
            }

            var text = line.Text.Trim();

            double score = text.Length;
            score += text.Count(char.IsLetterOrDigit) * 0.5;
            score += text.Count(c => c == '.' || c == ',' || c == ':' || c == ';' || c == '-' || c == '/' || c == '@') * 0.2;
            score -= text.Count(c => c == '?' || c == '|' || c == '_' || c == '~') * 1.2;

            return score;
        }

        private static double GetOverlapRatio(OcrLineInfo a, OcrLineInfo b)
        {
            float x1 = Math.Max(a.X, b.X);
            float y1 = Math.Max(a.Y, b.Y);
            float x2 = Math.Min(a.Right, b.Right);
            float y2 = Math.Min(a.Bottom, b.Bottom);

            if (x2 <= x1 || y2 <= y1)
            {
                return 0;
            }

            float intersection = (x2 - x1) * (y2 - y1);
            float areaA = a.Width * a.Height;
            float areaB = b.Width * b.Height;

            if (areaA <= 0 || areaB <= 0)
            {
                return 0;
            }

            var minArea = Math.Min(areaA, areaB);
            return intersection / minArea;
        }

        private static List<OcrLineInfo> ExtractLines(OcrResult result)
        {
            var lines = new List<OcrLineInfo>();

            if (result == null || result.Pages == null || result.Pages.Count == 0)
            {
                return lines;
            }

            foreach (var page in result.Pages)
            {
                if (page == null || page.Lines == null)
                {
                    continue;
                }

                foreach (var line in page.Lines)
                {
                    if (line == null)
                    {
                        continue;
                    }

                    var text = NormalizeOcrText(line.Text);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        continue;
                    }

                    lines.Add(new OcrLineInfo
                    {
                        Text = text,
                        X = line.X,
                        Y = line.Y,
                        Width = line.Width,
                        Height = line.Height
                    });
                }
            }

            return lines;
        }

        private static void ConfigureLanguage(IronTesseract ocr, AppSettings settings)
        {
            var lang = ((settings != null ? settings.Languages : string.Empty) ?? string.Empty)
                .Trim()
                .ToLowerInvariant();

            if (lang == "ell" || lang == "greek")
            {
                ocr.Language = OcrLanguage.GreekBest;
                return;
            }

            if (lang == "eng" || lang == "english")
            {
                ocr.Language = OcrLanguage.EnglishBest;
                return;
            }

            if (lang == "ell+eng" || lang == "eng+ell" ||
                lang == "greek+eng" || lang == "eng+greek" ||
                lang == "greek+english" || lang == "english+greek")
            {
                // Για mixed content βάζουμε αγγλικά primary.
                ocr.Language = OcrLanguage.EnglishBest;
                ocr.AddSecondaryLanguage(OcrLanguage.GreekBest);
                return;
            }

            // Default fallback για mixed περιεχόμενο
            ocr.Language = OcrLanguage.EnglishBest;
            ocr.AddSecondaryLanguage(OcrLanguage.GreekBest);
        }

        private static void ConfigureEngine(IronTesseract ocr)
        {
            ocr.Configuration.PageSegmentationMode = TesseractPageSegmentationMode.Auto;
            ocr.Configuration.ReadBarCodes = false;
            ocr.Configuration.RenderSearchablePdf = false;
            ocr.Configuration.RenderHocr = false;
        }

        private static string NormalizeOcrText(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            var normalized = text
                .Replace("\r", " ")
                .Replace("\n", " ")
                .Replace("\t", " ")
                .Trim();

            while (normalized.Contains("  "))
            {
                normalized = normalized.Replace("  ", " ");
            }

            return normalized;
        }

        private static float PixelsToPoints(int pixels, float dpi)
        {
            return (pixels * 72f) / dpi;
        }

        private static double GetSafeDpi(double dpi)
        {
            if (dpi < 30 || dpi > 1200)
            {
                return 96d;
            }

            return dpi;
        }

        private static string ResolveOverlayFontPath(AppSettings settings)
        {
            if (settings != null &&
                !string.IsNullOrWhiteSpace(settings.OcrOverlayFontPath) &&
                File.Exists(settings.OcrOverlayFontPath))
            {
                return settings.OcrOverlayFontPath;
            }

            var candidates = new[]
            {
                @"C:\Windows\Fonts\arial.ttf",
                @"C:\Windows\Fonts\calibri.ttf",
                @"C:\Windows\Fonts\tahoma.ttf",
                @"C:\Windows\Fonts\verdana.ttf",
                @"C:\Windows\Fonts\times.ttf"
            };

            return candidates.FirstOrDefault(File.Exists) ?? string.Empty;
        }

        private sealed class OcrLineInfo
        {
            public string Text { get; set; }
            public float X { get; set; }
            public float Y { get; set; }
            public float Width { get; set; }
            public float Height { get; set; }

            public float Right
            {
                get { return X + Width; }
            }

            public float Bottom
            {
                get { return Y + Height; }
            }
        }
    }
}