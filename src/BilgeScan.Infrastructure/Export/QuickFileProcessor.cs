using System.Text;
using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Export;

public enum QuickOperation
{
    Pdf, Jpeg, Png, Tiff, RotateLeft, RotateRight, Compress, MergePdf, SplitPdf, CombineImage, CombinePdf, Ocr, Rotate180
}

public sealed class QuickFileProcessor(IDocumentImporter importer, IDocumentExporter exporter, ITextRecognizer? recognizer)
{
    public static IReadOnlyList<string> Extensions { get; } = [".pdf", ".jpg", ".jpeg", ".jfif", ".png", ".tif", ".tiff", ".webp", ".heic", ".heif"];
    public static bool Supported(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    private static bool Pdf(string path) => Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

    public static bool CanRun(QuickOperation op, IReadOnlyList<string> paths) =>
        paths.Count > 0 && paths.All(Supported) && (op switch
        {
            QuickOperation.MergePdf => paths.Count >= 2,
            QuickOperation.SplitPdf => paths.Count == 1 && Pdf(paths[0]),
            QuickOperation.CombineImage or QuickOperation.CombinePdf => paths.Count == 2 && paths.All(p => !Pdf(p)),
            _ => true
        });

    public async Task<IReadOnlyList<string>> RunAsync(QuickOperation op, IReadOnlyList<string> paths,
        bool horizontal, CancellationToken token)
    {
        if (!CanRun(op, paths)) throw new ArgumentException("Invalid selection.");
        var pending = new List<(string Temp, string Target)>();
        var stages = new List<string>();
        try
        {
            var inputs = new List<(string Path, IReadOnlyList<ExportPage> Pages)>();
            foreach (var path in paths.Select(Path.GetFullPath))
            {
                token.ThrowIfCancellationRequested();
                if (Pdf(path) && (op is QuickOperation.Pdf or QuickOperation.MergePdf or QuickOperation.SplitPdf
                    or QuickOperation.RotateLeft or QuickOperation.RotateRight or QuickOperation.Rotate180 or QuickOperation.Compress)
                    && importer.InspectFeatures(path) != PdfFeatureLoss.None)
                    throw new InvalidOperationException("PDF_FEATURES");
                var pages = new List<ExportPage>();
                await foreach (var p in importer.ImportAsync(path, null, token).ConfigureAwait(false))
                    pages.Add(new ExportPage(p.ImagePath, p.PixelWidth, p.PixelHeight, p.Dpi, 0, p.VectorPdfPath));
                if (pages.Count == 0) throw new ImportFailedException(ImportErrorKind.Corrupt);
                inputs.Add((path, pages));
            }

            async Task Output(string source, IReadOnlyList<ExportPage> pages)
            {
                token.ThrowIfCancellationRequested();
                var firstOutput = pending.Count;
                var folder = Path.GetDirectoryName(source)!;
                var stage = Path.Combine(folder, ".bilgescan-quick-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                stages.Add(stage);
                var stem = Path.GetFileNameWithoutExtension(source);
                var suffix = op switch
                {
                    QuickOperation.MergePdf => "-merged", QuickOperation.SplitPdf => "-page",
                    QuickOperation.CombineImage or QuickOperation.CombinePdf => "-combined",
                    QuickOperation.RotateLeft or QuickOperation.RotateRight or QuickOperation.Rotate180 => "-rotated",
                    QuickOperation.Compress => "-small", _ => ""
                };
                var rotate = op is QuickOperation.RotateLeft or QuickOperation.RotateRight or QuickOperation.Rotate180;
                if (rotate) pages = pages.Select(p => p with { Rotation = op == QuickOperation.RotateLeft ? 270 : op == QuickOperation.Rotate180 ? 180 : 90 }).ToArray();
                var sourceExt = Path.GetExtension(source).ToLowerInvariant();
                var format = op switch
                {
                    QuickOperation.Jpeg or QuickOperation.Compress => ImageExportFormat.Jpeg,
                    QuickOperation.Tiff => ImageExportFormat.Tiff,
                    QuickOperation.RotateLeft or QuickOperation.RotateRight or QuickOperation.Rotate180 when sourceExt is ".jpg" or ".jpeg" or ".jfif" => ImageExportFormat.Jpeg,
                    QuickOperation.RotateLeft or QuickOperation.RotateRight or QuickOperation.Rotate180 when sourceExt is ".tif" or ".tiff" => ImageExportFormat.Tiff,
                    _ => ImageExportFormat.Png
                };
                string Target(string ext) => Path.Combine(stage, stem + suffix + ext);
                void Add(string file) => pending.Add((file, Path.Combine(folder, Path.GetFileName(file))));
                if (op is QuickOperation.CombineImage or QuickOperation.CombinePdf)
                {
                    if (pages.Count != 2) throw new InvalidOperationException("TWO_IMAGES");
                    var target = Target(op == QuickOperation.CombinePdf ? ".pdf" : ".png");
                    await exporter.ExportCombinedImagesAsync(pages, target, horizontal, token).ConfigureAwait(false);
                    Add(target);
                }
                else if (op == QuickOperation.SplitPdf)
                {
                    var names = ExportFileNames.ForSplitPdf(Target(".pdf"), pages.Count);
                    for (var i = 0; i < pages.Count; i++)
                    {
                        await exporter.ExportPdfAsync([pages[i]], names[i], null, token).ConfigureAwait(false);
                        Add(names[i]);
                    }
                }
                else if ((op is QuickOperation.Pdf or QuickOperation.MergePdf) || ((rotate || op == QuickOperation.Compress) && Pdf(source)))
                {
                    var target = Target(".pdf");
                    var profile = op == QuickOperation.Compress ? PdfQualityProfile.Small : PdfQualityProfile.High;
                    await exporter.ExportPdfAsync(pages, target, new PdfExportOptions(profile), null, token).ConfigureAwait(false);
                    Add(target);
                }
                else if (op == QuickOperation.Ocr)
                {
                    if (recognizer is null || !recognizer.Availability.AnyLanguage)
                        throw new ExportFailedException(ExportErrorKind.OcrUnavailable);
                    var lang = recognizer.Availability.Supports(OcrLanguage.TurkishEnglish) ? OcrLanguage.TurkishEnglish :
                        recognizer.Availability.Turkish ? OcrLanguage.Turkish : OcrLanguage.English;
                    var text = new List<string>();
                    foreach (var page in pages)
                    {
                        var result = await recognizer.RecognizeAsync(page.ImagePath, page.Rotation, new OcrOptions(lang), token).ConfigureAwait(false)
                            ?? throw new ExportFailedException(ExportErrorKind.Unknown);
                        text.Add(OcrTextFormatter.ToText(result));
                    }
                    var target = Target(".txt");
                    await File.WriteAllTextAsync(target, string.Join(Environment.NewLine + Environment.NewLine, text), new UTF8Encoding(true), token).ConfigureAwait(false);
                    Add(target);
                }
                else
                {
                    var target = Target(ExportFileNames.Extension(format));
                    var quality = op == QuickOperation.Compress ? 75 : sourceExt == ".jfif" ? 85 : 92;
                    foreach (var output in await exporter.ExportImagesAsync(pages, target, format, quality, null, token).ConfigureAwait(false)) Add(output);
                }

                // Do not label a larger output as compressed.
                if (op == QuickOperation.Compress && pending.Skip(firstOutput).Sum(p => new FileInfo(p.Temp).Length) >= new FileInfo(source).Length)
                    pending.RemoveRange(firstOutput, pending.Count - firstOutput);
            }

            if (op is QuickOperation.MergePdf or QuickOperation.CombineImage or QuickOperation.CombinePdf)
                await Output(inputs[0].Path, inputs.SelectMany(x => x.Pages).ToArray()).ConfigureAwait(false);
            else
                foreach (var input in inputs) await Output(input.Path, input.Pages).ConfigureAwait(false);

            token.ThrowIfCancellationRequested();
            var committed = new List<string>();
            foreach (var (temp, target) in pending)
            {
                var candidate = target;
                var dir = Path.GetDirectoryName(target)!;
                var name = Path.GetFileNameWithoutExtension(target);
                var ext = Path.GetExtension(target);
                for (var n = 1; ; n++)
                {
                    try { File.Move(temp, candidate, overwrite: false); committed.Add(candidate); break; }
                    catch (IOException) when (File.Exists(candidate) || Directory.Exists(candidate))
                    { candidate = Path.Combine(dir, $"{name} ({n}){ext}"); }
                }
            }
            return committed;
        }
        finally
        {
            foreach (var stage in stages)
            {
                // Windows can briefly retain a directory handle after a verified output is moved.
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    try { if (Directory.Exists(stage)) Directory.Delete(stage, true); break; }
                    catch (IOException) when (attempt < 2) { await Task.Delay(80, CancellationToken.None).ConfigureAwait(false); }
                    catch (IOException) { break; }
                    catch (UnauthorizedAccessException) { break; }
                }
            }
        }
    }
}
