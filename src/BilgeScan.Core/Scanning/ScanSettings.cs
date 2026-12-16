namespace BilgeScan.Core.Scanning;

/// <summary>
/// Kullanıcının seçtiği tarama ayarları. Değişmez (immutable) kayıttır; tarama profili ve
/// "son kullanılan ayarlar" bu tipi saklar.
/// User-selected scan settings (immutable). Stored by scan profiles and "last used settings".
/// </summary>
public sealed record ScanSettings
{
    public ScanDriverKind Driver { get; set; } = ScanDriverKind.Wia;

    /// <summary>Seçili cihazın sürücüye özgü kimliği; seçim yoksa null. / Driver-specific device id.</summary>
    public string? DeviceId { get; set; }

    public PaperSourceKind PaperSource { get; set; } = PaperSourceKind.Flatbed;

    public int Dpi { get; set; } = ScanOptionsCatalog.DefaultDpi;

    public ColorModeKind ColorMode { get; set; } = ColorModeKind.Color;

    public PaperSizeKind PaperSize { get; set; } = PaperSizeKind.A4;
    public bool UseCustomDpi { get; set; }
    public decimal CustomWidthMm { get; set; } = 210;
    public decimal CustomHeightMm { get; set; } = 297;
    public int Brightness { get; set; }
    public int Contrast { get; set; }
    public bool SoftwareTone { get; set; } = true;

    /// <summary>Platform için varsayılan ayarlar / platform defaults.</summary>
    public static ScanSettings DefaultFor(PlatformKind platform) =>
        new() { Driver = ScanDriverCatalog.DefaultDriverFor(platform) };

    /// <summary>
    /// Geçersiz değerleri (desteklenmeyen sürücü, aralık dışı DPI vb.) güvenli varsayılanlara çeker.
    /// Ayar dosyası elle bozulmuş veya başka platformdan taşınmış olabilir.
    /// Coerces invalid values to safe defaults (settings may be hand-edited or copied across platforms).
    /// </summary>
    public ScanSettings Normalize(PlatformKind platform)
    {
        var drivers = ScanDriverCatalog.ForPlatform(platform);
        var driver = drivers.Contains(Driver) ? Driver : ScanDriverCatalog.DefaultDriverFor(platform);
        return this with
        {
            Driver = driver,
            DeviceId = driver == Driver ? DeviceId : null,
            PaperSource = Enum.IsDefined(PaperSource) ? PaperSource : PaperSourceKind.Flatbed,
            Dpi = UseCustomDpi ? Math.Clamp(Dpi, 50, 2400) : ScanOptionsCatalog.NearestSupportedDpi(Dpi),
            CustomWidthMm = Math.Clamp(CustomWidthMm, 10, 1000),
            CustomHeightMm = Math.Clamp(CustomHeightMm, 10, 1000),
            Brightness = Math.Clamp(Brightness, -100, 100),
            Contrast = Math.Clamp(Contrast, -100, 100),
            ColorMode = Enum.IsDefined(ColorMode) ? ColorMode : ColorModeKind.Color,
            PaperSize = Enum.IsDefined(PaperSize) ? PaperSize : PaperSizeKind.A4,
        };
    }
}
