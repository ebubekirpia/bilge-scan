using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BilgeScan.App.Views;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Welcome;

/// <summary>
/// P007B-R3-1: Belge Stüdyosu süsünün kısa hareketleri. Açılış ilk kareden sonra bir kez çalışır, ~1,65 sn içinde biter
/// ve ardından hiçbir zamanlayıcı kalmaz; statik sürüm hiç hareket etmez; sürükleme hafif ayrılma verir.
/// Document Studio art motion: one intro after the first frame that ends; a static variant; a drag reaction.
/// </summary>
[Collection("StudioMotion")]
public class StudioMotionTests
{
    private readonly List<MainWindow> _windows = [];

    private (MainWindow Window, WelcomeView View) Show()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, ThemePreference.Light);
        var settings = new AppSettings
        {
            Language = LanguagePreference.Turkish, Theme = ThemePreference.Light, HasCompletedOnboarding = true, DisplayName = "Test",
        };
        var (vm, _) = TestHelpers.CreateViewModel(settings, showWelcome: true, clock: new FakeClock(10));
        var window = TestHelpers.ShowWindow(vm, 1440, 900);
        _windows.Add(window);
        return (window, TestHelpers.Find<WelcomeView>(window, "Welcome"));
    }

    // Close each window on its owning dispatcher before the headless application is torn down.
    private void CloseWindows()
    {
        foreach (var window in _windows)
        {
            var vm = window.DataContext as BilgeScan.App.ViewModels.MainWindowViewModel;
            window.Close();
            vm?.Dispose();
        }

        _windows.Clear();
    }

    private static void Snap(Window window, string name)
    {
        var dir = Environment.GetEnvironmentVariable("BILGESCAN_SCREENSHOT_DIR");
        if (string.IsNullOrEmpty(dir))
        {
            return;
        }

        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(dir, name + ".png"), PngBitmapEncoderOptions.Default);
    }

    private static void PumpFor(TimeSpan span, Action<TimeSpan>? each = null)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < span)
        {
            PumpDispatcherTurn();
            each?.Invoke(watch.Elapsed);
        }

        // A screenshot callback can block past the deadline. Drain the already-due dispatcher
        // timers once before inspecting the state; never extend the production animation duration.
        PumpDispatcherTurn();
    }

    private static void PumpDispatcherTurn()
    {
        using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(15)))
        {
            Dispatcher.UIThread.MainLoop(cts.Token);
        }

        TestHelpers.Pump();
    }

    [AvaloniaFact]
    public void Intro_starts_after_the_first_frame_runs_once_and_ends()
    {
        WelcomeView.MotionOverride = true;
        WelcomeView.ResetIntroForTests();
        try
        {
            // çizilmemiş görünüm: belgeler üst üste bekler, açılış kendiliğinden başlamaz
            var detached = new WelcomeView();
            Assert.Equal("merged intro", detached.StudioMotionState);

            WelcomeView.ResetIntroForTests();
            var (window, view) = Show(); // ShowWindow kareleri çizer → açılış ilk karelerden sonra başlar
            Assert.Contains("spread", view.StudioMotionState, StringComparison.Ordinal);
            var shots = new[] { 400, 800, 1200 };
            var next = 0;
            PumpFor(WelcomeView.IntroSpread + WelcomeView.IntroSettle + TimeSpan.FromMilliseconds(500), t =>
            {
                if (next < shots.Length && t.TotalMilliseconds >= shots[next])
                {
                    Snap(window, $"studio-{shots[next]}ms");
                    next++;
                }
            });

            Assert.Equal(string.Empty, view.StudioMotionState); // açılış bitti, dinlenme durumu
            Assert.False(view.IsStudioAnimating); // kare isteği kalmadı → boşta iş yok
            Snap(window, "studio-son");

            // aynı süreçte yeniden açılan karşılama ekranı açılışı tekrarlamaz
            var (_, second) = Show();
            Assert.Equal(string.Empty, second.StudioMotionState);
        }
        finally
        {
            CloseWindows();
            WelcomeView.MotionOverride = null;
        }
    }

    [AvaloniaFact]
    public void Static_variant_never_moves()
    {
        WelcomeView.MotionOverride = false;
        WelcomeView.ResetIntroForTests();
        try
        {
            var (window, view) = Show();
            TestHelpers.Pump();
            TestHelpers.Pump();
            Assert.Equal(string.Empty, view.StudioMotionState);
            Snap(window, "studio-statik");
            view.OnStudioDragEnter(null, null!);
            Assert.Equal(string.Empty, view.StudioMotionState);
        }
        finally
        {
            CloseWindows();
            WelcomeView.MotionOverride = null;
        }
    }

    [AvaloniaFact]
    public void Dragging_spreads_the_sheets_and_leaving_or_dropping_restores_them()
    {
        WelcomeView.MotionOverride = true;
        WelcomeView.ResetIntroForTests();
        try
        {
            var (window, view) = Show();
            view.OnStudioDragEnter(null, null!); // sürükleme açılışı keser
            Assert.Equal("drag", view.StudioMotionState);
            Assert.True(view.IsDropHighlighted); // bırakma alanı çerçevesi/zemini vurgulu
            PumpFor(TimeSpan.FromMilliseconds(450));
            Snap(window, "studio-surukleme");
            Assert.False(view.IsStudioAnimating);

            // iç öğeler arasında geçiş: ayrıl + gir aynı turda → durum korunur
            view.OnStudioDragLeave(null, null!);
            view.OnStudioDragEnter(null, null!);
            TestHelpers.Pump();
            Assert.Equal("drag", view.StudioMotionState);

            view.OnStudioDragLeave(null, null!);
            TestHelpers.Pump();
            Assert.False(view.IsDropHighlighted);
            PumpFor(TimeSpan.FromMilliseconds(600));
            Assert.Equal(string.Empty, view.StudioMotionState);

            view.OnStudioDragEnter(null, null!);
            view.OnStudioDrop(null, null!);
            Assert.False(view.IsDropHighlighted);
            PumpFor(TimeSpan.FromMilliseconds(600));
            Assert.Equal(string.Empty, view.StudioMotionState);
            Assert.False(view.IsStudioAnimating);
        }
        finally
        {
            CloseWindows();
            WelcomeView.MotionOverride = null;
        }
    }

    [AvaloniaFact]
    public void Ambient_accent_plays_briefly_then_stops_and_the_scheduler_sleeps_without_activity()
    {
        WelcomeView.MotionOverride = true;
        WelcomeView.ResetIntroForTests();
        var sleep = WelcomeView.SleepAfter;
        try
        {
            var (window, view) = Show();
            PumpFor(WelcomeView.IntroSpread + WelcomeView.IntroSettle + TimeSpan.FromMilliseconds(400));
            Assert.Equal(string.Empty, view.StudioMotionState);
            Assert.True(view.IsAmbientAwake); // açılıştan sonra ortam zamanlayıcısı uyanık

            view.PlayAccent();
            Assert.Equal("accent", view.StudioMotionState);
            var shots = new[] { 450, 900, 1350 };
            var next = 0;
            PumpFor(WelcomeView.AccentHalf + WelcomeView.AccentHalf + TimeSpan.FromMilliseconds(400), t =>
            {
                if (next < shots.Length && t.TotalMilliseconds >= shots[next])
                {
                    Snap(window, $"studio-vurgu-{shots[next]}ms");
                    next++;
                }
            });
            Assert.Equal(string.Empty, view.StudioMotionState);
            Assert.False(view.IsStudioAnimating); // vurgu bitti, geçiş zamanlayıcısı yok

            // etkinlik yoksa uyku: zamanlayıcı durur
            WelcomeView.SleepAfter = TimeSpan.Zero;
            view.AmbientTickForTests();
            Assert.False(view.IsAmbientAwake);
        }
        finally
        {
            WelcomeView.SleepAfter = sleep;
            CloseWindows();
            WelcomeView.MotionOverride = null;
        }
    }

    [AvaloniaFact]
    public void Hover_parallax_follows_the_pointer_and_settles_when_leaving()
    {
        WelcomeView.MotionOverride = true;
        WelcomeView.ResetIntroForTests();
        try
        {
            var (window, view) = Show();
            PumpFor(WelcomeView.IntroSpread + WelcomeView.IntroSettle + TimeSpan.FromMilliseconds(400));
            view.HoverAt(0.9, -0.6);
            Assert.Equal("hover", view.StudioMotionState);
            PumpFor(TimeSpan.FromMilliseconds(400));
            Snap(window, "studio-uzerinde");
            Assert.False(view.IsStudioAnimating);

            view.EndHover();
            PumpFor(TimeSpan.FromMilliseconds(600));
            Assert.Equal(string.Empty, view.StudioMotionState);
            Assert.False(view.IsStudioAnimating);
        }
        finally
        {
            CloseWindows();
            WelcomeView.MotionOverride = null;
        }
    }

    /// <summary>
    /// P009B-009: tarayıcı camı yalnızca geçerli (desteklenen) dosya sürüklenirken ve içe aktarma izinliyken
    /// vurgulanır; geçersiz yük camı asla vurgulamaz, ayrılma ve bırakma vurguyu güvenilir şekilde kaldırır.
    /// The scanner glass highlights only for an allowed (valid) file drag while import is permitted; an
    /// invalid payload never highlights it, and leaving or dropping reliably clears the highlight.
    /// </summary>
    [AvaloniaFact]
    public void Glass_highlights_only_for_allowed_file_drag_and_clears_on_leave_or_drop()
    {
        WelcomeView.MotionOverride = true;
        WelcomeView.ResetIntroForTests();
        try
        {
            var (window, view) = Show();
            Assert.False(view.IsGlassDropHighlighted); // boşta vurgu yok / no highlight while idle

            view.OnGlassDragEnter(allowed: false); // desteklenmeyen/engelli yük / unsupported or blocked payload
            Assert.False(view.IsGlassDropHighlighted);

            view.OnGlassDragEnter(allowed: true); // geçerli dosya, içe aktarma izinli / valid file, import permitted
            Assert.True(view.IsGlassDropHighlighted);
            Snap(window, "studio-cam-surukleme");

            view.OnGlassDragLeave();
            TestHelpers.Pump();
            Assert.False(view.IsGlassDropHighlighted); // ayrılınca güvenilir şekilde kalkar / leave clears reliably

            view.OnGlassDragEnter(allowed: true);
            Assert.True(view.IsGlassDropHighlighted);
            view.OnGlassDrop();
            Assert.False(view.IsGlassDropHighlighted); // bırakınca anında kalkar / drop clears immediately
        }
        finally
        {
            CloseWindows();
            WelcomeView.MotionOverride = null;
        }
    }

    /// <summary>
    /// P009B-009: sürükleme sürerken meşgul bir duruma geçilirse (ör. bir iletişim kutusu açılırsa),
    /// içe aktarma artık izinli olmadığından cam vurgusu anında kalkar — sonraki sürüklemeye kadar beklemez.
    /// If a busy state begins mid-drag (e.g. a dialog opens), import is no longer permitted, so the glass
    /// highlight clears immediately rather than waiting for the next drag-over tick.
    /// </summary>
    [AvaloniaFact]
    public void Glass_highlight_clears_when_a_busy_state_begins_mid_drag()
    {
        WelcomeView.MotionOverride = true;
        WelcomeView.ResetIntroForTests();
        try
        {
            var (_, view) = Show();
            var vm = (BilgeScan.App.ViewModels.MainWindowViewModel)view.DataContext!;

            view.OnGlassDragEnter(allowed: true);
            Assert.True(view.IsGlassDropHighlighted);

            vm.OpenSupportCommand.Execute(null); // iletişim kutusu açılır → ImportFilesCommand artık yürütülemez
            Assert.False(view.IsGlassDropHighlighted);
        }
        finally
        {
            CloseWindows();
            WelcomeView.MotionOverride = null;
        }
    }
    [Theory]
    [InlineData("document.PDF", true)]
    [InlineData("photo.jpeg", true)]
    [InlineData("scan.TIFF", true)]
    [InlineData("program.exe", false)]
    [InlineData("document.pdf.exe", false)]
    [InlineData("folder", false)]
    public void Glass_file_type_policy_matches_the_import_picker(string path, bool supported)
    {
        Assert.Equal(supported, BilgeScan.App.ViewModels.MainWindowViewModel.IsSupportedImportPath(path));
    }

}
