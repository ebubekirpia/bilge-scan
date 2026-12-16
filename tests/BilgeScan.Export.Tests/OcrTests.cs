using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Ocr;
using SkiaSharp;

namespace BilgeScan.Export.Tests;

/// <summary>P005 OCR: aranabilir PDF, görünmez metin katmanı, döndürme, iptal, hata. Yapay sayfalar; çevrimdışı.</summary>
public class OcrTests
{
    private static Naps2DocumentExporter Exporter(string dir, ITextRecognizer? recognizer) =>
        new(TestPages.Context, Path.Combine(dir, "work"), recognizer);

    private static ExportPage Page(string path, int w, int h, double dpi, int rotation = 0, string? vector = null) =>
        new(path, w, h, dpi, rotation, vector);

    private static readonly OcrOptions _tr = new(OcrLanguage.TurkishEnglish);

    private static TesseractRecognizer? Real(string dir) => TesseractLocator.TryCreate(TestPages.Context, Path.Combine(dir, "ocrwork"));

    /// <summary>Yapay metin sayfası (gerçek belge değil): beyaz zemin üzerinde siyah satırlar.</summary>
    private static string TextPng(string dir, string name, string[] lines, bool sideways = false, int width = 1654, int height = 2339)
    {
        var path = Path.Combine(dir, name);
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var typeface = SKTypeface.FromFamilyName("DejaVu Sans") ?? SKTypeface.FromFamilyName("Arial") ?? SKTypeface.Default;
            using var font = new SKFont(typeface, 44);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            var y = 220f;
            foreach (var line in lines)
            {
                canvas.DrawText(line, 150, y, SKTextAlign.Left, font, paint);
                y += 110;
            }
        }

        SKBitmap output = bitmap;
        if (sideways)
        {
            // Saat yönünde 90° döndürülmüş (yan taranmış) saklama / stored rotated 90° clockwise
            output = new SKBitmap(new SKImageInfo(height, width, SKColorType.Rgba8888, SKAlphaType.Opaque));
            using var canvas = new SKCanvas(output);
            canvas.Translate(height, 0);
            canvas.RotateDegrees(90);
            canvas.DrawBitmap(bitmap, 0, 0, new SKSamplingOptions(), null);
        }

        using var image = SKImage.FromBitmap(output);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        if (!ReferenceEquals(output, bitmap))
        {
            output.Dispose();
        }

        return path;
    }

    // ------------------------------------------------------------------ gerçek Tesseract (kuruluysa)

    [Fact]
    public async Task Real_tesseract_makes_a_searchable_pdf_with_turkish_characters()
    {
        var dir = TestPages.NewDir("ocr-real");
        var recognizer = Real(dir);
        Assert.SkipUnless(recognizer?.Availability.Supports(OcrLanguage.TurkishEnglish) == true,
            "Tesseract veya tur+eng dil verisi bu ortamda yok");
        var png = TextPng(dir, "t.png", ["FATURA NO 2026-0042", "Müşteri: Çağlar Öztürk", "Güneş paneli, ışık sensörü", "Toplam 1.234,56 TL"]);
        var target = Path.Combine(dir, "ocr.pdf");

        var result = await Exporter(dir, recognizer).ExportPdfAsync([Page(png, 1654, 2339, 200)], target,
            new PdfExportOptions(PdfQualityProfile.Balanced, _tr), null, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.OcrPages);
        Assert.Equal(0, result.OcrFailedPages);
        var text = PdfTextReader.Join(Assert.Single(PdfTextReader.Read(target)));
        Assert.Contains("FATURA", text, StringComparison.Ordinal);
        Assert.Contains("2026-0042", text, StringComparison.Ordinal);
        Assert.Contains("Öztürk", text, StringComparison.Ordinal);
        Assert.Contains("Güneş", text, StringComparison.Ordinal);
        Assert.Contains("ışık", text, StringComparison.Ordinal);
        Assert.Contains("sensörü", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Real_tesseract_reads_a_sideways_scan_through_the_page_rotation()
    {
        var dir = TestPages.NewDir("ocr-rot");
        var recognizer = Real(dir);
        Assert.SkipUnless(recognizer?.Availability.Supports(OcrLanguage.TurkishEnglish) == true,
            "Tesseract veya tur+eng dil verisi bu ortamda yok");
        var png = TextPng(dir, "yan.png", ["FATURA NO 2026-0042", "Müşteri: Çağlar Öztürk", "Güneş paneli, ışık sensörü"], sideways: true);
        var target = Path.Combine(dir, "yan.pdf");

        // Saklanan görüntü saat yönünde 90° dönük; saat yönünde 270° ile dik görünür / 270° makes it upright
        await Exporter(dir, recognizer).ExportPdfAsync([Page(png, 2339, 1654, 200, rotation: 270)], target,
            new PdfExportOptions(PdfQualityProfile.High, _tr), null, TestContext.Current.CancellationToken);

        var words = Assert.Single(PdfTextReader.Read(target));
        Assert.Contains("FATURA", PdfTextReader.Join(words), StringComparison.Ordinal);
        Assert.Contains("Öztürk", PdfTextReader.Join(words), StringComparison.Ordinal);
        Assert.All(words, w => Assert.Equal(-90, w.AngleDegrees, 1)); // metin saklanan sayfada yukarıdan aşağı
    }

    // ------------------------------------------------------------------ sahte tanıyıcı (her ortamda)

    [Fact]
    public async Task Text_layer_is_invisible_positioned_on_the_page_and_the_scan_stays_unchanged()
    {
        var dir = TestPages.NewDir("ocr-fake");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var recognizer = new FakeRecognizer(new OcrPageResult(1240, 1754,
        [
            new OcrWord("Müşteri", 124, 175, 248, 40),
            new OcrWord("Çağlar", 400, 177, 200, 40),
            new OcrWord("Toplam", 124, 400, 180, 40),
        ]));
        var target = Path.Combine(dir, "f.pdf");

        var result = await Exporter(dir, recognizer).ExportPdfAsync([Page(jpg, 1240, 1754, 150)], target,
            new PdfExportOptions(PdfQualityProfile.High, _tr), null, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.OcrPages);
        var info = Assert.Single(PdfInspector.Read(target));
        Assert.Equal(File.ReadAllBytes(jpg), info.Images[0].Raw); // tarama görüntüsü aynen / the scan is untouched
        var words = Assert.Single(PdfTextReader.Read(target));
        Assert.Equal("Müşteri Çağlar Toplam", string.Join(' ', words.Where(w => w.Text.Trim().Length > 0).Select(w => w.Text)));
        Assert.Contains(" ", PdfTextReader.Join(words), StringComparison.Ordinal); // sözcükler arası gerçek boşluk

        var first = words[0];
        var widthPt = 1240 / 150.0 * 72;
        var heightPt = 1754 / 150.0 * 72;
        Assert.Equal(124 / 1240.0 * widthPt, first.X, 1);
        Assert.Equal((1 - ((175 + (40 * 0.8)) / 1754.0)) * heightPt, first.Y, 1);
        Assert.Equal(0, first.AngleDegrees, 1);
        Assert.All(words, w => Assert.InRange(w.X, 0, widthPt));
        Assert.All(words, w => Assert.InRange(w.Y, 0, heightPt));
    }

    [Theory]
    [InlineData(90, 90)]
    [InlineData(180, 180)]
    [InlineData(270, -90)]
    public async Task Text_direction_follows_the_page_rotation(int rotation, double expectedAngle)
    {
        var dir = TestPages.NewDir("ocr-dir" + rotation);
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var displayW = rotation % 180 == 0 ? 1240 : 1754;
        var displayH = rotation % 180 == 0 ? 1754 : 1240;
        var recognizer = new FakeRecognizer(new OcrPageResult(displayW, displayH, [new OcrWord("Sayfa", 100, 100, 200, 40)]));
        var target = Path.Combine(dir, "r.pdf");

        await Exporter(dir, recognizer).ExportPdfAsync([Page(jpg, 1240, 1754, 150, rotation)], target,
            new PdfExportOptions(PdfQualityProfile.High, _tr), null, TestContext.Current.CancellationToken);

        Assert.Equal(rotation, PdfInspector.Read(target)[0].Rotate);
        Assert.Equal(rotation, recognizer.Rotations.Single()); // OCR görüntülenen yönde çalıştı / OCR saw the upright page
        var word = Assert.Single(PdfTextReader.Read(target)[0]);
        Assert.Equal(expectedAngle, word.AngleDegrees, 1);
    }

    [Fact]
    public async Task A_page_that_fails_recognition_is_saved_without_text_and_reported()
    {
        var dir = TestPages.NewDir("ocr-fail");
        var a = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150, seed: 1);
        var b = TestPages.ColorJpeg(dir, "b.jpg", 1240, 1754, 150, seed: 2);
        var recognizer = new FakeRecognizer(new OcrPageResult(1240, 1754, [new OcrWord("Merhaba", 100, 100, 200, 40)])) { FailPaths = { b } };
        var target = Path.Combine(dir, "f.pdf");

        var result = await Exporter(dir, recognizer).ExportPdfAsync([Page(a, 1240, 1754, 150), Page(b, 1240, 1754, 150)],
            target, new PdfExportOptions(PdfQualityProfile.High, _tr), null, TestContext.Current.CancellationToken);

        Assert.Equal(1, result.OcrPages);
        Assert.Equal(1, result.OcrFailedPages);
        var pages = PdfTextReader.Read(target);
        Assert.Equal(2, pages.Count);
        Assert.Equal("Merhaba", PdfTextReader.Join(pages[0]).Trim());
        Assert.Empty(pages[1]);
    }

    [Fact]
    public async Task Without_the_ocr_components_an_ocr_request_fails_clearly_and_nothing_is_written()
    {
        var dir = TestPages.NewDir("ocr-none");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var target = Path.Combine(dir, "x.pdf");
        File.WriteAllText(target, "önceki");

        var ex = await Assert.ThrowsAsync<ExportFailedException>(() => Exporter(dir, null).ExportPdfAsync(
            [Page(jpg, 1240, 1754, 150)], target, new PdfExportOptions(PdfQualityProfile.High, _tr), null,
            TestContext.Current.CancellationToken));
        Assert.Equal(ExportErrorKind.OcrUnavailable, ex.Kind);
        Assert.Equal("önceki", File.ReadAllText(target));

        // Dil dosyası yoksa da aynı / a missing language is the same
        var onlyEnglish = new FakeRecognizer(new OcrPageResult(1, 1, []), new OcrAvailability(true, false, true));
        var ex2 = await Assert.ThrowsAsync<ExportFailedException>(() => Exporter(dir, onlyEnglish).ExportPdfAsync(
            [Page(jpg, 1240, 1754, 150)], target, new PdfExportOptions(PdfQualityProfile.High, _tr), null,
            TestContext.Current.CancellationToken));
        Assert.Equal(ExportErrorKind.OcrUnavailable, ex2.Kind);
        Assert.Empty(onlyEnglish.Rotations);
    }

    [Fact]
    public async Task Ocr_is_off_unless_asked_for()
    {
        var dir = TestPages.NewDir("ocr-off");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var recognizer = new FakeRecognizer(new OcrPageResult(1240, 1754, [new OcrWord("X", 1, 1, 10, 10)]));
        var target = Path.Combine(dir, "x.pdf");

        await Exporter(dir, recognizer).ExportPdfAsync([Page(jpg, 1240, 1754, 150)], target,
            new PdfExportOptions(PdfQualityProfile.Balanced), null, TestContext.Current.CancellationToken);

        Assert.Empty(recognizer.Rotations);
        Assert.Empty(PdfTextReader.Read(target)[0]);
    }

    [Fact]
    public async Task Mixed_searchable_pdf_recognizes_raster_pages_and_preserves_existing_text()
    {
        var dir = TestPages.NewDir("ocr-mixed-preserve");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var original = Path.Combine(dir, "existing.pdf");
        var existing = new FakeRecognizer(new OcrPageResult(1240, 1754,
            [new OcrWord("ESKI", 100, 100, 180, 40)]));
        await Exporter(dir, existing).ExportPdfAsync([Page(jpg, 1240, 1754, 150)], original,
            new PdfExportOptions(PdfQualityProfile.High, _tr), null, TestContext.Current.CancellationToken);
        var before = File.ReadAllBytes(original);
        var recognizer = new FakeRecognizer(new OcrPageResult(1240, 1754,
            [new OcrWord("YENI", 100, 100, 180, 40)]));
        var target = Path.Combine(dir, "mixed.pdf");
        var result = await Exporter(dir, recognizer).ExportPdfAsync(
            [Page(jpg, 1240, 1754, 150, rotation: 180), Page(jpg, 1240, 1754, 150, vector: original),
                Page(jpg, 1240, 1754, 150)],
            target, new PdfExportOptions(PdfQualityProfile.High, _tr), null, TestContext.Current.CancellationToken);

        Assert.Equal(2, result.OcrPages);
        Assert.Equal(0, result.OcrFailedPages);
        Assert.Equal(1, result.OcrPreservedPages);
        Assert.Equal([0, 180], recognizer.Rotations.Order());
        var text = PdfTextReader.Read(target);
        Assert.Equal(3, text.Count);
        Assert.Contains("YENI", PdfTextReader.Join(text[0]), StringComparison.Ordinal);
        Assert.Equal(PdfTextReader.Join(PdfTextReader.Read(original)[0]), PdfTextReader.Join(text[1]));
        Assert.Contains("YENI", PdfTextReader.Join(text[2]), StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(original));
    }

    [Fact]
    public async Task Mixed_ocr_failure_and_preserved_pages_are_counted_separately()
    {
        var dir = TestPages.NewDir("ocr-mixed-count");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var vector = VectorStreamingTests.TextPdf(Path.Combine(dir, "v.pdf"), "Existing text");
        var recognizer = new FakeRecognizer(new OcrPageResult(1240, 1754, []));
        recognizer.FailPaths.Add(jpg);
        var target = Path.Combine(dir, "mixed.pdf");
        var result = await Exporter(dir, recognizer).ExportPdfAsync(
            [Page(jpg, 1240, 1754, 150, vector: vector), Page(jpg, 1240, 1754, 150)],
            target, new PdfExportOptions(PdfQualityProfile.High, _tr), null, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.OcrPages);
        Assert.Equal(1, result.OcrFailedPages);
        Assert.Equal(1, result.OcrPreservedPages);
        Assert.Single(recognizer.Rotations);
        Assert.Equal(2, PdfInspector.Read(target).Count);
        Assert.Contains("Existing text", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(target)),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task All_vector_pages_are_preserved_without_new_ocr()
    {
        var dir = TestPages.NewDir("ocr-vector-only");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var vector = VectorStreamingTests.TextPdf(Path.Combine(dir, "v.pdf"), "Existing text");
        var recognizer = new FakeRecognizer(new OcrPageResult(1240, 1754, []));
        var target = Path.Combine(dir, "output.pdf");
        var result = await Exporter(dir, recognizer).ExportPdfAsync(
            [Page(jpg, 1240, 1754, 150, vector: vector)],
            target, new PdfExportOptions(PdfQualityProfile.High, _tr), null, TestContext.Current.CancellationToken);

        Assert.Equal(0, result.OcrPages);
        Assert.Equal(0, result.OcrFailedPages);
        Assert.Equal(1, result.OcrPreservedPages);
        Assert.Empty(recognizer.Rotations);
        Assert.Single(PdfInspector.Read(target));
    }

    [Fact]
    public async Task Unsupported_mixed_ocr_does_not_silently_fall_back_to_a_plain_pdf()
    {
        var dir = TestPages.NewDir("ocr-mixed-unsupported");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var vector = VectorStreamingTests.TextPdf(Path.Combine(dir, "v.pdf"), "Existing text");
        var recognizer = new FakeRecognizer(new OcrPageResult(1240, 1754, []));
        var target = Path.Combine(dir, "output.pdf");
        File.WriteAllText(target, "existing");
        var exporter = new Naps2DocumentExporter(TestPages.Context, Path.Combine(dir, "work"), recognizer)
        {
            StreamVectorPages = false,
        };
        var ex = await Assert.ThrowsAsync<ExportFailedException>(() => exporter.ExportPdfAsync(
            [Page(jpg, 1240, 1754, 150), Page(jpg, 1240, 1754, 150, vector: vector)], target,
            new PdfExportOptions(PdfQualityProfile.High, _tr), null, TestContext.Current.CancellationToken));
        Assert.Equal(ExportErrorKind.OcrMixedDocument, ex.Kind);
        Assert.Equal("existing", File.ReadAllText(target));
        Assert.Empty(recognizer.Rotations);
    }

    [Fact]
    public async Task Cancelling_during_ocr_stops_the_recognizer_keeps_the_target_and_leaves_no_temp_files()
    {
        var dir = TestPages.NewDir("ocr-cancel");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var recognizer = new FakeRecognizer(new OcrPageResult(1240, 1754, [new OcrWord("X", 1, 1, 10, 10)])) { Delay = TimeSpan.FromSeconds(30) };
        var target = Path.Combine(dir, "x.pdf");
        File.WriteAllText(target, "önceki");
        using var cts = new CancellationTokenSource();
        recognizer.Started = () => cts.Cancel();

        var ex = await Assert.ThrowsAsync<ExportFailedException>(() => Exporter(dir, recognizer).ExportPdfAsync(
            Enumerable.Range(0, 5).Select(_ => Page(jpg, 1240, 1754, 150)).ToList(), target,
            new PdfExportOptions(PdfQualityProfile.High, _tr), null, cts.Token));

        Assert.Equal(ExportErrorKind.Cancelled, ex.Kind);
        Assert.Equal("önceki", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(dir, "*.bilgescan-tmp"));
        Assert.False(Directory.Exists(Path.Combine(dir, "work")) && Directory.EnumerateFileSystemEntries(Path.Combine(dir, "work")).Any());
    }

    [Fact]
    public async Task Ocr_progress_covers_all_three_phases()
    {
        var dir = TestPages.NewDir("ocr-progress");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var recognizer = new FakeRecognizer(new OcrPageResult(1240, 1754, []));
        var seen = new List<TransferProgress>();

        await Exporter(dir, recognizer).ExportPdfAsync([Page(jpg, 1240, 1754, 150), Page(jpg, 1240, 1754, 150)],
            Path.Combine(dir, "p.pdf"), new PdfExportOptions(PdfQualityProfile.Balanced, _tr),
            new DirectProgress(seen.Add), TestContext.Current.CancellationToken);

        Assert.All(seen, p => Assert.Equal(6, p.Total));
        Assert.Equal(6, seen.Max(p => p.Done));
    }

    private sealed class DirectProgress(Action<TransferProgress> report) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => report(value);
    }

    private sealed class FakeRecognizer(OcrPageResult result, OcrAvailability? availability = null) : ITextRecognizer
    {
        private int _calls;

        public OcrAvailability Availability { get; } = availability ?? new OcrAvailability(true, true, true);

        public List<int> Rotations { get; } = [];

        public HashSet<int> FailOn { get; } = [];

        public HashSet<string> FailPaths { get; } = [];

        public TimeSpan Delay { get; set; }

        public Action? Started { get; set; }

        public async Task<OcrPageResult?> RecognizeAsync(string imagePath, int displayRotation, OcrOptions options,
            CancellationToken cancellationToken)
        {
            int index;
            lock (Rotations)
            {
                Rotations.Add(displayRotation);
                index = _calls++;
            }

            Started?.Invoke();
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            return FailOn.Contains(index) || FailPaths.Contains(imagePath) ? null : result;
        }
    }
}
