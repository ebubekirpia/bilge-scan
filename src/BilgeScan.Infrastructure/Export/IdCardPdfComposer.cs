using BilgeScan.Core.Documents;
using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;

namespace BilgeScan.Infrastructure.Export;

/// <summary>Two explicit raster pages on a separate A4 sheet; no source mutation or overwrite.</summary>
internal static class IdCardPdfComposer
{
    internal const double PageWidth = 210 * 72.0 / 25.4;
    internal const double PageHeight = 297 * 72.0 / 25.4;
    private const double Margin = 36;

    internal static (double Width, double Height) Fit(int width, int height, double dpi, int rotation, bool sideBySide = false)
    {
        if (width <= 0 || height <= 0 || !double.IsFinite(dpi) || dpi <= 0
            || rotation is not (0 or 90 or 180 or 270))
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        var sideways = rotation is 90 or 270;
        var scale = Math.Min(72 / dpi, Math.Min(
            (PageWidth / (sideBySide ? 2 : 1) - 2 * Margin) / (sideways ? height : width),
            (PageHeight / (sideBySide ? 1 : 2) - 2 * Margin) / (sideways ? width : height)));
        return (width * scale, height * scale);
    }

    public static async Task WriteAsync(IReadOnlyList<ExportPage> pages, string target, IDocumentExporter exporter,
        string workRoot, CancellationToken cancellationToken, bool sideBySide = false)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(exporter);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        if (pages.Count != 2 || pages.Any(p => p.VectorPdfPath is not null)
            || !string.Equals(Path.GetExtension(target), ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (File.Exists(target))
        {
            throw new ExportFailedException(ExportErrorKind.FileInUse);
        }

        var temp = SafeFileWriter.TempPathFor(target);
        var work = Path.Combine(workRoot, "idcard-" + Guid.NewGuid().ToString("N"));
        var forms = new List<string>();
        try
        {
            Directory.CreateDirectory(work);
            // Reuse the proven raster-to-PDF pipeline; no global PdfSharp image provider.
            // Export with rotation zero; apply rotation exactly once in the final placement.
            for (var i = 0; i < pages.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = Path.Combine(work, $"side-{i}.pdf");
                forms.Add(path);
                await exporter.ExportPdfAsync([pages[i] with { Rotation = 0 }], path,
                    new PdfExportOptions(PdfQualityProfile.High), null, cancellationToken).ConfigureAwait(false);
            }

            using (var doc = new PdfDocument())
            {
                var sheet = doc.AddPage();
                sheet.Width = XUnit.FromPoint(PageWidth);
                sheet.Height = XUnit.FromPoint(PageHeight);
                using (var graphics = XGraphics.FromPdfPage(sheet))
                {
                    for (var i = 0; i < pages.Count; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var source = pages[i];
                        using var image = XPdfForm.FromFile(forms[i]);
                        var (width, height) = Fit(source.PixelWidth, source.PixelHeight, source.Dpi, source.Rotation, sideBySide);
                        var state = graphics.Save();
                        var fraction = i == 0 ? 0.25 : 0.75;
                        graphics.TranslateTransform(PageWidth * (sideBySide ? fraction : 0.5),
                            PageHeight * (sideBySide ? 0.5 : fraction));
                        graphics.RotateTransform(source.Rotation);
                        graphics.DrawImage(image, -width / 2, -height / 2, width, height);
                        graphics.Restore(state);
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                doc.Save(temp);
            }

            using (var check = PdfReader.Open(temp, PdfDocumentOpenMode.Import))
            {
                if (check.PageCount != 1 || Math.Abs(check.Pages[0].Width.Point - PageWidth) > 0.1
                    || Math.Abs(check.Pages[0].Height.Point - PageHeight) > 0.1)
                {
                    throw new ExportFailedException(ExportErrorKind.InvalidOutput);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, target, overwrite: false);
        }
        catch (Exception ex)
        {
            SafeFileWriter.TryDelete(temp);
            throw SafeFileWriter.Map(ex);
        }
        finally
        {
            foreach (var form in forms)
            {
                SafeFileWriter.TryDelete(form);
            }

            try
            {
                if (Directory.Exists(work))
                {
                    Directory.Delete(work, recursive: false);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Do not remove unexpected contents or mask the original outcome.
            }
        }
    }
}
