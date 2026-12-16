namespace BilgeScan.Core.Documents;

/// <summary>Renk kipi dönüşümü / colour-mode conversion.</summary>
public enum EnhanceColorMode
{
    /// <summary>Renkleri koru / keep as is.</summary>
    Keep,

    /// <summary>Gri tonlama / grayscale.</summary>
    Grayscale,

    /// <summary>Siyah-beyaz (uyarlamalı eşik) / black and white (adaptive threshold).</summary>
    BlackWhite,
}

/// <summary>
/// Elle kırpma dikdörtgeni: sonuç görüntüsünün (eğrilik ve otomatik kırpma sonrası) kenarlarından 0–1 oranları.
/// Manual crop rectangle as fractions (0–1) of the image after deskew and auto-crop.
/// </summary>
public sealed record CropBox(double Left, double Top, double Right, double Bottom)
{
    /// <summary>Her yönde en az bu oran kalmalı / the box must keep at least this fraction in each direction.</summary>
    public const double MinSize = 0.02;

    public static CropBox Full { get; } = new(0, 0, 1, 1);

    public bool IsFull => Left <= 0 && Top <= 0 && Right >= 1 && Bottom >= 1;

    /// <summary>Geçerli aralığa getirir; kullanılamaz kutu için null. / clamps into range; null if unusable.</summary>
    public CropBox? Normalize()
    {
        if (double.IsNaN(Left + Top + Right + Bottom) || double.IsInfinity(Left + Top + Right + Bottom))
        {
            return null;
        }

        var l = Math.Clamp(Left, 0, 1);
        var t = Math.Clamp(Top, 0, 1);
        var r = Math.Clamp(Right, 0, 1);
        var b = Math.Clamp(Bottom, 0, 1);
        if (r - l < MinSize || b - t < MinSize)
        {
            return null;
        }

        var box = new CropBox(l, t, r, b);
        return box.IsFull ? null : box;
    }
}

/// <summary>
/// Görüntü iyileştirme seçenekleri: parlaklık/kontrast (−100…100), renk kipi, eğrilik düzeltme, otomatik ve elle
/// (kenarlardan yüzde) kırpma. Yalnızca belge taraması iyileştirmesi; fotoğraf düzenleyici değildir.
/// Image enhancement options for scanned documents (not a photo editor).
/// </summary>
public sealed record EnhanceOptions(
    int Brightness = 0,
    int Contrast = 0,
    EnhanceColorMode Mode = EnhanceColorMode.Keep,
    bool Deskew = false,
    bool AutoCrop = false,
    int CropPercent = 0,
    CropBox? Box = null,
    bool BackgroundCleanup = false,
    DocumentQuad? Perspective = null,
    IReadOnlyList<PrivacyRegion>? Privacy = null, double RotationDegrees = 0)
{
    public const int MaxCropPercent = 25;

    /// <summary>Hiçbir şey yapmıyorsa true / true when nothing would change.</summary>
    public bool IsNoOp => Brightness == 0 && Contrast == 0 && Mode == EnhanceColorMode.Keep && !Deskew && !AutoCrop
                          && CropPercent == 0 && Box?.Normalize() is null && !BackgroundCleanup && Perspective is null && (Privacy is null || Privacy.Count == 0) && RotationDegrees == 0;

    public EnhanceOptions Normalize() => this with
    {
        Brightness = Math.Clamp(Brightness, -100, 100),
        Contrast = Math.Clamp(Contrast, -100, 100),
        Mode = Enum.IsDefined(Mode) ? Mode : EnhanceColorMode.Keep,
        CropPercent = Math.Clamp(CropPercent, 0, MaxCropPercent),
        Box = Box?.Normalize(),
        RotationDegrees = double.IsFinite(RotationDegrees) ? Math.Clamp(Math.Round(RotationDegrees, 1), -45, 45) : 0,
    };
}

/// <summary>İyileştirilmiş sayfa: yeni dosya, boyut ve düzeltilen eğrilik (derece, 0 = düzeltilmedi).</summary>
public sealed record EnhancedImage(string Path, int Width, int Height, double DeskewDegrees);

/// <summary>
/// Sayfa iyileştirme ve boş sayfa algılama. Kaynak dosyaya asla yazılmaz; sonuç oturum klasöründe yeni bir dosyadır.
/// Page enhancement and blank-page detection; the source file is never modified.
/// </summary>
public interface IImageEnhancer
{
    bool SupportsPageSplit => false;
    bool SupportsBarcodeRecognition => false;

    Task<IReadOnlyList<BarcodeValue>> RecognizeBarcodesAsync(string sourcePath, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    Task<(EnhancedImage First, EnhancedImage Second)> SplitPageAsync(string sourcePath, double dpi,
        int rotation, bool vertical, double fraction, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    Task<DocumentQuad?> DetectDocumentAsync(string sourcePath, CancellationToken cancellationToken) =>
        Task.FromResult<DocumentQuad?>(null);

    Task<EnhancedImage> EnhanceAsync(string sourcePath, double dpi, EnhanceOptions options,
        CancellationToken cancellationToken);

    /// <summary>
    /// P018A-R2: tarama sırasında ANINDA uygulanan otomatik düzeltme için ayrı giriş noktası. Sonucu, kurtarma
    /// yedek taramasında bağımsız bir sayfa olarak ASLA fark edilmeyecek bir dosyaya yazan motorlar (gerçek
    /// <c>Naps2ImageEnhancer</c>) burada geçersiz kılar; böyle bir ayrımı olmayan motorlar (ör. test sahtesi)
    /// varsayılan olarak <see cref="EnhanceAsync"/>'e düşer — çökme güvenliği davranışı yalnızca gerçek motorda
    /// gözlemlenebilir, sahte motorda gözlemlenemez.
    /// Separate entry point for the correction applied live during scanning. Engines that write to a file the
    /// recovery fallback scan can never mistake for an independent page (the real <c>Naps2ImageEnhancer</c>)
    /// override this; engines without such a distinction (e.g. the test fake) fall back to <see cref="EnhanceAsync"/>
    /// — the crash-safety behaviour is only observable through the real engine, not the fake.
    /// </summary>
    Task<EnhancedImage> EnhanceForAutoCorrectionAsync(string sourcePath, double dpi, EnhanceOptions options,
        CancellationToken cancellationToken) => EnhanceAsync(sourcePath, dpi, options, cancellationToken);

    /// <summary>
    /// Düzenleme görünümü için küçültülmüş (en uzun kenar <paramref name="maxSide"/>) önizleme dosyası üretir; aynı işlem
    /// hattını kullanır. Çağıran dosyayı okuduktan sonra siler. Varsayılan: tam çözünürlüklü işlem.
    /// Reduced-size preview for the editor, using the same pipeline; the caller deletes the file after reading it.
    /// </summary>
    Task<EnhancedImage> PreviewAsync(string sourcePath, double dpi, EnhanceOptions options, int maxSide,
        CancellationToken cancellationToken) => EnhanceAsync(sourcePath, dpi, options, cancellationToken);

    /// <summary>Sayfa (neredeyse) boş mu? Elle "boş sayfaları bul" akışı için / is the page (nearly) blank?</summary>
    Task<bool> IsBlankAsync(string sourcePath, CancellationToken cancellationToken);

    /// <summary>
    /// P018A-R1: profil ayarıyla otomatik boş sayfa ADAYI işaretleme için ayrı, çok daha tutucu bir denetim.
    /// Varsayılan uygulama <see cref="IsBlankAsync"/>'e düşer; gerçek motor kendi tutucu yolunu kullanır (bkz.
    /// <c>PixelOps.IsBlankCandidate</c>). Hiçbir sonuç otomatik silme/dışlama anlamına gelmez.
    /// Dedicated, much more conservative check for automatic blank-page CANDIDATE flagging. The default
    /// implementation falls back to <see cref="IsBlankAsync"/>; the real engine uses its own conservative path.
    /// Never implies automatic deletion or exclusion.
    /// </summary>
    Task<bool> IsBlankCandidateAsync(string sourcePath, CancellationToken cancellationToken) =>
        IsBlankAsync(sourcePath, cancellationToken);
}

/// <summary>İyileştirme hatası / enhancement failure.</summary>
public sealed class EnhanceFailedException : Exception
{
    public EnhanceFailedException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}
