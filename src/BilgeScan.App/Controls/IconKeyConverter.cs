using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace BilgeScan.App.Controls;

/// <summary>
/// "Scan" gibi bir ikon anahtarını Themes/Icons.axaml içindeki "Icon.Scan" geometrisine çevirir.
/// ViewModel'ler böylece Avalonia kaynaklarına bağımlı olmaz.
/// Converts an icon key such as "Scan" into the "Icon.Scan" geometry resource.
/// </summary>
public sealed class IconKeyConverter : IValueConverter
{
    public static IconKeyConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string key || Application.Current is null)
        {
            return null;
        }

        return Application.Current.TryFindResource("Icon." + key, out var resource) ? resource as Geometry : null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
