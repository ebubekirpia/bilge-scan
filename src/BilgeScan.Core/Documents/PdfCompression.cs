namespace BilgeScan.Core.Documents;

/// <summary>
/// PDF kalite profili (P005). Kullanıcı yalnızca bu üç anlaşılır seçenekten birini seçer; ayrıntılı değerler
/// <see cref="PdfProfiles"/> içindedir ve gerçek ölçümlerle belirlenmiştir.
/// PDF quality profile: three understandable choices; the numbers live in <see cref="PdfProfiles"/>.
/// </summary>
public enum PdfQualityProfile
{
    /// <summary>Küçük dosya: düşük çözünürlüklü JPEG, 4:2:0 renk altörneklemesi / small file.</summary>
    Small,

    /// <summary>Dengeli (varsayılan): metin okunabilirliğini koruyan orta sıkıştırma / balanced (default).</summary>
    Balanced,

    /// <summary>Yüksek kalite: kayıplı yeniden kodlama yok; siyah-beyaz yalnızca kayıpsız / high quality.</summary>
    High,
}

/// <summary>Bir profilin sayısal ayarları / numeric settings of a profile.</summary>
/// <param name="Recompress">false: JPEG sayfalar aynen gömülür / false: JPEG pages are embedded unchanged.</param>
/// <param name="JpegQuality">Yeniden kodlamada JPEG kalitesi (1–100) / JPEG quality when re-encoding.</param>
/// <param name="MaxDpi">Renkli/gri sayfalar için en yüksek çözünürlük; üstündeki sayfa küçültülür / DPI cap.</param>
/// <param name="Subsample420">Renkli sayfalarda 4:2:0 renk altörnekleme / chroma subsampling for colour pages.</param>
public sealed record PdfProfileSpec(bool Recompress, int JpegQuality, int MaxDpi, bool Subsample420);

/// <summary>Profil tablosu. Değerler 'docs/P005' ölçümleriyle belirlenir. / Profile table.</summary>
public static class PdfProfiles
{
    public static PdfQualityProfile Default => PdfQualityProfile.Balanced;

    public static PdfProfileSpec Spec(PdfQualityProfile profile) => profile switch
    {
        PdfQualityProfile.Small => new PdfProfileSpec(true, 60, 150, true),
        PdfQualityProfile.High => new PdfProfileSpec(false, 92, int.MaxValue, false),
        _ => new PdfProfileSpec(true, 75, 200, true),
    };

    public static PdfQualityProfile Normalize(PdfQualityProfile profile) =>
        Enum.IsDefined(profile) ? profile : Default;
}

/// <summary>OCR dili / OCR language selection.</summary>
public enum OcrLanguage
{
    TurkishEnglish,
    Turkish,
    English,
    German,
    French,
    Spanish,
    Italian,
    Russian,
    Arabic,
}

/// <summary>Aranabilir PDF (OCR) seçeneği / searchable PDF option.</summary>
public sealed record OcrOptions(OcrLanguage Language = OcrLanguage.TurkishEnglish)
{
    /// <summary>Tesseract dil kodu: "tur+eng", "tur", "eng" / Tesseract language code.</summary>
    public string TesseractCode => Language switch
    {
        OcrLanguage.Turkish => "tur",
        OcrLanguage.English => "eng",
        OcrLanguage.German => "deu",
        OcrLanguage.French => "fra",
        OcrLanguage.Spanish => "spa",
        OcrLanguage.Italian => "ita",
        OcrLanguage.Russian => "rus",
        OcrLanguage.Arabic => "ara",
        _ => "tur+eng",
    };
}

/// <summary>PDF kaydetme seçenekleri / PDF save options.</summary>
public sealed record PdfExportOptions(PdfQualityProfile Profile = PdfQualityProfile.Balanced, OcrOptions? Ocr = null)
{
    public static PdfExportOptions Default { get; } = new();
}

/// <summary>
/// Kaydetme sonucu: sıkıştırma öncesi (sayfa dosyaları toplamı) ve sonrası (PDF) boyut; çözünürlüğü düşürülen sayfa sayısı
/// ve en düşük çıktı DPI'ı (kullanıcıya gösterilir, gizlenmez).
/// Save result: size before compression (sum of page files) and after (the PDF).
/// </summary>
public sealed record PdfExportResult(long OriginalBytes, long OutputBytes, int OcrPages = 0, int OcrFailedPages = 0,
    int ResampledPages = 0, int MinOutputDpi = 0, int OcrPreservedPages = 0)
{
    /// <summary>Yüzde küçülme (0–100, artış 0 sayılır) / reduction percentage.</summary>
    public int ReductionPercent => OriginalBytes <= 0 || OutputBytes >= OriginalBytes
        ? 0
        : (int)Math.Round((1.0 - ((double)OutputBytes / OriginalBytes)) * 100.0);
}

/// <summary>Boyutu "2,4 MB" biçiminde yazar / formats byte sizes for display.</summary>
public static class ByteSize
{
    public static string Format(long bytes, IFormatProvider? provider = null)
    {
        var culture = provider ?? System.Globalization.CultureInfo.CurrentCulture;
        if (bytes < 1024)
        {
            return string.Create(culture, $"{bytes} B");
        }

        if (bytes < 1024 * 1024)
        {
            return string.Create(culture, $"{bytes / 1024.0:0.#} KB");
        }

        return string.Create(culture, $"{bytes / 1024.0 / 1024.0:0.#} MB");
    }
}
