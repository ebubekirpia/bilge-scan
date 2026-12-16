using BilgeScan.Core.Scanning;
using NAPS2.Images;
using NAPS2.Scan;

namespace BilgeScan.Infrastructure.Naps2;

/// <summary>
/// Bilge Scan tarama ayarlarını NAPS2.Sdk'nın gerçek <see cref="ScanOptions"/> tipine dönüştürür.
/// P002'de <see cref="IScannerService"/> uygulaması bu eşlemeyi kullanacaktır.
/// Maps Bilge Scan settings onto NAPS2.Sdk's real <see cref="ScanOptions"/> type (used by P002).
/// </summary>
/// <remarks>
/// Cihaz (<see cref="ScanOptions.Device"/>) burada atanmaz: <see cref="ScanDevice"/> nesnesi
/// <c>ScanController.GetDeviceList</c> sonucundan gelmelidir.
/// The device is not set here; a <see cref="ScanDevice"/> must come from <c>ScanController.GetDeviceList</c>.
/// </remarks>
public static class Naps2ScanOptionsMapper
{
    public static ScanOptions ToScanOptions(ScanSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new ScanOptions
        {
            Driver = ToDriver(settings.Driver),
            PaperSource = ToPaperSource(settings.PaperSource),
            Dpi = settings.Dpi,
            BitDepth = ToBitDepth(settings.ColorMode),
            PageSize = settings.PaperSize == PaperSizeKind.Custom
                ? new PageSize(settings.CustomWidthMm / 25.4m, settings.CustomHeightMm / 25.4m, PageSizeUnit.Inch)
                : ToPageSize(settings.PaperSize),
            Brightness = Math.Clamp(settings.Brightness, -100, 100) * 10,
            Contrast = Math.Clamp(settings.Contrast, -100, 100) * 10,
            BrightnessContrastAfterScan = settings.SoftwareTone && (settings.Brightness != 0 || settings.Contrast != 0),
        };
    }

    public static Driver ToDriver(ScanDriverKind driver) => driver switch
    {
        ScanDriverKind.Wia => Driver.Wia,
        ScanDriverKind.Twain => Driver.Twain,
        ScanDriverKind.Escl => Driver.Escl,
        ScanDriverKind.Apple => Driver.Apple,
        ScanDriverKind.Sane => Driver.Sane,
        _ => throw new ArgumentOutOfRangeException(nameof(driver), driver, null),
    };

    public static PaperSource ToPaperSource(PaperSourceKind source) => source switch
    {
        PaperSourceKind.Flatbed => PaperSource.Flatbed,
        PaperSourceKind.Feeder => PaperSource.Feeder,
        PaperSourceKind.Duplex => PaperSource.Duplex,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, null),
    };

    public static BitDepth ToBitDepth(ColorModeKind mode) => mode switch
    {
        ColorModeKind.Color => BitDepth.Color,
        ColorModeKind.Grayscale => BitDepth.Grayscale,
        ColorModeKind.BlackAndWhite => BitDepth.BlackAndWhite,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    public static PageSize ToPageSize(PaperSizeKind size) => size switch
    {
        PaperSizeKind.A4 => PageSize.A4,
        PaperSizeKind.A5 => PageSize.A5,
        PaperSizeKind.A3 => PageSize.A3,
        PaperSizeKind.Letter => PageSize.Letter,
        PaperSizeKind.Legal => PageSize.Legal,
        PaperSizeKind.Custom => PageSize.A4, // default dimensions; ToScanOptions maps the actual custom dimensions.
        _ => throw new ArgumentOutOfRangeException(nameof(size), size, null),
    };
}
