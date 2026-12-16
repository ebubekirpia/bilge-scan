using System.Globalization;
using System.Text;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Ocr;
using SkiaSharp;

namespace BilgeScan.Export.Tests;

/// <summary>
/// P005 okunabilirlik ve OCR doğruluğu: **yapay referans belge** (gerçek belge değil; metin testin içinde bilinir).
/// Küçük yazı, seri numarası ve Code 39 çubuk kod; Yüksek/Dengeli/Küçük profillerde PDF'ten çıkan görüntüden OCR ve çubuk kod
/// çözümü. Sonuçlar BILGESCAN_READ_OUT dosyasına yazılır (yalnızca sayılar; yapay metin zaten bilinir).
/// Synthetic reference document; measures OCR error rate and barcode decodability per quality profile.
/// </summary>
public class ReadabilityTests
{
    private const int Width = 2480; // A4, 300 DPI
    private const int Height = 3507;

    // (nokta boyutu, satırlar) / (point size, lines)
    private static readonly (double Points, string[] Lines)[] _blocks =
    [
        (12, ["Şebeke bağlantısı çıktısı: İğdır ve Çanakkale ölçüm değerleri", "Toplam tutar 1.250,75 TL, vergi oranı %20, tarih 08.12.2026"]),
        (9, ["Üretici: Güneş Öğütücü Sanayi A.Ş. — Şişli, İstanbul 34394", "Garanti süresi on iki ay; servis hattı 0 212 555 01 23"]),
        (7, ["Seri No: A7K9-3F2Q-8M41  Parti: 20261208-KB  Model: BX-1510/TR", "Cihaz kimliği 356938035643809 ve ürün kodu 8690123456789"]),
        (6, ["S/N 4F7K-92QX-L0M3 · MAC 3C:52:A1:9F:07:D4 · Rev. 2.1b · Üretim 12/2026"]),
    ];

    private static readonly string[] _barcodeTexts = ["A7K93F2Q", "BX1510"];
    private static readonly int[] _barcodeModules = [4, 2]; // dar çubuk genişliği piksel (300 DPI'da 0,34 / 0,17 mm)

    [Fact]
    public async Task Measure_ocr_accuracy_and_small_print_readability_per_profile()
    {
        var work = TestPages.NewDir("readability");
        var recognizer = TesseractLocator.TryCreate(TestPages.Context, Path.Combine(work, "ocr"));
        Assert.SkipUnless(recognizer?.Availability.Supports(OcrLanguage.TurkishEnglish) == true, "OCR bileşenleri yok");
        var ct = TestContext.Current.CancellationToken;
        var outPath = Environment.GetEnvironmentVariable("BILGESCAN_READ_OUT") ?? Path.Combine(Path.GetTempPath(), "bilgescan-okunabilirlik.txt");
        var report = new StringBuilder();

        var (jpg, ranges, bars) = RenderReferencePage(work);
        var exporter = new Naps2DocumentExporter(TestPages.Context, Path.Combine(work, "w"), recognizer);
        var page = new ExportPage(jpg, Width, Height, 300, 0, null);

        // 1) OCR doğruluğu: özgün tarama, üç dil seçeneği / accuracy on the original scan per language option
        foreach (var language in new[] { OcrLanguage.TurkishEnglish, OcrLanguage.Turkish, OcrLanguage.English })
        {
            var result = await recognizer!.RecognizeAsync(jpg, 0, new OcrOptions(language), ct);
            Assert.NotNull(result);
            report.AppendLine(CultureInfo.InvariantCulture, $"dogruluk dil={language} {Cer(result, ranges, 1.0)}");
            if (language == OcrLanguage.TurkishEnglish)
            {
                Assert.True(BlockCer(result, ranges, 0, 1.0) < 0.10, "12 pt Türkçe+İngilizce CER < %10 olmalı");
            }
        }

        // 2) Profil başına: PDF'teki görüntüden OCR ve çubuk kod / per profile: OCR and barcode from the embedded image
        foreach (var profile in new[] { PdfQualityProfile.High, PdfQualityProfile.Balanced, PdfQualityProfile.Small })
        {
            var pdf = Path.Combine(work, profile + ".pdf");
            var export = await exporter.ExportPdfAsync([page], pdf, new PdfExportOptions(profile), null, ct);
            var image = PdfInspector.Read(pdf)[0].Images[0];
            var embedded = Path.Combine(work, profile + "-gomulu.jpg");
            File.WriteAllBytes(embedded, image.Raw);
            var scale = (double)image.Width / Width;
            var result = await recognizer!.RecognizeAsync(embedded, 0, new OcrOptions(OcrLanguage.TurkishEnglish), ct);
            Assert.NotNull(result);
            report.AppendLine(CultureInfo.InvariantCulture,
                $"profil={profile} piksel={image.Width}x{image.Height} dpi={(int)Math.Round(300 * scale)} pdf-bayt={export.OutputBytes} yeniden-ornek={export.ResampledPages} {Cer(result, ranges, scale)}");

            using var decoded = SKBitmap.Decode(image.Raw);
            var line = new StringBuilder("  cubuk-kod");
            for (var i = 0; i < bars.Count; i++)
            {
                var text = Code39.Decode(decoded, bars[i].Rect, scale);
                var ok = string.Equals(text, bars[i].Text, StringComparison.Ordinal);
                line.Append(CultureInfo.InvariantCulture, $" modul={bars[i].Module}px:{(ok ? "OKUNDU" : "OKUNAMADI")}");
                if (profile == PdfQualityProfile.High)
                {
                    Assert.True(ok, $"Yüksek kalitede çubuk kod okunmalı (modül {bars[i].Module})");
                }
            }

            report.AppendLine(line.ToString());
        }

        File.WriteAllText(outPath, report.ToString());
        Directory.Delete(work, recursive: true);
    }

    // ------------------------------------------------------------------ yapay sayfa

    private sealed record Bar(string Text, int Module, SKRectI Rect);

    private static (string Jpg, List<(int Top, int Bottom, string Text)> Ranges, List<Bar> Bars) RenderReferencePage(string dir)
    {
        var path = Path.Combine(dir, "referans.jpg");
        var ranges = new List<(int, int, string)>();
        var bars = new List<Bar>();
        using var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var typeface = SKTypeface.FromFamilyName("Arial") ?? SKTypeface.FromFamilyName("DejaVu Sans") ?? SKTypeface.Default;
            using var paint = new SKPaint { Color = new SKColor(25, 25, 25), IsAntialias = true };
            var y = 220f;
            foreach (var (points, lines) in _blocks)
            {
                using var font = new SKFont(typeface, (float)(points * 300 / 72.0));
                var top = (int)(y - font.Size);
                foreach (var line in lines)
                {
                    canvas.DrawText(line, 200, y, SKTextAlign.Left, font, paint);
                    y += font.Size * 1.8f;
                }

                ranges.Add((top, (int)(y - font.Size * 0.6f), string.Join(' ', lines)));
                y += 80;
            }

            y += 60;
            for (var i = 0; i < _barcodeTexts.Length; i++)
            {
                var module = _barcodeModules[i];
                var (rect, _) = Code39.Draw(canvas, _barcodeTexts[i], 200, (int)y, module, 140);
                bars.Add(new Bar(_barcodeTexts[i], module, rect));
                y += 240;
            }
        }

        // Tarayıcı gibi: JPEG kalite 92, 300 DPI / like a scanner: JPEG q92 at 300 DPI
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 92);
        File.WriteAllBytes(path, data.ToArray());
        return (path, ranges, bars);
    }

    // ------------------------------------------------------------------ ölçüm

    private static string Cer(OcrPageResult result, List<(int Top, int Bottom, string Text)> ranges, double scale)
    {
        var parts = new List<string>();
        for (var i = 0; i < ranges.Count; i++)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{_blocks[i].Points}pt={BlockCer(result, ranges, i, scale) * 100:0.0}%"));
        }

        return "CER[" + string.Join(' ', parts) + "]";
    }

    private static double BlockCer(OcrPageResult result, List<(int Top, int Bottom, string Text)> ranges, int index, double scale)
    {
        var (top, bottom, reference) = ranges[index];
        var words = result.Words
            .Where(w => w.Y + (w.Height / 2.0) >= top * scale && w.Y + (w.Height / 2.0) <= bottom * scale)
            .Select(w => w.Text.Trim())
            .Where(t => t.Length > 0);
        var recognised = string.Join(' ', words);
        return Levenshtein(reference, recognised) / (double)reference.Length;
    }

    private static int Levenshtein(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            prev[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }

            (prev, cur) = (cur, prev);
        }

        return prev[b.Length];
    }

    /// <summary>
    /// Code 39 çubuk kod çizici ve basit tarama çizgisi çözücü (yalnızca bu ölçüm için; sertifikalı okuyucu değildir).
    /// Her karakter 9 öğe (5 çubuk + 4 boşluk), 3'ü geniş; karakterler arası dar boşluk.
    /// Code 39 encoder and a simple scanline decoder: a structural readability check, not a certified scanner.
    /// </summary>
    private static class Code39
    {
        private static readonly Dictionary<char, string> _patterns = new()
        {
            ['0'] = "nnnwwnwnn", ['1'] = "wnnwnnnnw", ['2'] = "nnwwnnnnw", ['3'] = "wnwwnnnnn", ['4'] = "nnnwwnnnw",
            ['5'] = "wnnwwnnnn", ['6'] = "nnwwwnnnn", ['7'] = "nnnwnnwnw", ['8'] = "wnnwnnwnn", ['9'] = "nnwwnnwnn",
            ['A'] = "wnnnnwnnw", ['B'] = "nnwnnwnnw", ['C'] = "wnwnnwnnn", ['D'] = "nnnnwwnnw", ['E'] = "wnnnwwnnn",
            ['F'] = "nnwnwwnnn", ['G'] = "nnnnnwwnw", ['H'] = "wnnnnwwnn", ['I'] = "nnwnnwwnn", ['J'] = "nnnnwwwnn",
            ['K'] = "wnnnnnnww", ['L'] = "nnwnnnnww", ['M'] = "wnwnnnnwn", ['N'] = "nnnnwnnww", ['O'] = "wnnnwnnwn",
            ['P'] = "nnwnwnnwn", ['Q'] = "nnnnnnwww", ['R'] = "wnnnnnwwn", ['S'] = "nnwnnnwwn", ['T'] = "nnnnwnwwn",
            ['U'] = "wwnnnnnnw", ['V'] = "nwwnnnnnw", ['W'] = "wwwnnnnnn", ['X'] = "nwnnwnnnw", ['Y'] = "wwnnwnnnn",
            ['Z'] = "nwwnwnnnn", ['*'] = "nwnnwnwnn",
        };

        private const double WideRatio = 2.5;

        public static (SKRectI Rect, int Modules) Draw(SKCanvas canvas, string text, int x, int y, int module, int height)
        {
            using var black = new SKPaint { Color = SKColors.Black, IsAntialias = false };
            var cursor = x + (module * 10); // sessiz bölge / quiet zone
            var start = cursor;
            foreach (var ch in "*" + text + "*")
            {
                var pattern = _patterns[ch];
                for (var i = 0; i < 9; i++)
                {
                    var w = (int)Math.Round(pattern[i] == 'w' ? module * WideRatio : module);
                    if (i % 2 == 0)
                    {
                        canvas.DrawRect(cursor, y, w, height, black);
                    }

                    cursor += w;
                }

                cursor += module; // karakter arası boşluk / inter-character gap
            }

            return (new SKRectI(x, y, cursor + (module * 10), y + height), module);
        }

        /// <summary>Çubuk kodun orta satırını okur; çözülemezse <c>null</c> / reads the middle scanline.</summary>
        public static string? Decode(SKBitmap bitmap, SKRectI rect, double scale)
        {
            var row = (int)Math.Round((rect.Top + (rect.Height / 2.0)) * scale);
            var left = (int)Math.Floor(rect.Left * scale);
            var right = Math.Min(bitmap.Width - 1, (int)Math.Ceiling(rect.Right * scale));
            var lum = new List<int>();
            for (var px = left; px <= right; px++)
            {
                var c = bitmap.GetPixel(px, row);
                lum.Add((c.Red * 299 + c.Green * 587 + c.Blue * 114) / 1000);
            }

            var threshold = (lum.Min() + lum.Max()) / 2;
            var runs = new List<(bool Bar, int Length)>();
            foreach (var v in lum)
            {
                var bar = v < threshold;
                if (runs.Count > 0 && runs[^1].Bar == bar)
                {
                    runs[^1] = (bar, runs[^1].Length + 1);
                }
                else
                {
                    runs.Add((bar, 1));
                }
            }

            // baştaki ve sondaki boşluk koşularını at / drop leading and trailing space runs
            while (runs.Count > 0 && !runs[0].Bar)
            {
                runs.RemoveAt(0);
            }

            while (runs.Count > 0 && !runs[^1].Bar)
            {
                runs.RemoveAt(runs.Count - 1);
            }

            // karakter başına 9 öğe + 1 ayraç boşluğu / 9 elements per character plus one separator gap
            if (runs.Count % 10 != 9)
            {
                return null;
            }

            var sb = new StringBuilder();
            for (var i = 0; i + 9 <= runs.Count; i += 10)
            {
                var lengths = runs.Skip(i).Take(9).Select(r => r.Length).ToArray();
                var mid = (lengths.Min() + lengths.Max()) / 2.0;
                var pattern = new string(lengths.Select(l => l > mid ? 'w' : 'n').ToArray());
                var found = _patterns.FirstOrDefault(p => p.Value == pattern);
                if (found.Value is null)
                {
                    return null;
                }

                sb.Append(found.Key);
            }

            var decoded = sb.ToString();
            return decoded.Length >= 3 && decoded[0] == '*' && decoded[^1] == '*' ? decoded[1..^1] : null;
        }
    }
}
