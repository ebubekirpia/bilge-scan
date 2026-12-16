using BilgeScan.Core.Scanning;
using NAPS2.Images;
using NAPS2.Scan;

namespace BilgeScan.Infrastructure.Naps2;

/// <summary>
/// NAPS2 <see cref="ScanCaps"/> bilgisini Bilge Scan yeteneklerine çevirir. Yalnızca cihazın gerçekten bildirdiği
/// seçenekler listelenir (sahte "destekleniyor" yok).
/// Converts NAPS2 capabilities; only what the device actually reports is listed.
/// </summary>
public static class Naps2CapabilitiesMapper
{
    public static ScanDeviceCapabilities? Map(ScanCaps? caps)
    {
        if (caps is null)
        {
            return null;
        }

        var sources = new List<PaperSourceKind>();
        if (caps.PaperSourceCaps is { } ps)
        {
            if (ps.SupportsFlatbed)
            {
                sources.Add(PaperSourceKind.Flatbed);
            }

            if (ps.SupportsFeeder)
            {
                sources.Add(PaperSourceKind.Feeder);
            }

            if (ps.SupportsDuplex)
            {
                sources.Add(PaperSourceKind.Duplex);
            }
        }

        var perSource = new[] { caps.FlatbedCaps, caps.FeederCaps, caps.DuplexCaps }.Where(c => c is not null).ToList();
        var union = perSource.Count > 0 ? PerSourceCaps.UnionAll(perSource!) : null;

        return new ScanDeviceCapabilities(
            sources,
            MapDpis(union?.DpiCaps),
            MapColors(union?.BitDepthCaps),
            MapSizes(union?.PageSizeCaps),
            caps.MetadataCaps?.Manufacturer,
            caps.MetadataCaps?.Model);
    }

    /// <summary>
    /// Bilge Scan'in sunduğu DPI değerlerinden cihazın desteklediklerini döndürür; kesişim boşsa cihazın ortak
    /// değerleri kullanılır. Boş liste "bilinmiyor" demektir.
    /// </summary>
    public static IReadOnlyList<int> MapDpis(DpiCaps? caps)
    {
        var values = caps?.Values;
        if (values is null || values.Count == 0)
        {
            return [];
        }

        return values.Where(v => v is >= 50 and <= 2400).Distinct().Order().ToList();
    }

    public static IReadOnlyList<ColorModeKind> MapColors(BitDepthCaps? caps)
    {
        if (caps is null)
        {
            return [];
        }

        var modes = new List<ColorModeKind>();
        if (caps.SupportsColor)
        {
            modes.Add(ColorModeKind.Color);
        }

        if (caps.SupportsGrayscale)
        {
            modes.Add(ColorModeKind.Grayscale);
        }

        if (caps.SupportsBlackAndWhite)
        {
            modes.Add(ColorModeKind.BlackAndWhite);
        }

        return modes;
    }

    public static IReadOnlyList<PaperSizeKind> MapSizes(PageSizeCaps? caps)
    {
        if (caps?.ScanArea is null)
        {
            return [];
        }

        return ScanOptionsCatalog.PaperSizes.Where(s => s != PaperSizeKind.Custom && caps.Fits(Naps2ScanOptionsMapper.ToPageSize(s))).ToList();
    }
}
