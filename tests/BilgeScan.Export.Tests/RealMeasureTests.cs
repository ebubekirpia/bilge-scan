using System.Diagnostics;
using System.Globalization;
using System.Text;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Ocr;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.Export.Tests;

/// <summary>
/// YALNIZCA proje sahibinin yerel makinesinde, kendi taramaları üzerinde ölçüm (BILGESCAN_MEASURE_DIR ayarlıyken).
/// Çıktıya yalnızca sayılar yazılır: boyut, süre, sayfa/sözcük sayısı, bellek; dosya adı, içerik veya metin ASLA yazılmaz
/// (D-065). Ayarlı değilse atlanır; bulutta çalışmaz.
/// Local-only measurement on the owner's own scans; writes numbers only, never names, content or text.
/// </summary>
public class RealMeasureTests
{
    [Fact]
    public async Task Measure_profiles_and_ocr_on_a_local_folder()
    {
        var dir = Environment.GetEnvironmentVariable("BILGESCAN_MEASURE_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir), "BILGESCAN_MEASURE_DIR ayarlı değil");
        var outPath = Environment.GetEnvironmentVariable("BILGESCAN_MEASURE_OUT") ?? Path.Combine(Path.GetTempPath(), "bilgescan-olcum.txt");
        var ct = TestContext.Current.CancellationToken;
        var files = Directory.EnumerateFiles(dir!)
            .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal).ToList();
        var work = TestPages.NewDir("olcum");
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"sayfa-sayisi={files.Count}");
        var recognizer = TesseractLocator.TryCreate(TestPages.Context, Path.Combine(work, "ocr"));
        var exporter = new Naps2DocumentExporter(TestPages.Context, Path.Combine(work, "w"), recognizer);
        var pages = new List<ExportPage>();
        foreach (var file in files)
        {
            using var image = TestPages.Context.Load(file);
            var dpi = image.HorizontalResolution > 1 ? image.HorizontalResolution : 300;
            pages.Add(new ExportPage(file, image.Width, image.Height, dpi, 0, null));
        }

        var sourceBytes = files.Sum(f => new FileInfo(f).Length);
        sb.AppendLine(CultureInfo.InvariantCulture, $"kaynak-bayt={sourceBytes}");
        foreach (var profile in new[] { PdfQualityProfile.Small, PdfQualityProfile.Balanced, PdfQualityProfile.High })
        {
            var sw = Stopwatch.StartNew();
            var target = Path.Combine(work, profile + ".pdf");
            var result = await exporter.ExportPdfAsync(pages, target, new PdfExportOptions(profile), null, ct);
            sw.Stop();
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"profil={profile} pdf-bayt={result.OutputBytes} azalma-yuzde={result.ReductionPercent} sure-ms={sw.ElapsedMilliseconds}");
        }

        if (recognizer?.Availability.Supports(OcrLanguage.TurkishEnglish) == true)
        {
            // Okunabilirlik göstergesi: her kalite profilinde OCR'nin bulduğu sözcük sayısı (metin yazılmaz)
            // Readability proxy: word count OCR finds per quality profile (text itself is never written)
            foreach (var profile in new[] { PdfQualityProfile.Small, PdfQualityProfile.Balanced, PdfQualityProfile.High })
            {
                var sw = Stopwatch.StartNew();
                var target = Path.Combine(work, profile + "-ocr.pdf");
                var result = await exporter.ExportPdfAsync(pages, target, new PdfExportOptions(profile, new OcrOptions()), null, ct);
                sw.Stop();
                var words = PdfTextReader.Read(target).Sum(p => p.Count);
                sb.AppendLine(CultureInfo.InvariantCulture,
                    $"ocr-profil={profile} pdf-bayt={result.OutputBytes} ocr-sayfa={result.OcrPages} ocr-basarisiz={result.OcrFailedPages} sozcuk-parcasi={words} sure-ms={sw.ElapsedMilliseconds} sayfa-basina-ms={sw.ElapsedMilliseconds / Math.Max(1, files.Count)}");
            }
        }
        else
        {
            sb.AppendLine("ocr=YOK (Tesseract veya dil verisi bulunamadi)");
        }

        using var process = Process.GetCurrentProcess();
        sb.AppendLine(CultureInfo.InvariantCulture, $"tepe-bellek-MB={process.PeakWorkingSet64 / 1048576}");
        File.WriteAllText(outPath, sb.ToString());
        Directory.Delete(work, recursive: true);
    }

    /// <summary>
    /// Gerçek sayfaların uygulamanın kendi "siyah-beyaz" iyileştirmesiyle 1 bit sayfaya çevrilip PDF'e yazılması:
    /// boyut (PNG ve PDF), G4 kullanımı, OCR sözcük sayısı. Yalnızca sayılar. (Tarayıcının kendi S/B modu değildir.)
    /// Real pages converted to 1-bit with the app's own enhancement, then written to PDF; numbers only.
    /// </summary>
    [Fact]
    public async Task Measure_black_white_pdf_on_a_local_folder()
    {
        var dir = Environment.GetEnvironmentVariable("BILGESCAN_MEASURE_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir), "BILGESCAN_MEASURE_DIR ayarlı değil");
        var outPath = (Environment.GetEnvironmentVariable("BILGESCAN_MEASURE_OUT") ?? Path.Combine(Path.GetTempPath(), "bilgescan-olcum.txt")) + ".bw";
        var ct = TestContext.Current.CancellationToken;
        var files = Directory.EnumerateFiles(dir!)
            .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal).ToList();
        var work = TestPages.NewDir("olcum-bw");
        var sb = new StringBuilder();
        var recognizer = TesseractLocator.TryCreate(TestPages.Context, Path.Combine(work, "ocr"));
        var exporter = new Naps2DocumentExporter(TestPages.Context, Path.Combine(work, "w"), recognizer);
        var enhancer = new Naps2ImageEnhancer(TestPages.Context, new SessionPageStore(Path.Combine(work, "oturum")));
        var pages = new List<ExportPage>();
        long pngBytes = 0;
        foreach (var file in files)
        {
            using var image = TestPages.Context.Load(file);
            var dpi = image.HorizontalResolution > 1 ? image.HorizontalResolution : 300;
            var bw = await enhancer.EnhanceAsync(file, dpi, new EnhanceOptions(Mode: EnhanceColorMode.BlackWhite), ct);
            pngBytes += new FileInfo(bw.Path).Length;
            pages.Add(new ExportPage(bw.Path, bw.Width, bw.Height, dpi, 0, null));
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"sayfa-sayisi={pages.Count} bw-png-bayt={pngBytes}");
        var target = Path.Combine(work, "bw.pdf");
        var result = await exporter.ExportPdfAsync(pages, target, new PdfExportOptions(PdfQualityProfile.Balanced), null, ct);
        var filters = PdfInspector.Read(target).SelectMany(p => p.Images).Select(i => i.Filter).Distinct().ToList();
        sb.AppendLine(CultureInfo.InvariantCulture,
            $"bw-pdf-bayt={result.OutputBytes} png-ye-gore-azalma-yuzde={result.ReductionPercent} filtre={string.Join(',', filters)} bit={PdfInspector.Read(target)[0].Images[0].BitsPerComponent}");
        if (recognizer?.Availability.Supports(OcrLanguage.TurkishEnglish) == true)
        {
            var ocrTarget = Path.Combine(work, "bw-ocr.pdf");
            var ocr = await exporter.ExportPdfAsync(pages, ocrTarget, new PdfExportOptions(PdfQualityProfile.Balanced, new OcrOptions()), null, ct);
            var words = PdfTextReader.Read(ocrTarget).Sum(p => p.Count);
            sb.AppendLine(CultureInfo.InvariantCulture, $"bw-ocr-pdf-bayt={ocr.OutputBytes} ocr-sayfa={ocr.OcrPages} sozcuk-parcasi={words}");
        }

        File.WriteAllText(outPath, sb.ToString());
        Directory.Delete(work, recursive: true);
    }
}
