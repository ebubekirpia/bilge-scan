using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using BilgeScan.App.Services;
using BilgeScan.Core.Settings;

namespace BilgeScan.App.Localization;

/// <summary>
/// Arayüz metinlerinin tek erişim noktası. Dil değiştiğinde "Item[]" bildirimi yayınlar,
/// böylece XAML'deki tüm <see cref="TrExtension"/> bağlamaları yeniden başlatmadan güncellenir.
/// Single access point for UI strings. Raises "Item[]" on language change so every
/// <see cref="TrExtension"/> binding refreshes without a restart.
/// </summary>
public sealed partial class Localizer : INotifyPropertyChanged
{
    private const string IndexerName = "Item[]";

    private static readonly ResourceManager Resources =
        new("BilgeScan.App.Localization.Strings", typeof(Localizer).Assembly);

    /// <summary>Uygulama açılırken yakalanan sistem dili / system UI culture captured at start-up.</summary>
    private static readonly CultureInfo SystemUiCulture = CultureInfo.CurrentUICulture;

    // DİKKAT: Statik alanlar yazıldığı sırayla başlatılır; Instance en son olmalıdır.
    // NOTE: static fields initialise in textual order; Instance must come last.
    public static IReadOnlyList<CultureInfo> SupportedCultures { get; } =
        [CultureInfo.GetCultureInfo("en-US"), CultureInfo.GetCultureInfo("tr-TR")];

    public static Localizer Instance { get; } = new();

    private Localizer()
    {
        Culture = Resolve(LanguagePreference.System, SystemUiCulture);
        AppShortcuts.Live.Changed += (_, _) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(IndexerName));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Dil değiştikten sonra tetiklenir / raised after the language changed.</summary>
    public event EventHandler? LanguageChanged;

    public CultureInfo Culture { get; private set; }

    public LanguagePreference Preference { get; private set; } = LanguagePreference.System;

    public string this[string key] => Get(key);

    public string Get(string key)
    {
        var text = Resources.GetString(key, Culture) ?? $"[{key}]";
        return text.Contains("{kbd:", StringComparison.Ordinal) ? KeyToken().Replace(text, ReplaceShortcut) : text;
    }

    // "{kbd:Scan}" gibi belirteçler güncel kısayol metniyle değişir (OI-17) / tokens become the current shortcut text
    private static string ReplaceShortcut(Match match) =>
        Enum.TryParse<ShortcutAction>(match.Groups[1].Value, out var action) ? AppShortcuts.Text(action) : match.Value;

    [GeneratedRegex(@"\{kbd:(\w+)\}")]
    private static partial Regex KeyToken();

    public string Format(string key, params object?[] args) => string.Format(Culture, Get(key), args);

    public void Apply(LanguagePreference preference)
    {
        Preference = preference;
        Culture = Resolve(preference, SystemUiCulture);

        // NAPS2.Sdk gibi kütüphanelerin hata mesajları da aynı dilde gelsin.
        // Lets libraries such as NAPS2.Sdk localise their messages too.
        CultureInfo.CurrentUICulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(IndexerName));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Preference)));
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Tercihe göre kültürü seçer. "Sistem" tercihinde sistem dili Türkçe ise Türkçe, aksi halde İngilizce.
    /// Picks the culture: "System" means Turkish when the OS language is Turkish, otherwise English.
    /// </summary>
    public static CultureInfo Resolve(LanguagePreference preference, CultureInfo systemCulture) => preference switch
    {
        LanguagePreference.Turkish => SupportedCultures[1],
        LanguagePreference.English => SupportedCultures[0],
        _ => string.Equals(systemCulture.TwoLetterISOLanguageName, "tr", StringComparison.OrdinalIgnoreCase)
            ? SupportedCultures[1]
            : SupportedCultures[0],
    };

    /// <summary>Nötr (İngilizce) kaynak dosyasındaki tüm anahtarlar (testler için).</summary>
    internal static IReadOnlyList<string> NeutralKeys() => KeysFor(CultureInfo.InvariantCulture);

    /// <summary>Belirli bir dilin kendi kaynak dosyasındaki anahtarlar (geri düşüş olmadan).</summary>
    internal static IReadOnlyList<string> KeysFor(CultureInfo culture)
    {
        // ResourceSet, ResourceManager'ın önbelleğine aittir; burada dispose edilmemelidir.
        // The ResourceSet is owned by the ResourceManager cache; do not dispose it here.
        var set = Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false);
        if (set is null)
        {
            return [];
        }

        var keys = new List<string>();
        foreach (DictionaryEntry entry in set)
        {
            keys.Add((string)entry.Key);
        }

        return keys;
    }
}
