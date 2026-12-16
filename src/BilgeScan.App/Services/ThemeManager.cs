using Avalonia;
using Avalonia.Styling;
using BilgeScan.Core.Settings;

namespace BilgeScan.App.Services;

/// <summary>
/// Tema tercihini uygular. "Sistem" seçeneği işletim sistemi temasını canlı olarak izler.
/// Applies the theme preference; "System" follows the OS theme live.
/// </summary>
public static class ThemeManager
{
    public static ThemeVariant ToVariant(ThemePreference preference) => preference switch
    {
        ThemePreference.Light => ThemeVariant.Light,
        ThemePreference.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    public static void Apply(ThemePreference preference)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = ToVariant(preference);
        }
    }
}
