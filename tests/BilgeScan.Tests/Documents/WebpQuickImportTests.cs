using BilgeScan.App.Services;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Naps2;
using BilgeScan.Infrastructure.Storage;
using SkiaSharp;

namespace BilgeScan.Tests.Documents;

public sealed class WebpQuickImportTests
{
    [Theory]
    [InlineData(".png")]
    [InlineData(".webp")]
    public async Task Real_webp_content_is_imported_and_converted_without_touching_source(string extension)
    {
        if (!OperatingSystem.IsWindows()) return;
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-webp-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var source = Path.Combine(dir, "sample" + extension);
            var sample = Environment.GetEnvironmentVariable("BILGESCAN_OWNER_WEBP_SAMPLE");
            if (!string.IsNullOrEmpty(sample))
                File.Copy(sample, source);
            else
            {
                using var bitmap = new SKBitmap(120, 80);
                bitmap.Erase(SKColors.Coral);
                using var data = bitmap.Encode(SKEncodedImageFormat.Webp, 90);
                using var file = File.Create(source);
                data.SaveTo(file);
            }
            var original = File.ReadAllBytes(source);
            Assert.Equal("webp", ImageHeader.DetectFormat(source));
            var context = ImageContextFactory.CreateForCurrentPlatform()!;
            using var store = new SessionPageStore(Path.Combine(dir, "session"));
            var importer = new Naps2DocumentImporter(context, store, WebpDecoder.ConvertToPng);
            var processor = new QuickFileProcessor(importer, new Naps2DocumentExporter(context, store.TempDirectory), null);
            var ct = TestContext.Current.CancellationToken;
            var png = Assert.Single(await processor.RunAsync(QuickOperation.Png, [source], false, ct));
            Assert.Equal("png", ImageHeader.DetectFormat(png));
            var jpeg = Assert.Single(await processor.RunAsync(QuickOperation.Jpeg, [source], false, ct));
            Assert.Equal("jpeg", ImageHeader.DetectFormat(jpeg));
            var pdf = Assert.Single(await processor.RunAsync(QuickOperation.Pdf, [source], false, ct));
            Assert.Equal("pdf", ImageHeader.DetectFormat(pdf));
            Assert.Equal(original, File.ReadAllBytes(source));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
