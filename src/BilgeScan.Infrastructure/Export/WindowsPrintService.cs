using System.Drawing;
using System.Drawing.Printing;
using System.Runtime.Versioning;
using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// Windows'un standart yazdırma altyapısı (System.Drawing.Printing → yazdırma kuyruğu). Her sayfa yönüne göre dikey
/// veya yatay basılır ve kenar boşluklarına orantılı sığdırılır; sayfalar tek tek açılır. Durum penceresi gösterilmez.
/// Standard Windows printing; per-page orientation, proportional fit, pages loaded one at a time.
/// </summary>
[SupportedOSPlatform("windows7.0")]
public sealed class WindowsPrintService : IPrintService
{
    public IReadOnlyList<string> GetPrinters() => PrinterSettings.InstalledPrinters.Cast<string>().ToList();

    public string? DefaultPrinter
    {
        get
        {
            var settings = new PrinterSettings();
            return settings.IsValid ? settings.PrinterName : null;
        }
    }

    public Task PrintAsync(IReadOnlyList<ExportPage> pages, string printerName, string documentName,
        CancellationToken cancellationToken) =>
        Task.Run(() => Print(pages, printerName, documentName, printToFile: null, cancellationToken), cancellationToken);

    /// <summary>
    /// Yalnızca testler: sanal yazıcıya (ör. "Microsoft Print to PDF") dosyaya yazdırır; fiziksel çıktı yoktur.
    /// Tests only: prints to a virtual printer's file output.
    /// </summary>
    internal static void PrintToFile(IReadOnlyList<ExportPage> pages, string printerName, string outputPath) =>
        Print(pages, printerName, "Bilge Scan test", outputPath, CancellationToken.None);

    private static void Print(IReadOnlyList<ExportPage> pages, string printerName, string documentName,
        string? printToFile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pages);
        using var document = new PrintDocument();
        document.PrinterSettings.PrinterName = printerName;
        if (!document.PrinterSettings.IsValid)
        {
            throw new InvalidOperationException("Yazıcı bulunamadı / printer not found: " + printerName);
        }

        if (printToFile is not null)
        {
            document.PrinterSettings.PrintToFile = true;
            document.PrinterSettings.PrintFileName = printToFile;
        }

        document.DocumentName = documentName;
        document.PrintController = new StandardPrintController();
        var index = 0;
        document.QueryPageSettings += (_, e) =>
        {
            var page = pages[index];
            var quarter = page.Rotation % 180 != 0;
            var landscape = (quarter ? page.PixelHeight : page.PixelWidth) > (quarter ? page.PixelWidth : page.PixelHeight);
            e.PageSettings.Landscape = landscape;
        };
        document.PrintPage += (_, e) =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                e.Cancel = true;
                return;
            }

            var page = pages[index];
            using (var image = Image.FromFile(page.ImagePath))
            {
                image.RotateFlip((((page.Rotation % 360) + 360) % 360) switch
                {
                    90 => RotateFlipType.Rotate90FlipNone,
                    180 => RotateFlipType.Rotate180FlipNone,
                    270 => RotateFlipType.Rotate270FlipNone,
                    _ => RotateFlipType.RotateNoneFlipNone,
                });
                var bounds = e.MarginBounds;
                var fit = PrintLayout.Fit(image.Width, image.Height, bounds.Width, bounds.Height);
                e.Graphics!.DrawImage(image, (float)(bounds.X + fit.X), (float)(bounds.Y + fit.Y), (float)fit.Width,
                    (float)fit.Height);
            }

            index++;
            e.HasMorePages = index < pages.Count;
        };
        document.Print();
    }
}

/// <summary>Sayfayı alana orantılı sığdırma (ortalı) / proportional, centred fit.</summary>
public static class PrintLayout
{
    public static (double X, double Y, double Width, double Height) Fit(double imageWidth, double imageHeight,
        double areaWidth, double areaHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0 || areaWidth <= 0 || areaHeight <= 0)
        {
            return (0, 0, 0, 0);
        }

        var scale = Math.Min(areaWidth / imageWidth, areaHeight / imageHeight);
        var width = imageWidth * scale;
        var height = imageHeight * scale;
        return ((areaWidth - width) / 2, (areaHeight - height) / 2, width, height);
    }
}
