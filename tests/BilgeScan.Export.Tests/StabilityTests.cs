using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.Export.Tests;

/// <summary>P006 kararlılık: bellek yetmeyen belge çökmeden, hedefe dokunmadan açık hatayla reddedilir (OI-30).</summary>
public class StabilityTests
{
    [Fact]
    public async Task A_document_on_the_naps2_fallback_that_would_not_fit_in_memory_is_refused_up_front_and_the_target_is_untouched()
    {
        var dir = TestPages.NewDir("bellek");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 200, 300, 150);
        var onePage = Path.Combine(dir, "bir.pdf");
        await new Naps2DocumentExporter(TestPages.Context, Path.Combine(dir, "w"))
            .ExportPdfAsync([new ExportPage(jpg, 200, 300, 150, 0, null)], onePage, null, TestContext.Current.CancellationToken);

        var target = Path.Combine(dir, "hedef.pdf");
        File.WriteAllText(target, "ESKİ");
        var tiny = new Naps2DocumentExporter(TestPages.Context, Path.Combine(dir, "w2")) { AvailableMemory = () => 1000 };
        // Akışlı yolun kopyalayamayacağı (şifreli işaretli) vektör kaynak: NAPS2 yoluna düşer ve bellek koruması çalışır
        var unreadable = VectorStreamingTests.Encrypted(dir, VectorStreamingTests.TextPdf(Path.Combine(dir, "v.pdf"), "A"));
        var pages = new List<ExportPage> { new(jpg, 200, 300, 150, 0, unreadable), new(jpg, 200, 300, 150, 0, null) };

        var ex = await Assert.ThrowsAsync<ExportFailedException>(() =>
            tiny.ExportPdfAsync(pages, target, null, TestContext.Current.CancellationToken));

        Assert.Equal(ExportErrorKind.OutOfMemory, ex.Kind);
        Assert.Equal("ESKİ", File.ReadAllText(target));
        Assert.DoesNotContain(Directory.GetFiles(dir, "*", SearchOption.AllDirectories), f => f.EndsWith(".yaziliyor", StringComparison.Ordinal) || f.Contains(".tmp", StringComparison.Ordinal));
    }

#pragma warning disable CA2201 // Eşleme testi için çalışma zamanı istisnası gerekir
    [Fact]
    public void A_real_out_of_memory_error_maps_to_the_clear_kind()
    {
        Assert.Equal(ExportErrorKind.OutOfMemory, SafeFileWriter.Map(new OutOfMemoryException()).Kind);
    }
}
