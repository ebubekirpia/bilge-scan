using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BilgeScan.Core.Documents;

namespace BilgeScan.App.Controls;

/// <summary>
/// Görüntü üzerinde etkileşimli kırpma çerçevesi: köşe/kenar tutamaçlarıyla boyutlandırılır, içinden sürüklenerek taşınır.
/// Çerçeve görüntünün kenarlarına göre 0–1 oranlarıyla tutulur (<see cref="CropBox"/>); denetim görüntüyle aynı boyuttadır.
/// Interactive crop rectangle over the image, stored as 0–1 fractions of the image.
/// </summary>
public sealed class CropOverlay : Control
{
    private enum Grip { None, Move, Left, Top, Right, Bottom, TopLeft, TopRight, BottomLeft, BottomRight }

    public static readonly StyledProperty<CropBox?> BoxProperty =
        AvaloniaProperty.Register<CropOverlay, CropBox?>(nameof(Box));

    public static readonly StyledProperty<bool> IsActiveProperty =
        AvaloniaProperty.Register<CropOverlay, bool>(nameof(IsActive));

    private const double HandleRadius = 7;
    private const double HitSlop = 14;
    private Grip _grip;
    private Point _start;
    private CropBox _startBox = CropBox.Full;

    static CropOverlay()
    {
        AffectsRender<CropOverlay>(BoxProperty, IsActiveProperty);
        FocusableProperty.OverrideDefaultValue<CropOverlay>(false);
    }

    public CropBox? Box
    {
        get => GetValue(BoxProperty);
        set => SetValue(BoxProperty, value);
    }

    /// <summary>Etkinken tutamaçlar çizilir ve sürükleme çalışır; değilken yalnızca kırpma sonucu gösterilir.</summary>
    public bool IsActive
    {
        get => GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    /// <summary>Sürükleme bitince tetiklenir (geçmişe yazmak için) / raised when a drag finishes.</summary>
    public event EventHandler<CropBox?>? Completed;

    private Rect BoxRect(CropBox b) => new(b.Left * Bounds.Width, b.Top * Bounds.Height,
        (b.Right - b.Left) * Bounds.Width, (b.Bottom - b.Top) * Bounds.Height);

    public override void Render(DrawingContext context)
    {
        var full = new Rect(Bounds.Size);
        // Boş alanın tıklamayı alması için şeffaf zemin
        context.FillRectangle(Brushes.Transparent, full);
        if (Box is not { } box)
        {
            return;
        }

        var r = BoxRect(box);
        var dim = new SolidColorBrush(Color.FromArgb(IsActive ? (byte)140 : (byte)90, 0, 0, 0));
        context.FillRectangle(dim, new Rect(0, 0, full.Width, r.Top));
        context.FillRectangle(dim, new Rect(0, r.Bottom, full.Width, full.Height - r.Bottom));
        context.FillRectangle(dim, new Rect(0, r.Top, r.Left, r.Height));
        context.FillRectangle(dim, new Rect(r.Right, r.Top, full.Width - r.Right, r.Height));
        var accent = new SolidColorBrush(Color.FromRgb(0x7C, 0x6B, 0xFF));
        context.DrawRectangle(null, new Pen(Brushes.White, 2), r);
        context.DrawRectangle(null, new Pen(accent, 1), r.Deflate(1));
        if (!IsActive)
        {
            return;
        }

        var thin = new Pen(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), 1);
        for (var i = 1; i <= 2; i++)
        {
            var x = r.Left + (r.Width * i / 3);
            var y = r.Top + (r.Height * i / 3);
            context.DrawLine(thin, new Point(x, r.Top), new Point(x, r.Bottom));
            context.DrawLine(thin, new Point(r.Left, y), new Point(r.Right, y));
        }

        foreach (var p in Handles(r))
        {
            context.DrawEllipse(Brushes.White, new Pen(accent, 2), p, HandleRadius, HandleRadius);
        }
    }

    private static IEnumerable<Point> Handles(Rect r)
    {
        var cx = r.Left + (r.Width / 2);
        var cy = r.Top + (r.Height / 2);
        return
        [
            r.TopLeft, new(cx, r.Top), r.TopRight, new(r.Right, cy), r.BottomRight, new(cx, r.Bottom), r.BottomLeft,
            new(r.Left, cy),
        ];
    }

    private static Grip HitTest(Point p, Rect r)
    {
        bool Near(double a, double b) => Math.Abs(a - b) <= HitSlop;
        var left = Near(p.X, r.Left);
        var right = Near(p.X, r.Right);
        var top = Near(p.Y, r.Top);
        var bottom = Near(p.Y, r.Bottom);
        var insideX = p.X >= r.Left - HitSlop && p.X <= r.Right + HitSlop;
        var insideY = p.Y >= r.Top - HitSlop && p.Y <= r.Bottom + HitSlop;
        if (left && top)
        {
            return Grip.TopLeft;
        }

        if (right && top)
        {
            return Grip.TopRight;
        }

        if (left && bottom)
        {
            return Grip.BottomLeft;
        }

        if (right && bottom)
        {
            return Grip.BottomRight;
        }

        if (left && insideY)
        {
            return Grip.Left;
        }

        if (right && insideY)
        {
            return Grip.Right;
        }

        if (top && insideX)
        {
            return Grip.Top;
        }

        if (bottom && insideX)
        {
            return Grip.Bottom;
        }

        return r.Contains(p) ? Grip.Move : Grip.None;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsActive || Box is not { } box || Bounds.Width <= 0 || Bounds.Height <= 0
            || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var p = e.GetPosition(this);
        _grip = HitTest(p, BoxRect(box));
        if (_grip == Grip.None)
        {
            // çerçeve dışında yeni bir kırpma başlatılır
            var fx = Math.Clamp(p.X / Bounds.Width, 0, 1);
            var fy = Math.Clamp(p.Y / Bounds.Height, 0, 1);
            _startBox = new CropBox(fx, fy, fx, fy);
            Box = _startBox;
            _grip = Grip.BottomRight;
        }
        else
        {
            _startBox = box;
        }

        _start = p;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!IsActive || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var p = e.GetPosition(this);
        if (_grip == Grip.None)
        {
            Cursor = Box is { } b && HitTest(p, BoxRect(b)) is var g && g != Grip.None ? CursorFor(g) : Cursor.Default;
            return;
        }

        var dx = (p.X - _start.X) / Bounds.Width;
        var dy = (p.Y - _start.Y) / Bounds.Height;
        var s = _startBox;
        double l = s.Left, t = s.Top, r = s.Right, bt = s.Bottom;
        const double Min = CropBox.MinSize;
        switch (_grip)
        {
            case Grip.Move:
                var w = r - l;
                var h = bt - t;
                l = Math.Clamp(l + dx, 0, 1 - w);
                t = Math.Clamp(t + dy, 0, 1 - h);
                r = l + w;
                bt = t + h;
                break;
            default:
                if (_grip is Grip.Left or Grip.TopLeft or Grip.BottomLeft)
                {
                    l = Math.Clamp(l + dx, 0, Math.Max(0, r - Min));
                }

                if (_grip is Grip.Right or Grip.TopRight or Grip.BottomRight)
                {
                    r = Math.Clamp(r + dx, Math.Min(1, l + Min), 1);
                }

                if (_grip is Grip.Top or Grip.TopLeft or Grip.TopRight)
                {
                    t = Math.Clamp(t + dy, 0, Math.Max(0, bt - Min));
                }

                if (_grip is Grip.Bottom or Grip.BottomLeft or Grip.BottomRight)
                {
                    bt = Math.Clamp(bt + dy, Math.Min(1, t + Min), 1);
                }

                break;
        }

        Box = new CropBox(l, t, r, bt);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_grip != Grip.None)
        {
            _grip = Grip.None;
            e.Pointer.Capture(null);
            Completed?.Invoke(this, Box);
        }
    }

    private static Cursor CursorFor(Grip g) => new(g switch
    {
        Grip.Move => StandardCursorType.SizeAll,
        Grip.Left or Grip.Right => StandardCursorType.SizeWestEast,
        Grip.Top or Grip.Bottom => StandardCursorType.SizeNorthSouth,
        Grip.TopLeft or Grip.BottomRight => StandardCursorType.TopLeftCorner,
        _ => StandardCursorType.TopRightCorner,
    });
}
