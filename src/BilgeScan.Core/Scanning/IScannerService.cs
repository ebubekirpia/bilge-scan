namespace BilgeScan.Core.Scanning;

/// <summary>
/// Uygulama ile tarama altyapısı (NAPS2.Sdk) arasındaki sınır. Gerçek uygulama:
/// <c>BilgeScan.Infrastructure.Naps2.Naps2ScannerService</c> (P002).
/// The boundary between the app and the scanning backend (NAPS2.Sdk implementation in Infrastructure).
/// </summary>
/// <remarks>
/// Tasarım kuralları / design rules:
/// <list type="bullet">
/// <item>Taranan sayfalar bellekte değil, oturum klasöründe dosya olarak döner (RAM kontrolü).</item>
/// <item>Tüm çağrılar iptal edilebilir ve UI thread'ini bloke etmez.</item>
/// <item>Sürücü hataları <see cref="ScanFailedException"/> olarak, kullanıcıya gösterilebilir kodla iletilir.</item>
/// </list>
/// </remarks>
public interface IScannerService
{
    /// <summary>Bu platformda kullanılabilen sürücüler / drivers available on this platform.</summary>
    IReadOnlyList<ScanDriverKind> SupportedDrivers { get; }

    Task<IReadOnlyList<ScanDeviceInfo>> GetDevicesAsync(ScanDriverKind driver, CancellationToken cancellationToken);

    /// <summary>
    /// Cihazın gerçek yetenekleri (kaynak, çözünürlük, renk, kâğıt). Sürücü bildiremiyorsa null döner;
    /// bu durumda arayüz hiçbir seçeneği "destekleniyor" diye işaretlemez.
    /// Real device capabilities; null when the driver cannot report them.
    /// </summary>
    Task<ScanDeviceCapabilities?> GetCapabilitiesAsync(ScanDeviceInfo device, CancellationToken cancellationToken);

    /// <summary>
    /// Taramayı başlatır; her sayfa tamamlandıkça döner. İptal edildiğinde o ana kadar alınan sayfalar korunur.
    /// Starts scanning; yields each page as it completes.
    /// </summary>
    IAsyncEnumerable<ScannedPage> ScanAsync(
        ScanSettings settings,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken);
}

/// <summary>
/// Bulunan tarayıcı. <paramref name="ConnectionUri"/> yalnızca ağ (eSCL) cihazlarında doludur.
/// Discovered device; ConnectionUri is set for network (eSCL) devices only.
/// </summary>
public sealed record ScanDeviceInfo(ScanDriverKind Driver, string Id, string Name, string? ConnectionUri = null)
{
    /// <summary>Arayüzde gösterilen ad: "Canon LiDE 300 · WIA" / display name with the protocol.</summary>
    public string DisplayName => $"{Name} · {Driver.ToString().ToUpperInvariant()}";

    /// <summary>
    /// Kamera/web kamerası gibi görünen cihaz (fiziksel tarayıcı değil). Karşılama ve otomatik seçimde fiziksel
    /// tarayıcılara öncelik verilir; kullanıcı yine de listeden kamerayı seçebilir (P007B).
    /// A webcam/camera-like device; physical scanners are preferred for automatic selection.
    /// </summary>
    public bool IsCameraLike => Name.Contains("camera", StringComparison.OrdinalIgnoreCase)
                                || Name.Contains("kamera", StringComparison.OrdinalIgnoreCase)
                                || Name.Contains("webcam", StringComparison.OrdinalIgnoreCase)
                                || Name.Contains("web cam", StringComparison.OrdinalIgnoreCase)
                                || Name.Contains("video", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Cihazın bildirdiği yetenekler. Boş liste "bilinmiyor" değil "desteklenmiyor" demektir; sürücü hiç bilgi
/// vermezse <see cref="IScannerService.GetCapabilitiesAsync"/> null döner.
/// Capabilities reported by the device. Empty lists mean "not supported".
/// </summary>
public sealed record ScanDeviceCapabilities(
    IReadOnlyList<PaperSourceKind> PaperSources,
    IReadOnlyList<int> Dpis,
    IReadOnlyList<ColorModeKind> ColorModes,
    IReadOnlyList<PaperSizeKind> PaperSizes,
    string? Manufacturer = null,
    string? Model = null)
{
    public bool Supports(PaperSourceKind source) => PaperSources.Contains(source);

    public bool Supports(ColorModeKind mode) => ColorModes.Count == 0 || ColorModes.Contains(mode);

    public bool SupportsDpi(int dpi) => Dpis.Count == 0 || Dpis.Contains(dpi);

    public bool Supports(PaperSizeKind size) => size == PaperSizeKind.Custom || PaperSizes.Count == 0 || PaperSizes.Contains(size);

    /// <summary>Ayarları cihazın desteklediği en yakın değerlere çeker / coerces settings to supported values.</summary>
    public ScanSettings Coerce(ScanSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var source = PaperSources.Count == 0 || Supports(settings.PaperSource) ? settings.PaperSource : PaperSources[0];
        var dpi = settings.UseCustomDpi || SupportsDpi(settings.Dpi)
            ? settings.Dpi
            : Dpis.OrderBy(d => Math.Abs(d - settings.Dpi)).ThenBy(d => d).First();
        var color = Supports(settings.ColorMode) ? settings.ColorMode : ColorModes[0];
        var size = Supports(settings.PaperSize) ? settings.PaperSize : PaperSizes[0];
        return settings with { PaperSource = source, Dpi = dpi, UseCustomDpi = settings.UseCustomDpi || !ScanOptionsCatalog.DpiValues.Contains(dpi), ColorMode = color, PaperSize = size };
    }
}

/// <summary>
/// Taranmış tek sayfa. Görüntü, oturum klasöründeki bir dosyadır; küçük resim ayrı üretilir.
/// One scanned page, stored as a file in the session folder; the thumbnail is produced separately.
/// </summary>
public sealed record ScannedPage(string ImagePath, int PixelWidth, int PixelHeight, int Dpi);

/// <summary>İlerleme bilgisi / progress report.</summary>
public sealed record ScanProgress(int PageNumber, double PageFraction);

/// <summary>Kullanıcıya anlaşılır mesaj gösterilebilecek tarama hata türleri.</summary>
public enum ScanErrorKind
{
    NoDevicesFound,

    /// <summary>Cihaz kapalı veya bağlantı kesildi / device off or disconnected.</summary>
    DeviceOffline,
    FeederEmpty,
    PaperJam,
    DeviceBusy,

    /// <summary>Kapak açık / cover open.</summary>
    CoverOpen,
    Cancelled,

    /// <summary>Sürücü hatası / driver error.</summary>
    DriverError,

    /// <summary>Cihaz bu ayarı desteklemiyor / unsupported setting.</summary>
    UnsupportedSetting,

    /// <summary>Taranan sayfa diske yazılamadı / page could not be written.</summary>
    StorageError,
    Unknown,
}

/// <summary>
/// Tarama hatası. Mesaj alanına belge içeriği veya dosya yolu yazılmaz (gizlilik).
/// Scan failure. Never carries document content or file paths (privacy).
/// </summary>
public sealed class ScanFailedException : Exception
{
    public ScanFailedException()
    {
    }

    public ScanFailedException(string message)
        : base(message)
    {
    }

    public ScanFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ScanFailedException(ScanErrorKind kind, Exception? innerException = null)
        : base(kind.ToString(), innerException)
    {
        Kind = kind;
    }

    public ScanErrorKind Kind { get; } = ScanErrorKind.Unknown;
}
