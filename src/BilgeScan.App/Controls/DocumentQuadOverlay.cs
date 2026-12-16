using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BilgeScan.Core.Documents;

namespace BilgeScan.App.Controls;

public sealed class DocumentQuadOverlay : Control
{
    public static readonly StyledProperty<DocumentQuad?> QuadProperty =
        AvaloniaProperty.Register<DocumentQuadOverlay, DocumentQuad?>(nameof(Quad));

    private int _corner = -1;
    static DocumentQuadOverlay() => AffectsRender<DocumentQuadOverlay>(QuadProperty);

    public DocumentQuad? Quad
    {
        get => GetValue(QuadProperty);
        set => SetValue(QuadProperty, value);
    }

    public event EventHandler? Completed;

    private Point Position(DocumentPoint p) => new(p.X * Bounds.Width, p.Y * Bounds.Height);
    private Point[] Positions(DocumentQuad q) =>
        [Position(q.TopLeft), Position(q.TopRight), Position(q.BottomRight), Position(q.BottomLeft)];

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Quad is not { } q) return;
        var points = Positions(q);
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xB9, 0x82, 0x37)), 2);
        for (var i = 0; i < 4; i++)
        {
            context.DrawLine(new Pen(Brushes.White, 4), points[i], points[(i + 1) % 4]);
            context.DrawLine(pen, points[i], points[(i + 1) % 4]);
            context.DrawEllipse(Brushes.White, pen, points[i], 8, 8);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Quad is not { } q || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var p = e.GetPosition(this);
        var corners = Positions(q);
        var best = 16.0 * 16;
        for (var i = 0; i < 4; i++)
        {
            var dx = corners[i].X - p.X;
            var dy = corners[i].Y - p.Y;
            var distance = dx * dx + dy * dy;
            if (distance < best) { best = distance; _corner = i; }
        }
        if (_corner < 0) return;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_corner < 0 || Quad is not { } q || Bounds.Width <= 0 || Bounds.Height <= 0) return;
        var p = e.GetPosition(this);
        var v = new DocumentPoint(Math.Clamp(p.X / Bounds.Width, 0, 1), Math.Clamp(p.Y / Bounds.Height, 0, 1));
        var next = _corner switch
        {
            0 => q with { TopLeft = v },
            1 => q with { TopRight = v },
            2 => q with { BottomRight = v },
            _ => q with { BottomLeft = v },
        };
        if (next.IsValid) SetCurrentValue(QuadProperty, next);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_corner < 0) return;
        _corner = -1;
        e.Pointer.Capture(null);
        Completed?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_corner < 0) return;
        _corner = -1;
        Completed?.Invoke(this, EventArgs.Empty);
    }
}
