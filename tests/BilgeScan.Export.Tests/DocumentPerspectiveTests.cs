using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export.Imaging;

namespace BilgeScan.Export.Tests;

public sealed class DocumentPerspectiveTests
{
    [Fact]
    public void Finds_light_trapezoid_on_dark_background_and_preserves_source()
    {
        const int w = 240, h = 320;
        var data = Enumerable.Repeat((byte)35, w * h).ToArray();
        for (var y = 40; y <= 280; y++)
        {
            var t = (y - 40) / 240.0;
            var left = (int)Math.Round(60 - t * 30);
            var right = (int)Math.Round(170 + t * 38);
            for (var x = left; x <= right; x++) data[y * w + x] = 242;
            if (y % 23 < 3 && y > 70 && y < 250)
                for (var x = left + 18; x < right - 18; x++) data[y * w + x] = 50;
        }
        var before = data.ToArray();
        var source = new PixelBuffer(data, w, h, 1);
        var quad = Assert.IsType<DocumentQuad>(DocumentPerspective.Detect(source, CancellationToken.None));
        Assert.InRange(quad.TopLeft.X, .23, .27);
        Assert.InRange(quad.TopRight.X, .69, .73);
        Assert.InRange(quad.BottomLeft.X, .10, .15);
        Assert.InRange(quad.BottomRight.X, .85, .90);
        Assert.InRange(quad.TopLeft.Y, .11, .15);
        Assert.InRange(quad.BottomRight.Y, .86, .90);
        var result = DocumentPerspective.Rectify(source, quad, CancellationToken.None);
        Assert.InRange(result.Width, 175, 182);
        Assert.InRange(result.Height, 241, 247);
        Assert.InRange(result.Data[result.Width * 10 + result.Width / 2], 230, 255);
        Assert.Contains(result.Data, v => v < 100);
        Assert.Equal(before, source.Data);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(245)]
    public void No_proposal_on_uniform_dark_or_light_image(int level)
    {
        var source = new PixelBuffer(Enumerable.Repeat((byte)level, 10000).ToArray(), 100, 100, 1);
        Assert.Null(DocumentPerspective.Detect(source, CancellationToken.None));
    }

    [Fact]
    public void Identity_preserves_all_rgb_samples()
    {
        var source = new PixelBuffer(Enumerable.Range(0, 60).Select(i => (byte)(i * 4)).ToArray(), 5, 4, 3);
        var full = new DocumentQuad(new(0, 0), new(1, 0), new(1, 1), new(0, 1));
        var result = DocumentPerspective.Rectify(source, full, CancellationToken.None);
        Assert.Equal(5, result.Width);
        Assert.Equal(4, result.Height);
        Assert.Equal(source.Data, result.Data);
    }

    [Fact]
    public void Invalid_or_cancelled_transform_does_not_write_anything()
    {
        var source = new PixelBuffer(new byte[100], 10, 10, 1);
        var crossed = new DocumentQuad(new(0, 0), new(1, 1), new(1, 0), new(0, 1));
        Assert.False(crossed.IsValid);
        Assert.Throws<ArgumentException>(() => DocumentPerspective.Rectify(source, crossed, CancellationToken.None));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => DocumentPerspective.Detect(source, cts.Token));
        Assert.Throws<OperationCanceledException>(() => DocumentPerspective.Rectify(source, crossed, cts.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Finds_document_or_card_with_mixed_bright_and_colored_surroundings(bool card)
    {
        const int w = 360, h = 300;
        var data = new byte[w * h * 3];
        DocumentPoint[] corners = card
            ? [new(.23,.31), new(.79,.23), new(.84,.61), new(.28,.70)]
            : [new(.30,.12), new(.72,.17), new(.78,.87), new(.21,.83)];
        var rng = new Random(83);
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var fx = x / (double)(w - 1); var fy = y / (double)(h - 1);
            var inside = true;
            for (var k = 0; k < 4; k++)
            {
                var a = corners[k]; var b = corners[(k + 1) % 4];
                if ((b.X - a.X) * (fy - a.Y) - (b.Y - a.Y) * (fx - a.X) < 0) inside = false;
            }
            // Bright floor on two edges, warm desk/red fabric below, and printed dark lines on the document.
            (int r, int g, int b0) color = fx < .10 || fy > .92 ? (225, 221, 212)
                : card ? (214, 25, 42) : (107, 69, 41);
            if (inside) color = card ? (211, 228, 233) : (239, 236, 226);
            if (inside && x > w * .36 && x < w * .64 && y > h * .38 && y < h * .58 && y % 13 < 3)
                color = (42, 48, 53);
            int j = (y * w + x) * 3;
            data[j] = (byte)Math.Clamp(color.r + rng.Next(-5, 6), 0, 255);
            data[j + 1] = (byte)Math.Clamp(color.g + rng.Next(-5, 6), 0, 255);
            data[j + 2] = (byte)Math.Clamp(color.b0 + rng.Next(-5, 6), 0, 255);
        }
        var result = Assert.IsType<DocumentQuad>(DocumentPerspective.Detect(new PixelBuffer(data, w, h, 3), CancellationToken.None));
        DocumentPoint[] found = [result.TopLeft, result.TopRight, result.BottomRight, result.BottomLeft];
        for (var i = 0; i < 4; i++)
        {
            Assert.InRange(found[i].X, corners[i].X - .025, corners[i].X + .025);
            Assert.InRange(found[i].Y, corners[i].Y - .025, corners[i].Y + .025);
        }
    }

    [Fact]
    public void Rejects_low_contrast_rectangle()
    {
        var data = Enumerable.Repeat((byte)210, 200 * 200).ToArray();
        for (var y = 25; y < 175; y++)
        for (var x = 35; x < 165; x++) data[y * 200 + x] = 218;
        Assert.Null(DocumentPerspective.Detect(new PixelBuffer(data, 200, 200, 1), CancellationToken.None));
    }

    [Fact]
    public void Competing_documents_or_clipped_paper_are_not_proposed()
    {
        var data = new byte[200 * 200];
        for (var y = 30; y < 170; y++)
            for (var x = 20; x < 85; x++)
                data[y * 200 + x] = data[y * 200 + x + 95] = 240;
        Assert.Null(DocumentPerspective.Detect(new PixelBuffer(data, 200, 200, 1), CancellationToken.None));
        Array.Clear(data);
        for (var y = 0; y < 150; y++)
            for (var x = 30; x < 170; x++) data[y * 200 + x] = 240;
        Assert.Null(DocumentPerspective.Detect(new PixelBuffer(data, 200, 200, 1), CancellationToken.None));
    }
}
