using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Naps2;
using BilgeScan.Infrastructure.Storage;
using SkiaSharp;

namespace BilgeScan.Tests.Documents;

public class HeicImportTests
{
    [Theory]
    [InlineData("heic", "mif1", "heic")]
    [InlineData("mif1", "heix", "heic")]
    [InlineData("avif", "mif1", null)]
    [InlineData("isom", "mp42", null)]
    public void Header_recognizes_heif_but_not_avif_or_video(string major, string compatible, string? expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            byte[] bytes = [0, 0, 0, 20, .. "ftyp"u8.ToArray(),
                .. System.Text.Encoding.ASCII.GetBytes(major), 0, 0, 0, 0,
                .. System.Text.Encoding.ASCII.GetBytes(compatible)];
            File.WriteAllBytes(path, bytes);
            Assert.Equal(expected, ImageHeader.DetectFormat(path));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("basic-8bit-srgb.heic", 1600, 1200)]
    [InlineData("grid-12mp-512px-tiles.heic", 4032, 3024)]
    [InlineData("orientation-6.heic", 1200, 800)]
    public async Task Real_heic_import_decodes_full_resolution_and_keeps_source(string name, int width, int height)
    {
        var fixtureDir = Environment.GetEnvironmentVariable("BILGESCAN_HEIC_FIXTURES");
        if (!OperatingSystem.IsWindows() || string.IsNullOrEmpty(fixtureDir))
        {
            Assert.Skip("Requires Windows HEIF/HEVC extensions and synthetic fixtures.");
            return;
        }

        var source = Path.Combine(fixtureDir, name);
        var before = File.ReadAllBytes(source);
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-heic-" + Guid.NewGuid().ToString("N"));
        using var store = new SessionPageStore(dir);
        try
        {
            var context = ImageContextFactory.CreateForCurrentPlatform()!;
            var importer = new Naps2DocumentImporter(context, store);
            var pages = new List<ImportedPage>();
            await foreach (var page in importer.ImportAsync(source, null, TestContext.Current.CancellationToken))
                pages.Add(page);
            var result = Assert.Single(pages);
            Assert.Equal((width, height), (result.PixelWidth, result.PixelHeight));
            Assert.Equal(".png", Path.GetExtension(result.ImagePath));
            using var bitmap = SKBitmap.Decode(result.ImagePath);
            Assert.Equal((width, height), (bitmap.Width, bitmap.Height));
            var colors = new HashSet<SKColor>();
            for (var y = 1; y < 16; y++)
                for (var x = 1; x < 16; x++)
                    colors.Add(bitmap.GetPixel(width * x / 16, height * y / 16));
            Assert.True(colors.Count > 8, $"Decoded chart has only {colors.Count} sampled colors.");
            if (name == "orientation-6.heic")
            {
                var referencePath = Path.Combine(dir, "upright.png");
                WindowsHeicDecoder.ConvertToPng(Path.Combine(fixtureDir, "orientation-1.heic"),
                    referencePath, TestContext.Current.CancellationToken);
                using var reference = SKBitmap.Decode(referencePath);
                Assert.Equal((width, height), (reference.Width, reference.Height));
                long difference = 0;
                int samples = 0;
                for (var y = 10; y < height - 10; y += 13)
                    for (var x = 10; x < width - 10; x += 13)
                    {
                        var a = bitmap.GetPixel(x, y);
                        var b = reference.GetPixel(x, y);
                        difference += Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue);
                        samples += 3;
                    }
                var meanError = (double)difference / samples;
                Assert.True(meanError < 20, $"Upright chart mean channel difference: {meanError:F2}");
            }
            Assert.Equal(before, File.ReadAllBytes(source));
        }
        finally
        {
            store.Dispose();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
