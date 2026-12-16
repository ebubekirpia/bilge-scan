using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace BilgeScan.App.Views;

/// <summary>
/// Belge Stüdyosu süsünün hareket motoru (P007B-R3-2). Her öğe için ölçek → döndürme → öteleme dönüşümü bir kez
/// kurulur. Bir geçiş yalnızca sürerken bir zamanlayıcıyla (etkileşimde ~60 fps, ortam vurgusunda ~30 fps) ilerler ve
/// hedefe varınca zamanlayıcı durur: boşta hiçbir şey çalışmaz. Yeni bağımlılık yoktur.
/// Motion engine: per-element scale → rotate → translate; a tween runs on a timer only while it lasts (≈60 fps when
/// interactive, ≈30 fps for ambient accents) and stops at its target. Nothing runs when idle; no new dependency.
/// </summary>
internal sealed class StudioMotion
{
    /// <summary>Etkileşim kare aralığı / interactive frame interval.</summary>
    public static readonly TimeSpan Interactive = TimeSpan.FromMilliseconds(16);

    /// <summary>Ortam vurgusu kare aralığı (~25 fps) / ambient frame interval.</summary>
    public static readonly TimeSpan Ambient = TimeSpan.FromMilliseconds(40);

    /// <summary>Bir öğenin duruşu / pose of one element.</summary>
    internal readonly record struct Pose(double X, double Y, double Angle, double Scale, double Opacity)
    {
        public static Pose Lerp(Pose a, Pose b, double t) => new(
            a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t), a.Angle + ((b.Angle - a.Angle) * t),
            a.Scale + ((b.Scale - a.Scale) * t), a.Opacity + ((b.Opacity - a.Opacity) * t));

        public Pose Offset(double x, double y, double scale = 0, double opacity = 0) =>
            this with { X = X + x, Y = Y + y, Scale = Scale + scale, Opacity = Math.Clamp(Opacity + opacity, 0, 1) };
    }

    // Öğe sırası / element order
    private const int Glow = 0, Back = 1, Mid = 2, Front = 3, ChipPdf = 4, ChipCheck = 5, SparkA = 6, SparkB = 7, SparkC = 8,
        Sheen = 9, Arrow = 10;

    private static readonly Pose SheenStart = new(-200, 0, 18, 1, 0);

    internal static readonly Pose[] Rest =
    [
        new(0, 0, 0, 1, 0.8), new(-62, 16, -11, 1, 1), new(60, 0, 7, 1, 1), new(0, 0, 0, 1, 1),
        new(0, 0, 0, 1, 1), new(0, 0, 0, 1, 1), new(0, 0, 0, 1, 0.9), new(0, 0, 0, 1, 0.9), new(0, 0, 0, 1, 0.8),
        SheenStart, new(0, 0, 0, 1, 1),
    ];

    internal static readonly Pose[] Merged =
    [
        new(0, 0, 0, 0.85, 0.4), new(-8, 10, -2, 0.98, 1), new(8, 6, 1.5, 0.98, 1), new(0, 8, 0, 0.98, 1),
        new(0, 12, 0, 0.6, 0), new(0, 12, 0, 0.6, 0), new(0, 10, 0, 0.4, 0), new(0, 10, 0, 0.4, 0), new(0, 10, 0, 0.4, 0),
        SheenStart, new(0, 0, 0, 1, 1),
    ];

    internal static readonly Pose[] Spread =
    [
        new(0, 0, 0, 1.06, 1), new(-74, 18, -14, 1, 1), new(72, -4, 10, 1, 1), new(0, -10, 0, 1.02, 1),
        new(10, -8, 0, 1.06, 1), new(-10, 6, 0, 1.06, 1), new(0, -6, 0, 1.2, 1), new(0, -6, 0, 1.2, 1), new(0, -6, 0, 1.2, 1),
        SheenStart, new(0, 0, 0, 1, 1),
    ];

    /// <summary>Sürükleme: belirgin ayrılma, yükselme, güçlü ışık / drag: clear spread, lift, strong glow.</summary>
    internal static readonly Pose[] Drag =
    [
        new(0, 0, 0, 1.14, 1), new(-86, 22, -16, 1, 1), new(84, -8, 12, 1, 1), new(0, -18, 0, 1.045, 1),
        new(16, -14, 0, 1.12, 1), new(-16, 10, 0, 1.12, 1), new(-4, -12, 0, 1.45, 1), new(4, -10, 0, 1.45, 1),
        new(6, -12, 0, 1.45, 1), SheenStart, new(0, 7, 0, 1.12, 1),
    ];

    /// <summary>
    /// Ortam vurgusunun tepesi: yalnızca ön belgenin içindeki ışık süzmesi ve küçük ışık noktaları değişir; sayfalar,
    /// gölgeli etiketler ve büyük parıltı sabit kalır (yeniden çizilen alan küçük kalsın — R3-2 ölçümü: tüm yığını
    /// oynatan vurgu uyanıkken tek çekirdeğin ~%5'ini kullanıyordu).
    /// Accent peak: only the sheen inside the front sheet and the small sparkles change (small repaint area).
    /// </summary>
    internal static readonly Pose[] AccentPeak = AccentPose();

    /// <summary>Vurgu sonu: dinlenme, ışık süzmesi sağdan çıkmış / accent end.</summary>
    internal static readonly Pose[] AccentEnd = With(Rest, Sheen, new Pose(200, 0, 18, 1, 0));

    private readonly Control[] _items;
    private readonly ScaleTransform[] _scale;
    private readonly RotateTransform[] _rotate;
    private readonly TranslateTransform[] _translate;
    private readonly Pose[] _current;
    private DispatcherTimer? _timer;

    public StudioMotion(WelcomeView view)
    {
        _items =
        [
            view.StudioGlow, view.SheetBack, view.SheetMid, view.SheetFront, view.ChipPdf, view.ChipCheck,
            view.SparkA, view.SparkB, view.SparkC, view.Sheen, view.DropArrow,
        ];
        _scale = new ScaleTransform[_items.Length];
        _rotate = new RotateTransform[_items.Length];
        _translate = new TranslateTransform[_items.Length];
        _current = new Pose[_items.Length];
        for (var i = 0; i < _items.Length; i++)
        {
            _scale[i] = new ScaleTransform();
            _rotate[i] = new RotateTransform();
            _translate[i] = new TranslateTransform();
            _items[i].RenderTransform = new TransformGroup { Children = { _scale[i], _rotate[i], _translate[i] } };
        }
    }

    public bool IsRunning { get; private set; }

    /// <summary>Son geçişin kare sayısı (ölçüm/test) / frames of the last tween.</summary>
    public int LastFrames { get; private set; }

    public static double SineInOut(double t) => -(Math.Cos(Math.PI * t) - 1) / 2;

    public static double CubicOut(double t) => 1 - Math.Pow(1 - t, 3);

    /// <summary>
    /// İşaretçi parallax'ı: dx, dy ∈ [-1, 1] (alan merkezine göre). Derin katmanlar ters, öndekiler aynı yönde kayar.
    /// Pointer parallax: deeper layers move opposite, front layers with the pointer.
    /// </summary>
    public static Pose[] Hover(double dx, double dy)
    {
        var p = (Pose[])Rest.Clone();
        p[Glow] = p[Glow].Offset(6 * dx, 6 * dy, 0.03, 0.15);
        p[Back] = p[Back].Offset(-9 * dx, -7 * dy);
        p[Mid] = p[Mid].Offset(-5 * dx, -4 * dy);
        p[Front] = p[Front].Offset(5 * dx, -5 + (4 * dy), 0.01);
        p[ChipPdf] = p[ChipPdf].Offset(11 * dx, 9 * dy, 0.04);
        p[ChipCheck] = p[ChipCheck].Offset(11 * dx, 9 * dy, 0.04);
        p[SparkA] = p[SparkA].Offset(14 * dx, 12 * dy, 0.15, 0.1);
        p[SparkB] = p[SparkB].Offset(14 * dx, 12 * dy, 0.15, 0.1);
        p[SparkC] = p[SparkC].Offset(14 * dx, 12 * dy, 0.15, 0.2);
        return p;
    }

    private static Pose[] AccentPose()
    {
        var p = (Pose[])Rest.Clone();
        p[SparkA] = new Pose(0, -3, 0, 1.35, 1);
        p[SparkB] = new Pose(0, -3, 0, 1.35, 1);
        p[SparkC] = new Pose(0, -3, 0, 1.35, 1);
        p[Sheen] = new Pose(0, 0, 18, 1, 0.95);
        return p;
    }

    private static Pose[] With(Pose[] source, int index, Pose pose)
    {
        var p = (Pose[])source.Clone();
        p[index] = pose;
        return p;
    }

    /// <summary>Duruşu hemen uygular / apply poses immediately.</summary>
    public void Set(Pose[] poses)
    {
        for (var i = 0; i < _items.Length; i++)
        {
            Apply(i, poses[i]);
        }
    }

    /// <summary>Işık süzmesini sessizce başa alır (görünmez) / reset the sheen invisibly.</summary>
    public void ResetSheen() => Apply(Sheen, SheenStart);

    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
        IsRunning = false;
    }

    /// <summary>Geçerli duruştan hedefe yumuşak geçiş; biter bitmez zamanlayıcı durur / tween to target, then stop.</summary>
    public void Animate(Pose[] target, TimeSpan duration, Func<double, double> easing, Action? done, TimeSpan? frame = null)
    {
        _timer?.Stop();
        var from = (Pose[])_current.Clone();
        if (duration <= TimeSpan.Zero)
        {
            Set(target);
            IsRunning = false;
            done?.Invoke();
            return;
        }

        IsRunning = true;
        LastFrames = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = frame ?? Interactive };
        _timer = timer;
        timer.Tick += (_, _) =>
        {
            var t = Math.Min(1, watch.Elapsed.TotalMilliseconds / duration.TotalMilliseconds);
            var e = easing(t);
            for (var i = 0; i < _items.Length; i++)
            {
                Apply(i, Pose.Lerp(from[i], target[i], e));
            }

            LastFrames++;
            if (t >= 1)
            {
                timer.Stop();
                if (ReferenceEquals(_timer, timer))
                {
                    _timer = null;
                    IsRunning = false;
                }

                done?.Invoke();
            }
        };
        timer.Start();
    }

    /// <summary>Two accent phases on one elapsed-time clock; a delayed UI tick cannot extend the second phase.</summary>
    public void AnimateAccent(TimeSpan half, Action done)
    {
        Stop();
        var from = (Pose[])_current.Clone();
        IsRunning = true;
        LastFrames = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = Ambient };
        _timer = timer;
        timer.Tick += (_, _) =>
        {
            if (!ReferenceEquals(_timer, timer))
            {
                timer.Stop();
                return;
            }

            var t = watch.Elapsed.TotalMilliseconds / half.TotalMilliseconds;
            var first = t < 1;
            var start = first ? from : AccentPeak;
            var end = first ? AccentPeak : AccentEnd;
            var progress = SineInOut(Math.Clamp(first ? t : t - 1, 0, 1));
            for (var i = 0; i < _items.Length; i++)
            {
                Apply(i, Pose.Lerp(start[i], end[i], progress));
            }

            LastFrames++;
            if (t >= 2)
            {
                Stop();
                done();
            }
        };
        timer.Start();
    }

    private void Apply(int i, Pose p)
    {
        if (_current[i] == p && _items[i].Opacity == p.Opacity)
        {
            return; // değişmeyen öğe yeniden çizdirilmez / unchanged elements are not invalidated
        }

        _current[i] = p;
        _scale[i].ScaleX = p.Scale;
        _scale[i].ScaleY = p.Scale;
        _rotate[i].Angle = p.Angle;
        _translate[i].X = p.X;
        _translate[i].Y = p.Y;
        _items[i].Opacity = p.Opacity;
    }
}
