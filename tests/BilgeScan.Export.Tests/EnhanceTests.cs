using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Export.Imaging;
using BilgeScan.Infrastructure.Ocr;
using BilgeScan.Infrastructure.Storage;
using SkiaSharp;

namespace BilgeScan.Export.Tests;

/// <summary>P005 görüntü iyileştirme: yapay sayfalar (gerçek belge içeriği yok).</summary>
public class EnhanceTests
{
    private static readonly string[] _lines =
    [
        "FATURA NO 2026-0042 Müşteri: Çağlar Öztürk",
        "Güneş paneli, ışık sensörü ve bağlantı kablosu",
        "Toplam tutar 1.234,56 TL ödeme vadesi 30 gün",
        "Teslimat adresi Atatürk Caddesi 12 Daire 4",
        "Bu sayfa yalnızca sınama amaçlı üretilmiştir",
        "İyileştirme motoru eğrilik ve kenar düzeltir",
    ];

    [Fact]
    public void Background_cleanup_lightens_pale_gray_without_touching_dark_or_colored_pixels()
    {
        byte[] input = [0, 100, 200, 220, 240, 255];
        var gray = new PixelBuffer(input, 6, 1, 1);
        var result = PixelOps.CleanLightBackground(gray, TestContext.Current.CancellationToken);
        Assert.Equal(new byte[] { 0, 100, 200, 235, 255, 255 }, result.Data);
        Assert.Equal(new byte[] { 0, 100, 200, 220, 240, 255 }, input);
        byte[] rgb = [230, 230, 230, 220, 240, 240, 30, 50, 70, 255, 255, 255];
        var color = PixelOps.CleanLightBackground(new PixelBuffer(rgb, 4, 1, 3), TestContext.Current.CancellationToken);
        Assert.Equal(new byte[] { 252, 252, 252, 220, 240, 240, 30, 50, 70, 255, 255, 255 }, color.Data);
        Assert.Equal(4, color.Width);
        Assert.Equal(1, color.Height);
        Assert.False(new EnhanceOptions(BackgroundCleanup: true).IsNoOp);
        Assert.True(new EnhanceOptions().IsNoOp);
    }

    [Fact]
    public void Background_cleanup_honors_cancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => PixelOps.CleanLightBackground(new PixelBuffer([230], 1, 1, 1), cts.Token));
    }

    private static SKBitmap NewBitmap(int w, int h, SKColor fill)
    {
        var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(fill);
        return bmp;
    }

    private static void DrawText(SKBitmap bmp, float x, float y, string[] lines, float size = 44, SKColor? color = null)
    {
        using var canvas = new SKCanvas(bmp);
        using var typeface = SKTypeface.FromFamilyName("DejaVu Sans") ?? SKTypeface.Default;
        using var font = new SKFont(typeface, size);
        using var paint = new SKPaint { Color = color ?? SKColors.Black, IsAntialias = true };
        foreach (var line in lines)
        {
            canvas.DrawText(line, x, y, SKTextAlign.Left, font, paint);
            y += size * 2.3f;
        }
    }

    private static PixelBuffer ToBuffer(SKBitmap bmp)
    {
        var rgb = new byte[bmp.Width * bmp.Height * 3];
        var i = 0;
        for (var y = 0; y < bmp.Height; y++)
        {
            for (var x = 0; x < bmp.Width; x++)
            {
                var c = bmp.GetPixel(x, y);
                rgb[i++] = c.Red;
                rgb[i++] = c.Green;
                rgb[i++] = c.Blue;
            }
        }

        return new PixelBuffer(rgb, bmp.Width, bmp.Height, 3);
    }

    private static string SavePng(SKBitmap bmp, string dir, string name)
    {
        var path = Path.Combine(dir, name);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static SKBitmap Skewed(SKBitmap source, float degrees)
    {
        var result = NewBitmap(source.Width, source.Height, SKColors.White);
        using var canvas = new SKCanvas(result);
        canvas.RotateDegrees(degrees, source.Width / 2f, source.Height / 2f);
        canvas.DrawBitmap(source, 0, 0, new SKSamplingOptions(SKFilterMode.Linear), null);
        return result;
    }

    private static Naps2ImageEnhancer Enhancer(string dir) => new(TestPages.Context, new SessionPageStore(Path.Combine(dir, "oturum")));

    // ------------------------------------------------------------------ ton

    [Fact]
    public void Brightness_and_contrast_change_levels_in_the_right_direction_and_zero_is_identity()
    {
        var page = new PixelBuffer([60, 128, 200], 3, 1, 1);
        Assert.Same(page, PixelOps.Tone(page, 0, 0));
        var brighter = PixelOps.Tone(page, 40, 0);
        Assert.Equal([100, 168, 240], brighter.Data);
        var contrast = PixelOps.Tone(page, 0, 50);
        Assert.True(contrast.Data[0] < 60);
        Assert.Equal(128, contrast.Data[1]);
        Assert.True(contrast.Data[2] > 200);
        var flat = PixelOps.Tone(page, 0, -50);
        Assert.True(flat.Data[0] > 60);
        Assert.True(flat.Data[2] < 200);
        Assert.Equal(255, PixelOps.Tone(new PixelBuffer([250], 1, 1, 1), 100, 100).Data[0]);
    }

    // ------------------------------------------------------------------ eğrilik

    [Theory]
    [InlineData(2.0f)]
    [InlineData(-3.0f)]
    [InlineData(5.5f)]
    public void Skew_is_estimated_within_a_third_of_a_degree_and_corrected(float degrees)
    {
        using var flat = NewBitmap(1654, 2339, SKColors.White);
        DrawText(flat, 150, 250, _lines);
        using var skewed = Skewed(flat, degrees);
        var buffer = ToBuffer(skewed);

        var estimate = PixelOps.EstimateSkew(buffer);
        Assert.Equal(degrees, estimate, 0.35);

        var fixedPage = PixelOps.Deskew(buffer, estimate);
        Assert.Equal(0, PixelOps.EstimateSkew(fixedPage), 0.35);
        Assert.Equal(buffer.Width, fixedPage.Width);
        Assert.Equal(buffer.Height, fixedPage.Height);
    }

    [Fact]
    public void A_straight_page_and_a_blank_page_are_left_alone()
    {
        using var flat = NewBitmap(1654, 2339, SKColors.White);
        Assert.Equal(0, PixelOps.EstimateSkew(ToBuffer(flat)));
        DrawText(flat, 150, 250, _lines);
        Assert.Equal(0, PixelOps.EstimateSkew(ToBuffer(flat)), 0.2);
    }

    [Fact]
    public async Task Deskewing_makes_a_tilted_scan_readable_again_by_the_real_ocr()
    {
        var dir = TestPages.NewDir("enh-ocr");
        var recognizer = TesseractLocator.TryCreate(TestPages.Context, Path.Combine(dir, "ocrwork"));
        Assert.SkipUnless(recognizer?.Availability.Supports(OcrLanguage.TurkishEnglish) == true, "Tesseract yok");
        using var flat = NewBitmap(1654, 2339, SKColors.White);
        DrawText(flat, 150, 250, _lines);
        using var skewed = Skewed(flat, 4f);
        var tilted = SavePng(skewed, dir, "egik.png");

        var enhancer = Enhancer(dir);
        var result = await enhancer.EnhanceAsync(tilted, 200, new EnhanceOptions(Deskew: true), TestContext.Current.CancellationToken);
        Assert.Equal(4.0, result.DeskewDegrees, 0.4);

        var ct = TestContext.Current.CancellationToken;
        var before = await recognizer.RecognizeAsync(tilted, 0, new OcrOptions(), ct);
        var after = await recognizer.RecognizeAsync(result.Path, 0, new OcrOptions(), ct);
        string[] expected = ["FATURA", "2026-0042", "Öztürk", "Güneş", "ışık", "sensörü", "1.234,56", "Atatürk", "Teslimat", "eğrilik"];
        static int Hits(OcrPageResult? r, string[] words) =>
            words.Count(w => r!.Words.Any(x => x.Text.Contains(w, StringComparison.Ordinal)));
        Assert.True(Hits(after, expected) >= Hits(before, expected));
        Assert.True(Hits(after, expected) >= 8, $"deskew sonrası {Hits(after, expected)}/10");
    }

    // ------------------------------------------------------------------ renk kipi

    [Fact]
    public async Task Black_and_white_writes_a_valid_one_bit_png_and_survives_uneven_lighting()
    {
        var dir = TestPages.NewDir("enh-bw");
        using var bmp = NewBitmap(1240, 1754, SKColors.White);
        // Soldan sağa 250 → 140 aydınlatma gradyanı (gölgeli tarama)
        using (var canvas = new SKCanvas(bmp))
        using (var paint = new SKPaint())
        {
            paint.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(1240, 0),
                [new SKColor(250, 250, 250), new SKColor(140, 140, 140)], SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, 1240, 1754, paint);
        }

        DrawText(bmp, 100, 200, _lines, 36, new SKColor(20, 20, 20));
        var source = SavePng(bmp, dir, "golge.png");
        var before = File.ReadAllBytes(source);

        var result = await Enhancer(dir).EnhanceAsync(source, 150, new EnhanceOptions(Mode: EnhanceColorMode.BlackWhite),
            TestContext.Current.CancellationToken);

        Assert.Equal(before, File.ReadAllBytes(source)); // kaynağa dokunulmadı
        Assert.NotEqual(source, result.Path);
        var info = StreamingPdfWriter.ReadPngInfo(result.Path);
        Assert.NotNull(info);
        Assert.Equal(1, info.BitDepth);
        Assert.Equal(1240, info.Width);
        // Arka plan (gradyanın en koyu ucu dahil) beyaz kalır, metin siyah olur
        using var loaded = TestPages.Context.Load(result.Path);
        var px = PixelBuffer.Read(loaded, 0, 0);
        var gray = PixelOps.ToGray(px);
        int Dark(int x0, int x1) => Enumerable.Range(0, 1754).Sum(y => Enumerable.Range(x0, x1 - x0).Count(x => gray.Data[(y * 1240) + x] < 128));
        var rightEmpty = Dark(1100, 1240);
        Assert.True(rightEmpty < 1754 * 140 * 0.02, $"sağ kenar siyaha döndü: {rightEmpty}");
        Assert.InRange(Dark(100, 700), 4000, 400000); // metin var
    }

    [Fact]
    public async Task Grayscale_and_colour_keep_modes_write_jpeg_and_gray_has_one_channel()
    {
        var dir = TestPages.NewDir("enh-gray");
        using var bmp = NewBitmap(800, 1000, new SKColor(255, 250, 240));
        DrawText(bmp, 60, 120, _lines[..3], 36, new SKColor(180, 20, 20));
        var source = SavePng(bmp, dir, "renkli.png");
        var enhancer = Enhancer(dir);

        var gray = await enhancer.EnhanceAsync(source, 200, new EnhanceOptions(Mode: EnhanceColorMode.Grayscale), TestContext.Current.CancellationToken);
        Assert.EndsWith(".jpg", gray.Path, StringComparison.Ordinal);
        Assert.Equal(1, StreamingPdfWriter.ReadJpegInfo(gray.Path)!.Components);

        var color = await enhancer.EnhanceAsync(source, 200, new EnhanceOptions(Brightness: 10), TestContext.Current.CancellationToken);
        Assert.Equal(3, StreamingPdfWriter.ReadJpegInfo(color.Path)!.Components);
        // JFIF yoğunluğu: APP0 baytları 14..17 (x,y yoğunluk) / JFIF density in the APP0 segment
        var head = File.ReadAllBytes(color.Path);
        Assert.Equal(200, (head[14] << 8) | head[15]);
    }

    // ------------------------------------------------------------------ kırpma

    [Fact]
    public void Auto_crop_finds_the_content_on_a_dark_scanner_bed_and_leaves_full_pages_alone()
    {
        using var bmp = NewBitmap(1600, 2200, new SKColor(70, 70, 70));
        using (var canvas = new SKCanvas(bmp))
        using (var paper = new SKPaint { Color = SKColors.White })
        {
            canvas.DrawRect(200, 300, 1000, 1400, paper); // kâğıt
        }

        DrawText(bmp, 240, 380, _lines, 40);
        var box = PixelOps.FindContentBox(ToBuffer(bmp));
        Assert.NotNull(box);
        Assert.InRange(box.Value.Left, 170, 230);
        Assert.InRange(box.Value.Top, 270, 330);
        Assert.InRange(box.Value.Width, 1000, 1070);
        Assert.InRange(box.Value.Height, 1400, 1470);

        using var full = NewBitmap(1600, 2200, SKColors.White);
        DrawText(full, 30, 60, _lines, 40);
        DrawText(full, 30, 1900, _lines, 40);
        Assert.Null(PixelOps.FindContentBox(ToBuffer(full)));

        // Beyaz kâğıdın kendi boş kenar boşlukları kırpılmaz / white margins are never cut
        using var margins = NewBitmap(1600, 2200, SKColors.White);
        DrawText(margins, 400, 800, _lines, 40);
        Assert.Null(PixelOps.FindContentBox(ToBuffer(margins)));
    }

    [Fact]
    public async Task Percent_crop_removes_equal_margins_and_changes_the_page_size()
    {
        var dir = TestPages.NewDir("enh-crop");
        using var bmp = NewBitmap(1000, 1400, SKColors.White);
        DrawText(bmp, 100, 200, _lines[..2], 36);
        var source = SavePng(bmp, dir, "k.png");
        var result = await Enhancer(dir).EnhanceAsync(source, 200, new EnhanceOptions(CropPercent: 10), TestContext.Current.CancellationToken);
        Assert.Equal(800, result.Width);
        Assert.Equal(1120, result.Height);
        Assert.Equal(25, new EnhanceOptions(CropPercent: 99).Normalize().CropPercent);
    }

    // ------------------------------------------------------------------ boş sayfa

    [Fact]
    public void Blank_detection_ignores_scan_noise_and_dust_but_not_real_content()
    {
        var rng = new Random(5);
        using var blank = NewBitmap(1240, 1754, new SKColor(250, 250, 248));
        for (var i = 0; i < 400000; i++)
        {
            var v = (byte)(246 + rng.Next(0, 6));
            blank.SetPixel(rng.Next(1240), rng.Next(1754), new SKColor(v, v, v));
        }

        for (var i = 0; i < 6; i++) // birkaç toz lekesi
        {
            using var canvas = new SKCanvas(blank);
            using var paint = new SKPaint { Color = new SKColor(90, 90, 90) };
            canvas.DrawCircle(rng.Next(100, 1100), rng.Next(100, 1600), 2.5f, paint);
        }

        Assert.True(PixelOps.IsBlank(ToBuffer(blank)));

        using var gray = NewBitmap(1240, 1754, new SKColor(200, 200, 200));
        Assert.True(PixelOps.IsBlank(ToBuffer(gray)));

        using var oneLine = NewBitmap(1240, 1754, SKColors.White);
        DrawText(oneLine, 150, 900, [_lines[0]], 40);
        Assert.False(PixelOps.IsBlank(ToBuffer(oneLine)));

        using var full = NewBitmap(1240, 1754, SKColors.White);
        DrawText(full, 100, 200, _lines, 40);
        Assert.False(PixelOps.IsBlank(ToBuffer(full)));
    }

    // ------------------------------------------------------------------ otomatik boş sayfa adayı (P018A-R1)

    [Fact]
    public void Blank_candidate_detection_accepts_a_genuinely_plain_page()
    {
        using var blank = NewBitmap(1240, 1754, new SKColor(250, 250, 248));
        Assert.True(PixelOps.IsBlankCandidate(ToBuffer(blank), CancellationToken.None));
    }

    [Fact]
    public void Blank_candidate_detection_rejects_a_tiny_mark_right_at_the_edge_that_the_manual_margin_would_miss()
    {
        using var bmp = NewBitmap(1240, 1754, SKColors.White);
        using (var canvas = new SKCanvas(bmp))
        using (var paint = new SKPaint { Color = new SKColor(40, 40, 40) })
        {
            // Elle akışın kenar payı (w/25 ~ %4) içinde kalan küçük bir işaret / inside the manual margin
            canvas.DrawCircle(10, 10, 4, paint);
        }

        var buffer = ToBuffer(bmp);
        Assert.True(PixelOps.IsBlank(buffer)); // elle akış: kenar payı dışında bırakır, hâlâ "boş" sayar (değişmedi)
        Assert.False(PixelOps.IsBlankCandidate(buffer, CancellationToken.None)); // otomatik aday: kenar payı yok
    }

    [Fact]
    public void Blank_candidate_detection_rejects_faint_text_that_the_manual_contrast_threshold_would_miss()
    {
        using var bmp = NewBitmap(1240, 1754, SKColors.White);
        DrawText(bmp, 150, 900, [_lines[0]], 40, new SKColor(225, 225, 225)); // beyaza çok yakın, soluk
        var buffer = ToBuffer(bmp);
        Assert.False(PixelOps.IsBlankCandidate(buffer, CancellationToken.None));
    }

    [Fact]
    public void Blank_candidate_detection_rejects_a_faint_coloured_mark_even_with_low_luminance_contrast()
    {
        using var bmp = NewBitmap(1240, 1754, SKColors.White);
        using (var canvas = new SKCanvas(bmp))
        using (var paint = new SKPaint { Color = new SKColor(255, 250, 120) }) // soluk sarı: parlaklık beyaza yakın
        {
            canvas.DrawRect(500, 700, 120, 60, paint);
        }

        Assert.False(PixelOps.IsBlankCandidate(ToBuffer(bmp), CancellationToken.None));
    }

    [Fact]
    public void Blank_candidate_detection_still_rejects_a_normal_page_of_text()
    {
        using var full = NewBitmap(1240, 1754, SKColors.White);
        DrawText(full, 100, 200, _lines, 40);
        Assert.False(PixelOps.IsBlankCandidate(ToBuffer(full), CancellationToken.None));
    }

    [Fact]
    public void Blank_candidate_detection_honours_cancellation()
    {
        using var blank = NewBitmap(1240, 1754, SKColors.White);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => PixelOps.IsBlankCandidate(ToBuffer(blank), cts.Token));
    }

    [Fact]
    public async Task The_enhancer_exposes_the_conservative_candidate_check_separately_from_the_manual_one()
    {
        var dir = TestPages.NewDir("enh-candidate");
        using var plain = NewBitmap(1240, 1754, SKColors.White);
        var plainPath = SavePng(plain, dir, "duz.png");

        using var faint = NewBitmap(1240, 1754, SKColors.White);
        DrawText(faint, 150, 900, [_lines[0]], 40, new SKColor(225, 225, 225));
        var faintPath = SavePng(faint, dir, "soluk.png");

        var enhancer = Enhancer(dir);
        var ct = TestContext.Current.CancellationToken;
        Assert.True(await enhancer.IsBlankCandidateAsync(plainPath, ct));
        Assert.False(await enhancer.IsBlankCandidateAsync(faintPath, ct));

        // Elle akış aynı soluk sayfayı farklı (daha gevşek) bir eşikle değerlendirebilir; bu test yalnızca ikisinin
        // AYRI yollar olduğunu doğrular, elle akışın davranışını değiştirmez.
        _ = await enhancer.IsBlankAsync(faintPath, ct);
    }

    // ------------------------------------------------------------------ güvenlik

    [Fact]
    public async Task Cancelling_leaves_the_source_alone_and_writes_nothing()
    {
        var dir = TestPages.NewDir("enh-cancel");
        using var bmp = NewBitmap(600, 800, SKColors.White);
        var source = SavePng(bmp, dir, "a.png");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Enhancer(dir).EnhanceAsync(source, 200, new EnhanceOptions(Mode: EnhanceColorMode.BlackWhite), cts.Token));
        var session = Path.Combine(dir, "oturum");
        Assert.False(Directory.Exists(session) && Directory.EnumerateFiles(session, "*", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public async Task An_unreadable_source_fails_with_a_clear_exception()
    {
        var dir = TestPages.NewDir("enh-bad");
        var bad = Path.Combine(dir, "bozuk.png");
        File.WriteAllText(bad, "bu bir resim değil");
        await Assert.ThrowsAsync<EnhanceFailedException>(() =>
            Enhancer(dir).EnhanceAsync(bad, 200, new EnhanceOptions(Brightness: 5), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Options_are_normalised_and_noop_is_detected()
    {
        Assert.True(new EnhanceOptions().IsNoOp);
        Assert.False(new EnhanceOptions(Deskew: true).IsNoOp);
        var n = new EnhanceOptions(Brightness: 500, Contrast: -500).Normalize();
        Assert.Equal(100, n.Brightness);
        Assert.Equal(-100, n.Contrast);
    }

    [Fact]
    public async Task Manual_crop_box_and_reduced_preview_use_the_same_pipeline()
    {
        var dir = TestPages.NewDir("enh-box");
        using var bmp = NewBitmap(1000, 1400, SKColors.White);
        DrawText(bmp, 100, 200, _lines[..2], 36);
        var source = SavePng(bmp, dir, "b.png");
        var enhancer = Enhancer(dir);
        var options = new EnhanceOptions(Box: new CropBox(0.1, 0.2, 0.6, 0.7));
        Assert.False(options.IsNoOp);

        var full = await enhancer.EnhanceAsync(source, 200, options, TestContext.Current.CancellationToken);
        Assert.Equal(500, full.Width);
        Assert.Equal(700, full.Height);

        var small = await enhancer.PreviewAsync(source, 200, options, 700, TestContext.Current.CancellationToken);
        Assert.InRange(small.Width, 249, 251); // 1000x1400 -> 500x700 -> kutu 0.5 x 0.5
        Assert.InRange(small.Height, 349, 351);
        Assert.True(File.Exists(source)); // özgün dosyaya dokunulmaz
    }

    [Fact]
    public void Crop_boxes_are_normalised_and_unusable_boxes_do_nothing()
    {
        Assert.Null(new CropBox(0, 0, 1, 1).Normalize());
        Assert.Null(new CropBox(0.5, 0.5, 0.51, 0.9).Normalize()); // çok dar
        Assert.Null(new CropBox(double.NaN, 0, 1, 1).Normalize());
        var clamped = new CropBox(-0.3, 0.1, 1.4, 0.9).Normalize();
        Assert.Equal(new CropBox(0, 0.1, 1, 0.9), clamped);
        Assert.True(new EnhanceOptions(Box: new CropBox(0, 0, 1, 1)).IsNoOp);
        Assert.Null(new EnhanceOptions(Box: new CropBox(0.9, 0.9, 0.91, 0.91)).Normalize().Box);
    }
}
