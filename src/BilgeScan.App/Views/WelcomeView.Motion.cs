using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BilgeScan.App.ViewModels;

namespace BilgeScan.App.Views;

/// <summary>
/// Belge Stüdyosu süsünün davranışı (P007B-R3-2):
/// <list type="bullet">
/// <item>Açılış: ilk kare çizildikten sonra bir kez belgeler ayrılıp yerine oturur (~1,65 sn).</item>
/// <item>Ortam vurgusu: pencere etkin ve karşılama görünürken her <see cref="AccentEvery"/> sürede bir, ~1,4 sn'lik
/// ışık süzmesi + ışık noktası parıltısı (~25 fps; yalnızca küçük bir alan yeniden çizilir). <see cref="SleepAfter"/>
/// boyunca fare/klavye etkinliği yoksa tamamen uyur (zamanlayıcı durur); gerçek fare hareketi veya tuşla uyanır.</item>
/// <item>Üzerine gelince: katmanlar işaretçiyi izler (parallax); ayrılınca yerine döner.</item>
/// <item>Sürüklerken: belirgin ayrılma/yükselme, güçlü ışık, bırakma alanı çerçevesi ve zemini vurgulanır.</item>
/// <item>Tarama ışığı yalnızca gerçek taramada hareket eder; tarama sürerken vurgu çalışmaz.</item>
/// </list>
/// </summary>
public sealed partial class WelcomeView
{
    /// <summary>Açılış ayrılma evresi / intro spread phase.</summary>
    public static readonly TimeSpan IntroSpread = TimeSpan.FromMilliseconds(800);

    /// <summary>Açılış yerine oturma evresi / intro settle phase.</summary>
    public static readonly TimeSpan IntroSettle = TimeSpan.FromMilliseconds(850);

    /// <summary>Sürükleme tepkisi süresi / drag reaction duration.</summary>
    public static readonly TimeSpan DragReaction = TimeSpan.FromMilliseconds(320);

    /// <summary>Ortam vurgusu aralığı / ambient accent interval.</summary>
    public static readonly TimeSpan AccentEvery = TimeSpan.FromSeconds(12);

    /// <summary>Vurgunun her yarısı / each half of an accent.</summary>
    public static readonly TimeSpan AccentHalf = TimeSpan.FromMilliseconds(700);

    /// <summary>Etkinlik yoksa uyku (varsayılan 75 sn) / sleep after no activity (default 75 s).</summary>
    public static TimeSpan SleepAfter { get; internal set; } = TimeSpan.FromSeconds(75);

    private static bool s_introPlayed;

    private readonly Stopwatch _sinceActivity = Stopwatch.StartNew();
    private readonly Stopwatch _sinceHover = Stopwatch.StartNew();
    private readonly DispatcherTimer _ambient = new() { Interval = AccentEvery };
    private StudioMotion? _motion;
    private string _motionState = string.Empty;
    private bool _dragLeavePending;
    private bool _glassDragLeavePending;
    private Window? _window;

    /// <summary>
    /// Hareket açık mı: <c>BILGESCAN_WELCOME_ANIM=0</c> statik sürümü verir (karşılaştırma/ölçüm için).
    /// Motion on unless <c>BILGESCAN_WELCOME_ANIM=0</c> (static variant for comparison).
    /// </summary>
    public static bool MotionEnabled => MotionOverride ?? Environment.GetEnvironmentVariable("BILGESCAN_WELCOME_ANIM") != "0";

    /// <summary>Testler için / for tests.</summary>
    internal static bool? MotionOverride { get; set; }

    /// <summary>Testler için açılışı yeniden oynatılabilir yapar / lets tests replay the intro.</summary>
    internal static void ResetIntroForTests() => s_introPlayed = false;

    /// <summary>Süsün hareket durumu (testler için) / motion state (for tests).</summary>
    public string StudioMotionState => _motionState;

    /// <summary>Kart bırakma vurgusunda mı / drop highlight active.</summary>
    public bool IsDropHighlighted => ImportCard.Classes.Contains("dropActive");

    /// <summary>Tarayıcı camı bırakma vurgusunda mı (testler için) / scanner glass drop highlight active (for tests).</summary>
    public bool IsGlassDropHighlighted => ScannerDropZone.Classes.Contains("active");

    /// <summary>Bir geçiş sürüyor mu / whether a tween is running.</summary>
    public bool IsStudioAnimating => _motion?.IsRunning == true;

    /// <summary>Ortam vurgusu zamanlayıcısı çalışıyor mu (uyurken hayır) / ambient scheduler running (false when asleep).</summary>
    public bool IsAmbientAwake => _ambient.IsEnabled;

    private void InitMotion()
    {
        _motion = new StudioMotion(this);
        if (MotionEnabled && !s_introPlayed)
        {
            // İlk kare üst üste duran belgelerle çizilir; hareket o kare ekrana geldikten sonra başlar.
            _motion.Set(StudioMotion.Merged);
            _motionState = "merged intro";
        }
        else
        {
            _motion.Set(StudioMotion.Rest);
        }

        _ambient.Tick += (_, _) => OnAmbientTick();
        AddHandler(DragDrop.DragEnterEvent, OnStudioDragEnter, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DragOverEvent, OnStudioDragEnter, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DragLeaveEvent, OnStudioDragLeave, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DropEvent, OnStudioDrop, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnAnyPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) => NoteActivity(), RoutingStrategies.Tunnel, handledEventsToo: true);
        ImportCard.PointerMoved += OnImportPointerMoved;
        ImportCard.PointerExited += OnImportPointerExited;

        // P009B-009: tarayıcı camı kendi hedefi — yalnızca camın üzerindeyken, geçerli dosya ve içe aktarma
        // uygunsa vurgular; içe aktarmayı burada yapmaz, olay MainWindow'un bırakma işleyicisine aynen ulaşır
        // (e.Handled asla ayarlanmaz). Scanner glass is its own target — highlights only while hovered with a
        // valid file and import permitted; never imports itself, the event still reaches MainWindow's handler.
        ScannerDropZone.AddHandler(DragDrop.DragEnterEvent, (_, e) => OnGlassDragEnter(CanHighlightGlass(e)), handledEventsToo: true);
        ScannerDropZone.AddHandler(DragDrop.DragOverEvent, (_, e) => OnGlassDragEnter(CanHighlightGlass(e)), handledEventsToo: true);
        ScannerDropZone.AddHandler(DragDrop.DragLeaveEvent, (_, _) => OnGlassDragLeave(), handledEventsToo: true);
        ScannerDropZone.AddHandler(DragDrop.DropEvent, (_, _) => OnGlassDrop(), handledEventsToo: true);
    }

    private void OnMotionAttached()
    {
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is not null)
        {
            _window.Activated += OnWindowActivated;
        }

        if (DataContext is MainWindowViewModel vm)
        {
            vm.ImportFilesCommand.CanExecuteChanged += OnImportCanExecuteChanged;
        }

        if (_motionState == "merged intro" && TopLevel.GetTopLevel(this) is { } top)
        {
            // İki kare bekle: üst üste duran ilk görünüm gerçekten çizilsin, açılış sonra başlasın.
            top.RequestAnimationFrame(_ => top.RequestAnimationFrame(_ => StartIntro()));
        }
        else
        {
            WakeAmbient();
        }
    }

    private void OnMotionDetached()
    {
        if (_window is not null)
        {
            _window.Activated -= OnWindowActivated;
            _window = null;
        }

        if (DataContext is MainWindowViewModel vm)
        {
            vm.ImportFilesCommand.CanExecuteChanged -= OnImportCanExecuteChanged;
        }

        _glassDragLeavePending = false;
        SetGlassHighlight(false);

        _ambient.Stop();
        if (_motionState != "merged intro")
        {
            _motion?.Stop();
            _motion?.Set(StudioMotion.Rest);
            _motionState = string.Empty;
            ImportCard.Classes.Remove("dropActive");
        }
    }

    private void OnWindowActivated(object? sender, EventArgs e) => NoteActivity();

    private Point? _lastPointer;

    private void OnAnyPointerMoved(object? sender, PointerEventArgs e)
    {
        // İmleç yerinden oynamadan gelen olaylar (içerik değişince yeniden isabet testi) etkinlik sayılmaz: uyku bozulmasın.
        // Events without real pointer movement do not count as activity, so sleep is not broken.
        var p = e.GetPosition(this);
        if (_lastPointer is { } last && Math.Abs(last.X - p.X) < 0.5 && Math.Abs(last.Y - p.Y) < 0.5)
        {
            return;
        }

        _lastPointer = p;
        NoteActivity();
    }

    private void NoteActivity()
    {
        _sinceActivity.Restart();
        if (!_ambient.IsEnabled)
        {
            WakeAmbient();
        }
    }

    private void WakeAmbient()
    {
        if (MotionEnabled && s_introPlayed && _motionState is not ("merged intro" or "intro spread" or "intro"))
        {
            _ambient.Start();
        }
    }

    /// <summary>Testler için ortam zamanlayıcısını bir kez tetikler / fire one ambient tick (tests).</summary>
    internal void AmbientTickForTests() => OnAmbientTick();

    private void OnAmbientTick()
    {
        if (_sinceActivity.Elapsed > SleepAfter)
        {
            _ambient.Stop(); // uyku: hiçbir zamanlayıcı kalmaz / sleep: no timer left
            return;
        }

        var scanning = (DataContext as MainWindowViewModel)?.Welcome.IsScanAnimating == true;
        if (_motionState.Length == 0 && !scanning && IsEffectivelyVisible && (_window?.IsActive ?? true))
        {
            PlayAccent();
        }
    }

    /// <summary>Kısa ortam vurgusu (~1,8 sn, 30 fps) / short ambient accent.</summary>
    internal void PlayAccent()
    {
        if (_motion is null || _motionState.Length != 0)
        {
            return;
        }

        _motionState = "accent";
        _motion.ResetSheen();
        _motion.AnimateAccent(AccentHalf, () =>
        {
            if (_motionState == "accent")
            {
                _motion.ResetSheen();
                _motionState = string.Empty;
            }
        });
    }

    /// <summary>Açılışı başlatır (bir kez): ayrılma, sonra yerine oturma; ardından ortam vurgusu uyanır.</summary>
    public void StartIntro()
    {
        if (_motionState != "merged intro" || _motion is null)
        {
            return;
        }

        s_introPlayed = true;
        _motionState = "intro spread";
        _motion.Animate(StudioMotion.Spread, IntroSpread, StudioMotion.SineInOut, () =>
        {
            _motionState = "intro";
            _motion.Animate(StudioMotion.Rest, IntroSettle, StudioMotion.SineInOut, () =>
            {
                _motionState = string.Empty;
                WakeAmbient();
            });
        });
    }

    private void EndIntroOrAccent()
    {
        if (_motionState is "merged intro" or "intro spread" or "intro" or "accent")
        {
            _motion?.Stop();
            _motion?.ResetSheen();
            _motionState = string.Empty;
        }

        if (!s_introPlayed)
        {
            s_introPlayed = true;
            _motion?.Set(StudioMotion.Rest);
        }

        WakeAmbient();
    }

    internal void OnImportPointerMoved(object? sender, PointerEventArgs e)
    {
        var size = ImportCard.Bounds.Size;
        var p = e.GetPosition(ImportCard);
        HoverAt(size.Width <= 0 ? 0 : ((p.X / size.Width) * 2) - 1, size.Height <= 0 ? 0 : ((p.Y / size.Height) * 2) - 1);
    }

    /// <summary>İşaretçi parallax'ı (dx, dy ∈ [-1, 1]) / pointer parallax.</summary>
    internal void HoverAt(double dx, double dy)
    {
        if (!MotionEnabled || _motion is null || _motionState is "drag" or "merged intro" or "intro spread" or "intro")
        {
            return;
        }

        if (_motionState == "hover" && _sinceHover.ElapsedMilliseconds < 24)
        {
            return; // olay seliyle her harekette yeni geçiş başlatma / throttle
        }

        _sinceHover.Restart();
        if (_motionState == "accent")
        {
            _motion.ResetSheen();
        }

        _motionState = "hover";
        _motion.Animate(StudioMotion.Hover(Math.Clamp(dx, -1, 1), Math.Clamp(dy, -1, 1)), TimeSpan.FromMilliseconds(260),
            StudioMotion.CubicOut, null);
    }

    internal void OnImportPointerExited(object? sender, PointerEventArgs e) => EndHover();

    internal void EndHover()
    {
        if (_motionState == "hover" && _motion is not null)
        {
            _motionState = "settle";
            _motion.Animate(StudioMotion.Rest, TimeSpan.FromMilliseconds(450), StudioMotion.CubicOut, () =>
            {
                if (_motionState == "settle")
                {
                    _motionState = string.Empty;
                }
            });
        }
    }

    internal void OnStudioDragEnter(object? sender, DragEventArgs e)
    {
        _dragLeavePending = false;
        NoteActivity();
        if (!ImportCard.Classes.Contains("dropActive"))
        {
            ImportCard.Classes.Add("dropActive"); // bırakma alanı vurgusu statik kipte de / highlight also in static mode
        }

        if (!MotionEnabled || _motionState == "drag" || _motion is null)
        {
            return;
        }

        EndIntroOrAccent();
        _motionState = "drag";
        _motion.Animate(StudioMotion.Drag, DragReaction, StudioMotion.CubicOut, null);
    }

    internal void OnStudioDragLeave(object? sender, DragEventArgs e)
    {
        // İç öğeler arasında geçerken ayrıl/gir çiftleri gelir; yalnızca gerçekten çıkınca bırak.
        _dragLeavePending = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (_dragLeavePending)
            {
                ReleaseDrag();
            }
        }, DispatcherPriority.Background);
    }

    internal void OnStudioDrop(object? sender, DragEventArgs e)
    {
        _dragLeavePending = false;
        ReleaseDrag();
    }

    private void ReleaseDrag()
    {
        ImportCard.Classes.Remove("dropActive");
        if (_motionState == "drag" && _motion is not null)
        {
            _motionState = "settle";
            _motion.Animate(StudioMotion.Rest, TimeSpan.FromMilliseconds(420), StudioMotion.CubicOut, () =>
            {
                if (_motionState == "settle")
                {
                    _motionState = string.Empty;
                }
            });
        }
    }

    /// <summary>
    /// P009B-009: cam yalnızca gerçekten desteklenen dosya sürüklenirken ve içe aktarma izinliyken vurgulanır
    /// (tarama/iletişim kutusu gibi meşgul durumlarda <see cref="MainWindowViewModel.ImportFilesCommand"/>
    /// zaten yürütülemez, bu da aynı koşulu burada tekrar üretir). The glass highlights only while a genuinely
    /// supported file is dragged and import is allowed (busy states like scanning or an open dialog already make
    /// ImportFilesCommand non-executable, which this mirrors).
    /// </summary>
    private bool CanHighlightGlass(DragEventArgs e) =>
        DataContext is MainWindowViewModel vm && IsEffectivelyVisible && vm.ImportFilesCommand.CanExecute(null)
        && e.DataTransfer.Contains(DataFormat.File)
        && (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>()
            .Any(path => File.Exists(path) && MainWindowViewModel.IsSupportedImportPath(path));

    /// <summary>Testler için doğrudan çağrılabilir / directly callable for tests.</summary>
    internal void OnGlassDragEnter(bool allowed)
    {
        _glassDragLeavePending = false;
        SetGlassHighlight(allowed);
    }

    /// <summary>Testler için doğrudan çağrılabilir / directly callable for tests.</summary>
    internal void OnGlassDragLeave()
    {
        _glassDragLeavePending = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (_glassDragLeavePending)
            {
                SetGlassHighlight(false);
            }
        }, DispatcherPriority.Background);
    }

    /// <summary>Testler için doğrudan çağrılabilir / directly callable for tests.</summary>
    internal void OnGlassDrop()
    {
        _glassDragLeavePending = false;
        SetGlassHighlight(false);
    }

    private void SetGlassHighlight(bool active)
    {
        if (active)
        {
            if (!ScannerDropZone.Classes.Contains("active"))
            {
                ScannerDropZone.Classes.Add("active");
            }
        }
        else
        {
            ScannerDropZone.Classes.Remove("active");
        }
    }

    /// <summary>Meşgul duruma geçildiğinde (tarama, iletişim kutusu) camı anında söndürür / clears the glass
    /// the instant a busy state (scanning, dialog) makes import unavailable mid-drag.</summary>
    private void OnImportCanExecuteChanged(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && !vm.ImportFilesCommand.CanExecute(null))
        {
            SetGlassHighlight(false);
        }
    }
}
