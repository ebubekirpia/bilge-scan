using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace BilgeScan.App.Controls;

/// <summary>
/// Çizgi tabanlı (Lucide) ikonları 24x24 tasarım alanından istenen boyuta ölçekleyerek çizer.
/// Rengi üst öğenin Foreground değerinden alır; devre dışı düğmelerde otomatik olarak soluklaşır.
/// Draws stroke-based (Lucide) icons scaled from the 24x24 design grid. Inherits Foreground,
/// so it dims automatically inside disabled buttons.
/// </summary>
public sealed class StrokeIcon : Control
{
    private const double DesignSize = 24;

    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<StrokeIcon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<StrokeIcon>();

    public static readonly StyledProperty<double> StrokeWidthProperty =
        AvaloniaProperty.Register<StrokeIcon, double>(nameof(StrokeWidth), 2.0);

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<StrokeIcon, IBrush?>(nameof(Fill));

    static StrokeIcon()
    {
        AffectsRender<StrokeIcon>(DataProperty, ForegroundProperty, StrokeWidthProperty, FillProperty);
        WidthProperty.OverrideDefaultValue<StrokeIcon>(20);
        HeightProperty.OverrideDefaultValue<StrokeIcon>(20);
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    /// <summary>24 birimlik tasarım alanındaki çizgi kalınlığı / stroke width in design units.</summary>
    public double StrokeWidth
    {
        get => GetValue(StrokeWidthProperty);
        set => SetValue(StrokeWidthProperty, value);
    }

    /// <summary>İsteğe bağlı dolgu (ör. kalp) / optional fill.</summary>
    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var geometry = Data;
        if (geometry is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var scale = Math.Min(Bounds.Width, Bounds.Height) / DesignSize;
        var offsetX = (Bounds.Width - (DesignSize * scale)) / 2;
        var offsetY = (Bounds.Height - (DesignSize * scale)) / 2;
        var pen = new Pen(Foreground ?? Brushes.Black, StrokeWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY)))
        {
            context.DrawGeometry(Fill, pen, geometry);
        }
    }
}
