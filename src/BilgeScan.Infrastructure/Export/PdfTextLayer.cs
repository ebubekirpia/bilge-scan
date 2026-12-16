using System.Globalization;
using System.Text;
using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// Belgenin tüm OCR metni için karakter → bayt kodu eşlemesi (en çok 255 farklı karakter; en sık kullanılanlar
/// öncelikli). Görünmez metin katmanının yazı tipi buna göre üretilir.
/// Character → code map for the invisible text font (at most 255 distinct characters).
/// </summary>
internal sealed class OcrFontMap
{
    private readonly Dictionary<char, byte> _codes = [];
    private readonly List<char> _chars = [];

    public OcrFontMap(IEnumerable<OcrPageResult?> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var counts = new Dictionary<char, int>();
        foreach (var page in pages)
        {
            if (page is null)
            {
                continue;
            }

            foreach (var word in page.Words)
            {
                foreach (var c in word.Text.Normalize(NormalizationForm.FormC))
                {
                    if (!char.IsControl(c) && !char.IsSurrogate(c))
                    {
                        counts[c] = counts.GetValueOrDefault(c) + 1;
                    }
                }
            }
        }

        counts[' '] = counts.GetValueOrDefault(' ') + 1;
        foreach (var c in counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(255).Select(p => p.Key))
        {
            _chars.Add(c);
            _codes[c] = (byte)_chars.Count; // 1..255
        }
    }

    public IReadOnlyList<char> Chars => _chars;

    public bool TryGetCode(char c, out byte code) => _codes.TryGetValue(c, out code);
}

/// <summary>
/// OCR sözcüklerinden PDF içerik akışı (görünmez metin, Tr 3) üretir. Sözcük başına tek metin parçası: konum, yön
/// (sayfa döndürmesine göre) ve yatay ölçek sözcüğün kutusuna uyar. Metin aranabilir ve kopyalanabilir; sayfanın
/// görüntüsü değişmez.
/// Builds invisible text (render mode 3) from OCR words, positioned and rotated to the displayed page.
/// </summary>
internal static class PdfTextLayer
{
    /// <summary>Bir glif genişliği (binde bir em) / glyph advance in 1/1000 em.</summary>
    public const int GlyphWidth = 500;

    public static string Build(OcrPageResult page, int rotation, double pageWidthPt, double pageHeightPt, OcrFontMap font)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(font);
        if (page.ImageWidth <= 0 || page.ImageHeight <= 0 || page.Words.Count == 0)
        {
            return string.Empty;
        }

        var r = ((rotation % 360) + 360) % 360;
        var sideways = r % 180 != 0;
        var displayWidthPt = sideways ? pageHeightPt : pageWidthPt;
        var displayHeightPt = sideways ? pageWidthPt : pageHeightPt;
        var sb = new StringBuilder("BT\n3 Tr\n");
        OcrWord? previous = null;
        foreach (var word in page.Words)
        {
            var hex = Encode(word.Text, font);
            if (hex.Length == 0)
            {
                continue;
            }

            var charCount = hex.Length / 2;
            if (previous is not null && SameLine(previous, word) && font.TryGetCode(' ', out var space))
            {
                var gap = Math.Max(1, word.X - (previous.X + previous.Width));
                AppendText(sb, page, r, displayWidthPt, displayHeightPt, pageWidthPt, pageHeightPt, previous.X + previous.Width,
                    previous.Y, gap, previous.Height, previous.Y + previous.Height, $"{space:X2}", 1);
            }

            AppendText(sb, page, r, displayWidthPt, displayHeightPt, pageWidthPt, pageHeightPt, word.X, word.Y, word.Width,
                word.Height, word.Y + word.Height, hex, charCount);
            previous = word;
        }

        sb.Append("ET\n");
        return sb.ToString();
    }

    private static bool SameLine(OcrWord a, OcrWord b) =>
        b.X >= a.X && Math.Abs((b.Y + (b.Height / 2.0)) - (a.Y + (a.Height / 2.0))) < Math.Max(a.Height, b.Height) * 0.5;

    private static string Encode(string text, OcrFontMap font)
    {
        var sb = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormC))
        {
            if (font.TryGetCode(c, out var code))
            {
                sb.Append(code.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return sb.ToString();
    }

    private static void AppendText(StringBuilder sb, OcrPageResult page, int rotation, double displayWidthPt,
        double displayHeightPt, double pageWidthPt, double pageHeightPt, int x, int y, int width, int height,
        int bottom, string hex, int charCount)
    {
        // Taban çizgisi kutunun alt kenarının biraz üstünde (alt uzantı payı) / baseline just above the box bottom
        var baseline = bottom - (height * 0.2);
        var (x0, y0) = ToPdf(page, rotation, pageWidthPt, pageHeightPt, x, baseline);
        var (x1, y1) = ToPdf(page, rotation, pageWidthPt, pageHeightPt, x + width, baseline);
        var length = Math.Sqrt(((x1 - x0) * (x1 - x0)) + ((y1 - y0) * (y1 - y0)));
        if (length < 0.01)
        {
            return;
        }

        var cos = (x1 - x0) / length;
        var sin = (y1 - y0) / length;
        var fontSize = Math.Max(1.0, height / (double)page.ImageHeight * displayHeightPt);
        var natural = charCount * (GlyphWidth / 1000.0) * fontSize;
        var scale = Math.Clamp(length / natural * 100.0, 1, 2000);
        _ = displayWidthPt;
        sb.Append(CultureInfo.InvariantCulture,
            $"/F1 {N(fontSize)} Tf {N(scale)} Tz {N(cos)} {N(sin)} {N(-sin)} {N(cos)} {N(x0)} {N(y0)} Tm <{hex}> Tj\n");
    }

    /// <summary>
    /// Görüntülenen (döndürülmüş) görüntüdeki pikseli sayfanın saklanan yönündeki PDF noktasına çevirir.
    /// Maps a displayed-image pixel to PDF user space of the stored page.
    /// </summary>
    internal static (double X, double Y) ToPdf(OcrPageResult page, int rotation, double pageWidthPt, double pageHeightPt,
        double px, double py)
    {
        var u = px / page.ImageWidth;
        var v = py / page.ImageHeight;
        var (p, q) = rotation switch
        {
            90 => (v, 1 - u),
            180 => (1 - u, 1 - v),
            270 => (1 - v, u),
            _ => (u, v),
        };
        return (p * pageWidthPt, (1 - q) * pageHeightPt);
    }

    private static string N(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
