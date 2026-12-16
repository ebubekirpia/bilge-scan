using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BilgeScan.Core.Documents;

namespace BilgeScan.App.Controls;

/// <summary>Drag rectangle in source-image coordinates, inside the same transformed surface as the image.</summary>
public sealed class PrivacyOverlay : Control
{
    private Point? _start;
    private Point _end;
    private IPointer? _pointer;
    public event EventHandler<CropBox>? Completed;

    public PrivacyOverlay()
    {
        Cursor = new Cursor(StandardCursorType.Cross);
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && !IsVisible) Cancel(); };
    }

    private Point Normalize(Point point) => new(
        Math.Clamp(point.X / Math.Max(1, Bounds.Width), 0, 1),
        Math.Clamp(point.Y / Math.Max(1, Bounds.Height), 0, 1));

    private CropBox? Selection => _start is { } p
        ? new CropBox(Math.Min(p.X,_end.X), Math.Min(p.Y,_end.Y), Math.Max(p.X,_end.X), Math.Max(p.Y,_end.Y))
        : null;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Selection is not { } b) return;
        var rect = new Rect(b.Left*Bounds.Width,b.Top*Bounds.Height,
            (b.Right-b.Left)*Bounds.Width,(b.Bottom-b.Top)*Bounds.Height);
        context.DrawRectangle(new SolidColorBrush(Color.FromArgb(75,0,0,0)),new Pen(Brushes.White,2),rect);
        context.DrawRectangle(null,new Pen(Brushes.DarkOrange,1),rect);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Bounds.Width<=0 || Bounds.Height<=0) return;
        _start = _end = Normalize(e.GetPosition(this));
        _pointer = e.Pointer;
        e.Pointer.Capture(this); e.Handled=true; InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_start is null || !ReferenceEquals(_pointer,e.Pointer)) return;
        _end=Normalize(e.GetPosition(this)); InvalidateVisual(); e.Handled=true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_start is null || !ReferenceEquals(_pointer,e.Pointer)) return;
        _end=Normalize(e.GetPosition(this));
        var box=Selection;
        Cancel(); e.Handled=true;
        if (box is not null && (box.Right-box.Left)*Bounds.Width>=3 && (box.Bottom-box.Top)*Bounds.Height>=3)
            Completed?.Invoke(this,box);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _pointer=null;_start=null;InvalidateVisual();
    }

    private void Cancel()
    {
        var pointer=_pointer;
        _pointer=null;_start=null;
        if(pointer?.Captured==this)pointer.Capture(null);
        InvalidateVisual();
    }
}
