using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using PdfSharpCore.Pdf.IO;
using SkiaSharp;

namespace BilgeScan.Export.Tests;

public class IdCardPdfTests
{
    private static ExportPage Card(string dir, string name, SKColor color, int rotation = 0)
    {
        var path = Path.Combine(dir, name + ".png");
        using var bmp = new SKBitmap(856, 540);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(color);
        using var img = SKImage.FromBitmap(bmp);
        using var bytes = img.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, bytes.ToArray());
        return new ExportPage(path, 856, 540, 254, rotation);
    }

    [Fact]
    public async Task Produces_one_A4_page_and_preserves_sources()
    {
        var dir = TestPages.NewDir("idcard");
        var front = Card(dir, "front", SKColors.DarkBlue);
        var back = Card(dir, "back", SKColors.DarkRed, 90);
        var before = File.ReadAllBytes(front.ImagePath);
        var beforeBack = File.ReadAllBytes(back.ImagePath);
        var target = Path.Combine(dir, "card.pdf");
        var exporter = new Naps2DocumentExporter(TestPages.Context, dir);
        await exporter.ExportIdCardPdfAsync([front, back], target, TestContext.Current.CancellationToken);
        using var doc = PdfReader.Open(target, PdfDocumentOpenMode.Import);
        Assert.Equal(1, doc.PageCount);
        Assert.Equal(IdCardPdfComposer.PageWidth, doc.Pages[0].Width.Point, 0.1);
        Assert.Equal(IdCardPdfComposer.PageHeight, doc.Pages[0].Height.Point, 0.1);
        Assert.Equal(before, File.ReadAllBytes(front.ImagePath));
        Assert.Equal(beforeBack, File.ReadAllBytes(back.ImagePath));
    }

    [Fact]
    public void Fit_keeps_physical_scale_when_possible_and_fits_rotated_large_pages()
    {
        var card = IdCardPdfComposer.Fit(856, 540, 254, 0);
        Assert.Equal(856 * 72.0 / 254, card.Width, 0.01);
        Assert.Equal(540 * 72.0 / 254, card.Height, 0.01);
        var big = IdCardPdfComposer.Fit(4000, 3000, 100, 90);
        Assert.Equal(4.0 / 3, big.Width / big.Height, 0.0001);
        Assert.True(big.Width <= IdCardPdfComposer.PageHeight / 2 - 72 + 0.001);
        Assert.True(big.Height <= IdCardPdfComposer.PageWidth - 72 + 0.001);
    }

    [Fact]
    public async Task Refuses_existing_destination_vector_pages_and_cancelled_operation()
    {
        var dir = TestPages.NewDir("idcard-guard");
        var front = Card(dir, "front", SKColors.Blue);
        var back = Card(dir, "back", SKColors.Red);
        var existing = Path.Combine(dir, "existing.pdf");
        File.WriteAllText(existing, "keep");
        var exporter = new Naps2DocumentExporter(TestPages.Context, dir);
        await Assert.ThrowsAsync<ExportFailedException>(() => exporter.ExportIdCardPdfAsync([front, back], existing, TestContext.Current.CancellationToken));
        Assert.Equal("keep", File.ReadAllText(existing));
        var target = Path.Combine(dir, "new.pdf");
        await Assert.ThrowsAsync<ExportFailedException>(() => exporter.ExportIdCardPdfAsync([front, back with { VectorPdfPath = existing }], target,
            TestContext.Current.CancellationToken));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exporter.ExportIdCardPdfAsync([front, back], target, cts.Token));
        Assert.False(File.Exists(target));
    }
}
