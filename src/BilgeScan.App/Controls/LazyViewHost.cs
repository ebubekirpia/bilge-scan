using Avalonia;
using Avalonia.Controls;

namespace BilgeScan.App.Controls;

/// <summary>
/// Görünür olana kadar içeriğini OLUŞTURMAYAN kapsayıcı (P007B-R2): ilk pencere yalnızca gerçekten gereken görünümleri kurar;
/// çalışma alanı, düzenleyici ve nadir iletişim kutuları ilk görünür olduklarında (veya arka planda <see cref="EnsureCreated"/> ile) kurulur.
/// Hiçbir iş atlanmaz: yalnızca zamanı değişir. / Creates its view only when first shown or explicitly asked.
/// </summary>
public sealed class LazyViewHost : ContentControl
{
    public static readonly StyledProperty<Type?> ViewTypeProperty =
        AvaloniaProperty.Register<LazyViewHost, Type?>(nameof(ViewType));

    public Type? ViewType
    {
        get => GetValue(ViewTypeProperty);
        set => SetValue(ViewTypeProperty, value);
    }

    /// <summary>Görünüm henüz kurulduysa true. / true once the view exists.</summary>
    public bool IsCreated => Content is not null;

    /// <summary>İçerik görünüm yoksa kurar. / Creates the view if it does not exist yet.</summary>
    public void EnsureCreated()
    {
        if (Content is null && ViewType is { } type)
        {
            Content = (Control)Activator.CreateInstance(type)!;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && change.GetNewValue<bool>())
        {
            EnsureCreated();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (IsVisible)
        {
            EnsureCreated();
        }
    }
}
