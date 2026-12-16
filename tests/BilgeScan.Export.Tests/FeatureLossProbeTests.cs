using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.Export.Tests;

/// <summary>R2 sonda: içe aktarılan özellikli PDF'in iki yazma yolundaki çıktısı (yalnızca BILGESCAN_PROBE_PDF/OUT ayarlıyken).</summary>
public class FeatureLossProbeTests
{
    [Fact]
    public async Task Probe_imported_features_in_both_writers()
    {
        var src = Environment.GetEnvironmentVariable("BILGESCAN_PROBE_PDF");
        var outDir = Environment.GetEnvironmentVariable("BILGESCAN_PROBE_OUT");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(src) && !string.IsNullOrWhiteSpace(outDir), "probe ayarlı değil");
        var dir = TestPages.NewDir("probe");
        var store = new SessionPageStore(Path.Combine(dir, "store"));
        var importer = new Naps2DocumentImporter(TestPages.Context, store);
        var pages = new List<ImportedPage>();
        await foreach (var p in importer.ImportAsync(src!, null, CancellationToken.None))
        {
            pages.Add(p);
        }

        var export = pages.Select(p => new ExportPage(p.ImagePath, p.PixelWidth, p.PixelHeight, p.Dpi, 0, p.VectorPdfPath)).ToList();
        Directory.CreateDirectory(outDir!);
        foreach (var stream in new[] { true, false })
        {
            var exporter = new Naps2DocumentExporter(TestPages.Context, Path.Combine(dir, stream ? "ws" : "wn")) { StreamVectorPages = stream };
            await exporter.ExportPdfAsync(export, Path.Combine(outDir!, stream ? "stream.pdf" : "naps2.pdf"),
                new PdfExportOptions(BilgeScan.Core.Documents.PdfProfiles.Default, null), null, CancellationToken.None);
        }

        for (var i = 0; i < pages.Count; i++)
        {
            File.Copy(pages[i].VectorPdfPath!, Path.Combine(outDir!, $"page{i + 1}.pdf"), true);
        }
    }
}
