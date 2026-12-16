using NAPS2.Images;
using NAPS2.Images.Gdi;

namespace BilgeScan.Infrastructure.Naps2;

/// <summary>
/// Platforma özgü NAPS2 görüntü bağlamı (D-044, OI-01). Windows'ta GDI+ (<see cref="GdiImageContext"/>) kullanılır:
/// arayüzün çizim yığını (Avalonia + SkiaSharp 3.x) etkilenmez. Taranan sayfalar dosyaya yazılır; önizleme bu
/// dosyaları Avalonia ile okur, yani iki motor birbirine bağlı değildir. macOS (P010) için Skia veya Mac bağlamı
/// burada eklenecek; ortak çekirdek değişmez.
/// Platform-specific NAPS2 image context. Windows uses GDI+, leaving the UI's SkiaSharp untouched.
/// </summary>
public static class ImageContextFactory
{
    /// <summary>Bu platformda tarama görüntü bağlamı var mı? / is scanning supported on this platform?</summary>
    public static bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(7);

    /// <summary>Geçerli platform için bağlamı oluşturur; desteklenmiyorsa null / null when unsupported.</summary>
    public static ImageContext? CreateForCurrentPlatform() =>
        OperatingSystem.IsWindowsVersionAtLeast(7) ? CreateWindows() : null;

    [System.Runtime.Versioning.SupportedOSPlatform("windows7.0")]
    private static GdiImageContext CreateWindows() => new();
}
