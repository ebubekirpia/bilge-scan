using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Storage;
using PdfSharpCore.Pdf.IO;
using SkiaSharp;

namespace BilgeScan.Export.Tests;

public sealed class QuickFileProcessorTests
{
    [Fact]
    public async Task Jfif_conversion_and_rotation_keep_original_and_existing_outputs()
    {
        var dir = TestPages.NewDir("quick-jfif");
        try
        {
            var source = TestPages.ColorJpeg(dir, "WhatsApp image.jfif", 120, 80, 96);
            var original = File.ReadAllBytes(source);
            var existing = Path.Combine(dir, "WhatsApp image.jpg");
            File.WriteAllText(existing, "keep");
            using var store = new SessionPageStore(Path.Combine(dir, "session"));
            var processor = new QuickFileProcessor(new Naps2DocumentImporter(TestPages.Context, store),
                new Naps2DocumentExporter(TestPages.Context, store.TempDirectory), null);
            var ct = TestContext.Current.CancellationToken;
            var jpg = Assert.Single(await processor.RunAsync(QuickOperation.Jpeg, [source], false, ct));
            Assert.NotEqual(existing, jpg);
            Assert.Equal("keep", File.ReadAllText(existing));
            using (var image = SKBitmap.Decode(jpg))
            {
                Assert.Equal(120, image.Width);
                Assert.Equal(80, image.Height);
            }
            var png = Assert.Single(await processor.RunAsync(QuickOperation.Png, [source], false, ct));
            Assert.Equal(".png", Path.GetExtension(png));
            var rotated = Assert.Single(await processor.RunAsync(QuickOperation.RotateRight, [source], false, ct));
            using (var image = SKBitmap.Decode(rotated))
            {
                Assert.Equal(80, image.Width);
                Assert.Equal(120, image.Height);
            }
            Assert.Equal(original, File.ReadAllBytes(source));
            Assert.Empty(Directory.EnumerateDirectories(dir, ".bilgescan-quick-*"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Pdf_and_image_combine_and_split_use_real_exporters()
    {
        var dir = TestPages.NewDir("quick-combine");
        try
        {
            var a = TestPages.ColorJpeg(dir, "a.jpg", 120, 80, 96);
            var b = TestPages.ColorJpeg(dir, "b.jpg", 90, 60, 96);
            using var store = new SessionPageStore(Path.Combine(dir, "session"));
            var processor = new QuickFileProcessor(new Naps2DocumentImporter(TestPages.Context, store),
                new Naps2DocumentExporter(TestPages.Context, store.TempDirectory), null);
            var ct = TestContext.Current.CancellationToken;
            var merged = Assert.Single(await processor.RunAsync(QuickOperation.MergePdf, [a, b], false, ct));
            using (var pdf = PdfReader.Open(merged, PdfDocumentOpenMode.Import)) Assert.Equal(2, pdf.PageCount);
            var combined = Assert.Single(await processor.RunAsync(QuickOperation.CombineImage, [a, b], true, ct));
            using (var image = SKBitmap.Decode(combined)) Assert.Equal(210, image.Width);
            var single = Assert.Single(await processor.RunAsync(QuickOperation.CombinePdf, [a, b], false, ct));
            using (var pdf = PdfReader.Open(single, PdfDocumentOpenMode.Import)) Assert.Equal(1, pdf.PageCount);
            var joinedPdf = Assert.Single(await processor.RunAsync(QuickOperation.MergePdf, [single, merged], false, ct));
            using (var pdf = PdfReader.Open(joinedPdf, PdfDocumentOpenMode.Import)) Assert.Equal(3, pdf.PageCount);
            var split = await processor.RunAsync(QuickOperation.SplitPdf, [merged], false, ct);
            Assert.Equal(2, split.Count);
            foreach (var path in split)
            {
                using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
                Assert.Equal(1, pdf.PageCount);
            }
            Assert.Empty(Directory.EnumerateDirectories(dir, ".bilgescan-quick-*"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Compression_tiff_and_text_extraction_use_existing_engines()
    {
        var dir = TestPages.NewDir("quick-extra");
        try
        {
            var a = TestPages.ColorJpeg(dir, "a.jpg", 1600, 1100, 300);
            using var store = new SessionPageStore(Path.Combine(dir, "session"));
            var processor = new QuickFileProcessor(new Naps2DocumentImporter(TestPages.Context, store),
                new Naps2DocumentExporter(TestPages.Context, store.TempDirectory), new SampleRecognizer());
            var ct = TestContext.Current.CancellationToken;
            var smaller = Assert.Single(await processor.RunAsync(QuickOperation.Compress, [a], false, ct));
            Assert.True(new FileInfo(smaller).Length < new FileInfo(a).Length);
            if (TestPages.SupportsTiff)
            {
                var tif = Assert.Single(await processor.RunAsync(QuickOperation.Tiff, [a], false, ct));
                Assert.Equal(".tif", Path.GetExtension(tif));
            }
            var text = Assert.Single(await processor.RunAsync(QuickOperation.Ocr, [a], false, ct));
            Assert.Equal("Bilge", File.ReadAllText(text));
        }
        finally { Directory.Delete(dir, true); }
    }

    private sealed class SampleRecognizer : ITextRecognizer
    {
        public OcrAvailability Availability => new(true, true, true);
        public Task<OcrPageResult?> RecognizeAsync(string imagePath, int displayRotation, OcrOptions options,
            CancellationToken cancellationToken) =>
            Task.FromResult<OcrPageResult?>(new OcrPageResult(100, 100, [new OcrWord("Bilge", 10, 10, 50, 20)]));
    }

    [Fact]
    public async Task Invalid_source_or_cancel_never_creates_partial_output()
    {
        var dir = TestPages.NewDir("quick-fail");
        try
        {
            var a = TestPages.ColorJpeg(dir, "a.jpg", 120, 80, 96);
            var bad = Path.Combine(dir, "b.jfif");
            File.WriteAllText(bad, "not a jpeg");
            using var store = new SessionPageStore(Path.Combine(dir, "session"));
            var processor = new QuickFileProcessor(new Naps2DocumentImporter(TestPages.Context, store),
                new Naps2DocumentExporter(TestPages.Context, store.TempDirectory), null);
            await Assert.ThrowsAsync<ImportFailedException>(() => processor.RunAsync(QuickOperation.Jpeg, [a, bad], false, TestContext.Current.CancellationToken));
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processor.RunAsync(QuickOperation.Png, [a], false, cts.Token));
            Assert.Equal(2, Directory.GetFiles(dir).Length);
            Assert.Empty(Directory.EnumerateDirectories(dir, ".bilgescan-quick-*"));
        }
        finally { Directory.Delete(dir, true); }
    }
}
