namespace BilgeScan.Core.Scanning;

/// <summary>
/// Arayüzde sunulan genel tarama seçenekleri. Cihaza özgü yetenekler (desteklenen DPI'lar vb.)
/// P002'de NAPS2.Sdk <c>ScanController.GetCaps</c> ile sorgulanıp bu listeler daraltılacaktır.
/// Generic options shown in the UI. Device-specific capabilities will narrow these in P002.
/// </summary>
public static class ScanOptionsCatalog
{
    public const int DefaultDpi = 300;

    public static IReadOnlyList<int> DpiValues { get; } = [100, 150, 200, 300, 400, 600, 1200];

    public static IReadOnlyList<PaperSourceKind> PaperSources { get; } =
        [PaperSourceKind.Flatbed, PaperSourceKind.Feeder, PaperSourceKind.Duplex];

    public static IReadOnlyList<ColorModeKind> ColorModes { get; } =
        [ColorModeKind.Color, ColorModeKind.Grayscale, ColorModeKind.BlackAndWhite];

    public static IReadOnlyList<PaperSizeKind> PaperSizes { get; } =
        [PaperSizeKind.A4, PaperSizeKind.A5, PaperSizeKind.A3, PaperSizeKind.Letter, PaperSizeKind.Legal, PaperSizeKind.Custom];

    /// <summary>Listedeki en yakın DPI değerini döndürür (eşitlikte küçük olan). / Nearest supported DPI.</summary>
    public static int NearestSupportedDpi(int dpi)
    {
        var best = DpiValues[0];
        foreach (var value in DpiValues)
        {
            if (Math.Abs(value - dpi) < Math.Abs(best - dpi))
            {
                best = value;
            }
        }

        return best;
    }
}
