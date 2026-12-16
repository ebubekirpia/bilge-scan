namespace BilgeScan.Core.Scanning;

/// <summary>Karşılama ekranındaki hızlı profiller / quick profiles on the welcome screen.</summary>
public enum QuickProfileKind
{
    /// <summary>Belge · 300 DPI, renkli.</summary>
    Document,

    /// <summary>Fotoğraf · 600 DPI, renkli.</summary>
    Photo,

    /// <summary>Çift taraflı — yalnızca cihaz destekliyorsa. / Duplex — only when the device supports it.</summary>
    Duplex,
}

/// <summary>Hızlı profillerin tarama ayarlarına etkisi / how quick profiles change scan settings.</summary>
public static class QuickProfiles
{
    public const int DocumentDpi = 300;
    public const int PhotoDpi = 600;

    public static IReadOnlyList<QuickProfileKind> All { get; } =
        [QuickProfileKind.Document, QuickProfileKind.Photo, QuickProfileKind.Duplex];

    /// <summary>Profili ayarlara uygular. / Applies the profile to the settings.</summary>
    public static ScanSettings Apply(ScanSettings settings, QuickProfileKind profile)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return profile switch
        {
            QuickProfileKind.Document => settings with { Dpi = DocumentDpi, UseCustomDpi = false, ColorMode = ColorModeKind.Color },
            QuickProfileKind.Photo => settings with { Dpi = PhotoDpi, UseCustomDpi = false, ColorMode = ColorModeKind.Color },
            QuickProfileKind.Duplex => settings with { PaperSource = PaperSourceKind.Duplex },
            _ => settings,
        };
    }

    /// <summary>Ayarlar bir çözünürlük profiline uyuyor mu? / Which resolution profile matches the settings?</summary>
    public static QuickProfileKind? MatchResolution(ScanSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.ColorMode != ColorModeKind.Color)
        {
            return null;
        }

        return settings.Dpi switch
        {
            DocumentDpi => QuickProfileKind.Document,
            PhotoDpi => QuickProfileKind.Photo,
            _ => null,
        };
    }
}
