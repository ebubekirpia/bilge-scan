using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Export.Imaging;
using BilgeScan.Infrastructure.Storage;
using SkiaSharp;

namespace BilgeScan.Export.Tests;

public class PageSplitEngineTests
{
    [Theory]
    [InlineData(0, true, 0, 0, 3, 5, 3, 0, 4, 5)]
    [InlineData(0, false, 0, 0, 7, 2, 0, 2, 7, 3)]
    [InlineData(90, true, 0, 3, 7, 2, 0, 0, 7, 3)]
    [InlineData(90, false, 0, 0, 3, 5, 3, 0, 4, 5)]
    [InlineData(180, true, 4, 0, 3, 5, 0, 0, 4, 5)]
    [InlineData(180, false, 0, 3, 7, 2, 0, 0, 7, 3)]
    [InlineData(270, true, 0, 0, 7, 2, 0, 2, 7, 3)]
    [InlineData(270, false, 4, 0, 3, 5, 0, 0, 4, 5)]
    public async Task Split_preserves_every_pixel_and_reading_order(int rotation, bool vertical,
        int x1, int y1, int w1, int h1, int x2, int y2, int w2, int h2)
    {
        var dir = TestPages.NewDir("split");
        using var store = new SessionPageStore(Path.Combine(dir, "sessions"));
        try
        {
            var path = Path.Combine(dir, "source.png");
            byte[] rgb = Enumerable.Range(0, 7 * 5 * 3).Select(i => (byte)(i * 11 % 256)).ToArray();
            PngWriter.WriteRgb(path, rgb, 7, 5, 300, TestContext.Current.CancellationToken);
            var original = File.ReadAllBytes(path);
            var engine = new Naps2ImageEnhancer(TestPages.Context, store);
            var result = await engine.SplitPageAsync(path, 300, rotation, vertical, .4, TestContext.Current.CancellationToken);
            using var a = SKBitmap.Decode(result.First.Path);
            using var b = SKBitmap.Decode(result.Second.Path);
            using var src = SKBitmap.Decode(path);
            Assert.Equal((w1, h1), (a.Width, a.Height));
            Assert.Equal((w2, h2), (b.Width, b.Height));
            Assert.Equal(35, a.Width * a.Height + b.Width * b.Height);
            for (var y = 0; y < h1; y++)
                for (var x = 0; x < w1; x++)
                    Assert.Equal(src.GetPixel(x+x1, y+y1), a.GetPixel(x,y));
            for (var y = 0; y < h2; y++)
                for (var x = 0; x < w2; x++)
                    Assert.Equal(src.GetPixel(x+x2, y+y2), b.GetPixel(x,y));
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        finally
        {
            store.Dispose();
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Invalid_geometry_does_not_produce_empty_or_overlapping_pages()
    {
        Assert.Throws<ArgumentException>(() => PageSplitGeometry.Calculate(1, 3, 0, true, .5));
        Assert.Throws<ArgumentException>(() => PageSplitGeometry.Calculate(7, 5, 0, true, double.NaN));
        Assert.Throws<ArgumentException>(() => PageSplitGeometry.Calculate(7, 5, 45, true, .5));
    }
}
