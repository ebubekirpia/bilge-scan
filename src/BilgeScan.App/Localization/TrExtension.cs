using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace BilgeScan.App.Localization;

/// <summary>
/// XAML'de çevrilmiş metin: <c>Text="{l:Tr Toolbar_Scan}"</c>. Metinler koda gömülmez;
/// dil değişince otomatik güncellenir.
/// Translated text in XAML. Updates automatically when the language changes.
/// </summary>
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key)
    {
        Key = key;
    }

    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new ReflectionBinding($"[{Key}]")
        {
            Source = Localizer.Instance,
            Mode = BindingMode.OneWay,
        };
}
