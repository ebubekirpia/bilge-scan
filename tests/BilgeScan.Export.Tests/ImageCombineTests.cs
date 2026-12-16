using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using PdfSharpCore.Pdf.IO;
using SkiaSharp;

namespace BilgeScan.Export.Tests;

public class ImageCombineTests
{
    private static ExportPage Image(string dir, string name, SKColor color, int rotation)
    {
        var path = Path.Combine(dir, name + ".png");
        using var bmp = new SKBitmap(80, 50);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(color);
        using var img = SKImage.FromBitmap(bmp);
        using var bytes = img.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, bytes.ToArray());
        return new ExportPage(path, 80, 50, 300, rotation);
    }

    [Theory]
    [InlineData("png", false, 80, 130)]
    [InlineData("png", true, 130, 80)]
    [InlineData("jpg", true, 130, 80)]
    public async Task Combines_two_images_at_original_pixel_scale(string extension, bool horizontal, int width, int height)
    {
        var dir = TestPages.NewDir("image-combine");
        var a = Image(dir, "a", SKColors.Blue, 0);
        var b = Image(dir, "b", SKColors.Red, 90);
        var sourceA = File.ReadAllBytes(a.ImagePath);
        var sourceB = File.ReadAllBytes(b.ImagePath);
        var output = Path.Combine(dir, "joined." + extension);
        var exporter = new Naps2DocumentExporter(TestPages.Context, dir);
        await exporter.ExportCombinedImagesAsync([a, b], output, horizontal, TestContext.Current.CancellationToken);
        using var result = SKBitmap.Decode(output);
        Assert.Equal(width, result.Width);
        Assert.Equal(height, result.Height);
        var first = horizontal ? result.GetPixel(40, 40) : result.GetPixel(40, 25);
        var second = horizontal ? result.GetPixel(105, 40) : result.GetPixel(40, 90);
        Assert.True(first.Blue > 180 && first.Red < 80);
        Assert.True(second.Red > 180 && second.Blue < 80);
        Assert.Equal(sourceA, File.ReadAllBytes(a.ImagePath));
        Assert.Equal(sourceB, File.ReadAllBytes(b.ImagePath));
    }

    [Fact]
    public async Task Horizontal_pdf_is_one_A4_page_and_existing_output_is_preserved()
    {
        var dir = TestPages.NewDir("combine-pdf");
        var a = Image(dir, "a", SKColors.Blue, 0);
        var b = Image(dir, "b", SKColors.Red, 90);
        var exporter = new Naps2DocumentExporter(TestPages.Context, dir);
        var output = Path.Combine(dir, "joined.pdf");
        var ct = TestContext.Current.CancellationToken;
        await exporter.ExportCombinedImagesAsync([a, b], output, true, ct);
        using (var doc = PdfReader.Open(output, PdfDocumentOpenMode.Import))
        {
            Assert.Equal(1, doc.PageCount);
            Assert.Equal(IdCardPdfComposer.PageWidth, doc.Pages[0].Width.Point, 0.1);
            Assert.Equal(IdCardPdfComposer.PageHeight, doc.Pages[0].Height.Point, 0.1);
        }

        var before = File.ReadAllBytes(output);
        await Assert.ThrowsAsync<ExportFailedException>(() => exporter.ExportCombinedImagesAsync([a, b], output, false, ct));
        Assert.Equal(before, File.ReadAllBytes(output));
    }
}
