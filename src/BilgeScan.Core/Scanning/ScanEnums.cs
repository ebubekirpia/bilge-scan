namespace BilgeScan.Core.Scanning;

/// <summary>
/// Tarayıcı bağlantı protokolü (sürücü). NAPS2.Sdk'daki <c>NAPS2.Scan.Driver</c> ile birebir eşlenir,
/// ancak çekirdek katman SDK'ya bağımlı olmasın diye ayrı tanımlanmıştır.
/// Scanner driver / protocol. Maps 1:1 to NAPS2.Sdk's <c>NAPS2.Scan.Driver</c>.
/// </summary>
public enum ScanDriverKind
{
    /// <summary>Windows Image Acquisition (Windows).</summary>
    Wia,

    /// <summary>TWAIN (Windows; 32-bit worker süreci gerekir / needs 32-bit worker).</summary>
    Twain,

    /// <summary>eSCL / AirScan ağ tarayıcıları (tüm platformlar / all platforms).</summary>
    Escl,

    /// <summary>Apple ImageCaptureCore (macOS).</summary>
    Apple,

    /// <summary>SANE (Linux, macOS).</summary>
    Sane,
}

/// <summary>Kağıt kaynağı / paper source.</summary>
public enum PaperSourceKind
{
    /// <summary>Düz yataklı cam / flatbed glass.</summary>
    Flatbed,

    /// <summary>Otomatik belge besleyici (ADF), tek taraflı.</summary>
    Feeder,

    /// <summary>Otomatik belge besleyici, çift taraflı / duplex ADF.</summary>
    Duplex,
}

/// <summary>Renk modu / color mode.</summary>
public enum ColorModeKind
{
    Color,
    Grayscale,
    BlackAndWhite,
}

/// <summary>Kağıt boyutu / paper size.</summary>
public enum PaperSizeKind
{
    A4,
    A5,
    A3,
    Letter,
    Legal,
    Custom,
}

/// <summary>Uygulamanın çalıştığı işletim sistemi ailesi / OS family.</summary>
public enum PlatformKind
{
    Windows,
    MacOS,
    Linux,
}
