namespace BilgeScan.Core.Documents;

/// <summary>
/// Tanınan bir sözcük: görüntü pikselinde sınır kutusu (sol üst köşe başlangıçlı). / A recognised word with its pixel box.
/// </summary>
public sealed record OcrWord(string Text, int X, int Y, int Width, int Height);

/// <summary>
/// Bir sayfanın OCR sonucu. <see cref="ImageWidth"/>×<see cref="ImageHeight"/>: OCR'ın çalıştığı (kullanıcı döndürmesi
/// uygulanmış, görüntülenen yönde) görüntünün boyutu. Satır sonu işaretleri sözcük sırasındadır.
/// OCR result of one page; boxes are in the displayed (rotation applied) image.
/// </summary>
public sealed record OcrPageResult(int ImageWidth, int ImageHeight, IReadOnlyList<OcrWord> Words);

/// <summary>OCR bileşenlerinin durumu / state of the OCR components.</summary>
public sealed record OcrAvailability(bool EngineFound, bool Turkish, bool English, IReadOnlySet<OcrLanguage>? Additional = null)
{
    public static OcrAvailability None { get; } = new(false, false, false);

    public bool Supports(OcrLanguage language) => EngineFound && language switch
    {
        OcrLanguage.Turkish => Turkish,
        OcrLanguage.English => English,
        OcrLanguage.TurkishEnglish => Turkish && English,
        _ => Additional?.Contains(language) == true,
    };

    /// <summary>Hiç kullanılabilir dil var mı? / is any language usable?</summary>
    public bool AnyLanguage => EngineFound && (Turkish || English || Additional is { Count: > 0 });
}

/// <summary>
/// Yerel, çevrimdışı metin tanıma (Tesseract). Belge içeriği hiçbir zaman ağa gönderilmez (D-065).
/// Local, offline text recognition; document content never leaves the computer.
/// </summary>
public interface ITextRecognizer
{
    OcrAvailability Availability { get; }

    /// <summary>
    /// Görüntü dosyasını tanır; <paramref name="displayRotation"/> (0/90/180/270 saat yönü) tanımadan önce uygulanır.
    /// Sayfada metin yoksa boş sonuç döner; hata durumunda null.
    /// </summary>
    Task<OcrPageResult?> RecognizeAsync(string imagePath, int displayRotation, OcrOptions options,
        CancellationToken cancellationToken);
}

/// <summary>
/// Bir OCR sonucunu düz metne çevirir: sözcük SIRASI motordan geldiği gibi korunur (yeniden okunabilir yerleşim
/// iddiası yoktur); yalnızca satır sonları, art arda gelen sözcüklerin dikey konumuna (geometri) bakılarak eklenir.
/// Converts an OCR result to plain text: word ORDER is kept exactly as the engine returned it (no layout
/// reconstruction is claimed); only line breaks are inserted, based on the vertical position (geometry) of
/// consecutive words.
/// </summary>
public static class OcrTextFormatter
{
    public static string ToText(OcrPageResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Words.Count == 0)
        {
            return string.Empty;
        }

        var lines = GroupLines(result.Words);
        return string.Join(Environment.NewLine, lines.Select(line => string.Join(' ', line.Select(w => w.Text))));
    }

    /// <summary>
    /// Sözcükleri dikey konuma (geometri) göre satırlara gruplar; sözcük SIRASI her satır içinde motordan geldiği
    /// gibi korunur (bkz. <see cref="ToText"/>). Satır geometrisi başka özellikler (ör. tablo tanıma) tarafından
    /// da paylaşılır; OCR yalnızca bir kez çalışır.
    /// Groups words into lines by vertical position (geometry); word order within a line is kept as the engine
    /// returned it. This line geometry is shared by other features (e.g. table recognition) so OCR runs only once.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<OcrWord>> GroupLines(IReadOnlyList<OcrWord> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        var lines = new List<List<OcrWord>>();
        foreach (var word in words)
        {
            var line = lines.Count > 0 ? lines[^1] : null;
            if (line is not null && Math.Abs(word.Y - line[0].Y) <= line[0].Height / 2.0)
            {
                line.Add(word);
            }
            else
            {
                lines.Add([word]);
            }
        }

        return lines;
    }
}
