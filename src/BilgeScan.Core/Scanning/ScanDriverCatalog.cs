namespace BilgeScan.Core.Scanning;

/// <summary>
/// Hangi platformda hangi tarama sürücülerinin sunulacağını belirler. Platforma özgü bilgi
/// tek bu noktada tutulur; macOS uyarlaması (P010) yalnızca bu tabloyu ve altyapı katmanını etkiler.
/// Decides which drivers are offered per platform. macOS support (P010) only touches this table
/// and the infrastructure layer.
/// </summary>
public static class ScanDriverCatalog
{
    private static readonly ScanDriverKind[] Windows = [ScanDriverKind.Wia, ScanDriverKind.Twain, ScanDriverKind.Escl];
    private static readonly ScanDriverKind[] MacOS = [ScanDriverKind.Apple, ScanDriverKind.Sane, ScanDriverKind.Escl];
    private static readonly ScanDriverKind[] Linux = [ScanDriverKind.Sane, ScanDriverKind.Escl];

    public static IReadOnlyList<ScanDriverKind> ForPlatform(PlatformKind platform) => platform switch
    {
        PlatformKind.Windows => Windows,
        PlatformKind.MacOS => MacOS,
        PlatformKind.Linux => Linux,
        _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, null),
    };

    public static ScanDriverKind DefaultDriverFor(PlatformKind platform) => ForPlatform(platform)[0];

    public static PlatformKind CurrentPlatform =>
        OperatingSystem.IsWindows() ? PlatformKind.Windows
        : OperatingSystem.IsMacOS() ? PlatformKind.MacOS
        : PlatformKind.Linux;
}
