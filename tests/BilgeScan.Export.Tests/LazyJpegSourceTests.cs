using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.Export.Tests;

/// <summary>P007A-R1 (OI-38): PDF içe aktarmada sayfa JPEG'i belgeyi belleğe almadan, baytı baytına okunur.</summary>
public class LazyJpegSourceTests
{
    private static async Task<string> Pdf(string dir, params string[] jpegs)
    {
        var path = Path.Combine(dir, "kaynak.pdf");
        await new Naps2DocumentExporter(TestPages.Context, Path.Combine(dir, "w")).ExportPdfAsync(
            [.. jpegs.Select(j => new ExportPage(j, 1240, 1754, 150, 0))], path,
            new PdfExportOptions(PdfQualityProfile.High), null, TestContext.Current.CancellationToken);
        return path;
    }

    [Fact]
    public async Task Returns_each_pages_jpeg_byte_for_byte_and_in_order()
    {
        var dir = TestPages.NewDir("lazy");
        var a = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150, seed: 1);
        var b = TestPages.ColorJpeg(dir, "b.jpg", 1240, 1754, 150, seed: 2);
        var pdf = await Pdf(dir, a, b, a);

        using var source = PdfLazyJpegSource.TryOpen(pdf)!;
        Assert.NotNull(source);
        Assert.Equal(LazyJpegStatus.Found, source.TryGet(0, 1240, 1754, out var first));
        Assert.Equal(File.ReadAllBytes(a), first);
        Assert.Equal(LazyJpegStatus.Found, source.TryGet(1, 1240, 1754, out var second));
        Assert.Equal(File.ReadAllBytes(b), second);
        Assert.Equal(LazyJpegStatus.Found, source.TryGet(2, 1240, 1754, out var third));
        Assert.Equal(File.ReadAllBytes(a), third);
    }

    [Fact]
    public async Task A_size_mismatch_or_a_missing_page_is_no_match_not_unsupported()
    {
        var dir = TestPages.NewDir("lazy-no");
        var a = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var pdf = await Pdf(dir, a);
        using var source = PdfLazyJpegSource.TryOpen(pdf)!;

        Assert.Equal(LazyJpegStatus.NoMatch, source.TryGet(0, 100, 100, out var none));
        Assert.Null(none);
        Assert.Equal(LazyJpegStatus.NoMatch, source.TryGet(5, 1240, 1754, out _));
    }

    [Fact]
    public async Task A_vector_page_has_no_jpeg_and_unsupported_files_are_left_to_pdfsharp()
    {
        var dir = TestPages.NewDir("lazy-vec");
        var text = VectorStreamingTests.TextPdf(Path.Combine(dir, "metin.pdf"), "A");
        using (var source = PdfLazyJpegSource.TryOpen(text)!)
        {
            Assert.Equal(LazyJpegStatus.NoMatch, source.TryGet(0, 1240, 1754, out _));
        }

        Assert.Null(PdfLazyJpegSource.TryOpen(VectorStreamingTests.Encrypted(dir, text)));
        File.WriteAllText(Path.Combine(dir, "x.pdf"), "pdf değil");
        Assert.Null(PdfLazyJpegSource.TryOpen(Path.Combine(dir, "x.pdf")));
        var cut = Path.Combine(dir, "kesik.pdf");
        File.WriteAllBytes(cut, File.ReadAllBytes(text)[..300]);
        Assert.Null(PdfLazyJpegSource.TryOpen(cut));
    }

    [Fact]
    public async Task Importing_an_image_pdf_returns_the_original_jpeg_bytes()
    {
        var dir = TestPages.NewDir("lazy-imp");
        var a = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150, seed: 1);
        var b = TestPages.ColorJpeg(dir, "b.jpg", 1240, 1754, 150, seed: 2);
        var pdf = await Pdf(dir, a, b);
        var store = new BilgeScan.Infrastructure.Storage.SessionPageStore(Path.Combine(dir, "sessions"));
        store.EnsureCreated();
        var pages = new List<ImportedPage>();
        await foreach (var page in new Naps2DocumentImporter(TestPages.Context, store).ImportAsync(pdf, null,
                           TestContext.Current.CancellationToken))
        {
            pages.Add(page);
        }

        Assert.Equal(File.ReadAllBytes(a), File.ReadAllBytes(pages[0].ImagePath));
        Assert.Equal(File.ReadAllBytes(b), File.ReadAllBytes(pages[1].ImagePath));
        store.Dispose();
    }
}
