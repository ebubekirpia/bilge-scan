using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.App.ViewModels;
using BilgeScan.App.Views;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;

namespace BilgeScan.Tests.Support;

/// <summary>Testler için ortak yardımcılar / shared test helpers.</summary>
internal static class TestHelpers
{
    public static AppInfo FakeInfo { get; } = new(
        "0.1.0-p001",
        "Test runtime",
        "1.6.1",
        "LGPL-2.1-or-later",
        "https://github.com/cyanfish/naps2",
        "/tmp/BilgeScan/settings.json",
        ThirdPartyNoticesPath: Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md"));

    /// <summary>
    /// Çalışma alanı testleri için ViewModel: varsayılan olarak karşılama ekranı kapalı ve tanışma tamamlanmış
    /// olarak açılır (kullanıcının "Yeni tarama" ile çalışma alanına geçtiği durum). Karşılama testleri
    /// <paramref name="showWelcome"/> = true verir.
    /// View model for workspace tests: by default the welcome screen is dismissed and onboarding completed
    /// (as after the user pressed "New scan"). Welcome tests pass <paramref name="showWelcome"/> = true.
    /// </summary>
    public static (MainWindowViewModel Vm, List<AppSettings> Saved) CreateViewModel(
        AppSettings? settings = null,
        PlatformKind platform = PlatformKind.Windows,
        bool showWelcome = false,
        TimeProvider? clock = null,
        Func<Uri, Task<bool>>? openUri = null,
        IScannerService? scanner = null,
        Action<string>? deletePageFile = null,
        DocumentServices? documents = null)
    {
        var saved = new List<AppSettings>();
        var initial = settings ?? (showWelcome ? AppSettings.Default : AppSettings.Default with { HasCompletedOnboarding = true });
        var vm = new MainWindowViewModel(initial, saved.Add, FakeInfo, platform, clock, openUri, scanner, deletePageFile,
            documents);
        if (!showWelcome)
        {
            vm.IsWelcomeVisible = false;
        }

        return (vm, saved);
    }

    /// <summary>Dil ve temayı belirli bir başlangıç durumuna getirir. / Resets language and theme.</summary>
    public static void ResetGlobals(LanguagePreference language = LanguagePreference.Turkish, ThemePreference theme = ThemePreference.Light)
    {
        Localizer.Instance.Apply(language);
        App.Services.ThemeManager.Apply(theme);
    }

    public static MainWindow ShowWindow(MainWindowViewModel vm, double width = 1440, double height = 860)
    {
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        window.Show();
        Pump();
        return window;
    }

    /// <summary>Ada göre tek bir denetim bulur / finds one control by name.</summary>
    public static T Find<T>(Visual root, string name)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    /// <summary>Gerçek fare tıklaması (komut da çalışır) / real mouse click (also runs the command).</summary>
    public static void Click(Control control, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var window = (Window)TopLevel.GetTopLevel(control)!;
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseMove(center, modifiers);
        Dispatcher.UIThread.RunJobs();
        window.MouseDown(center, MouseButton.Left, modifiers);
        Dispatcher.UIThread.RunJobs();
        window.MouseUp(center, MouseButton.Left, modifiers);
        Pump();
    }

    public static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    public static IEnumerable<string> VisibleTexts(Visual root) =>
        root.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!);

    /// <summary>
    /// Arayüz incelemesi için sahte (DEMO) A4 sayfa görüntüleri üretir. Üzerlerinde açıkça "DEMO" yazar.
    /// Produces synthetic, clearly labelled DEMO A4 page images for UI review.
    /// </summary>
    public static IReadOnlyList<string> CreateDemoPages(int count)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-demo-pages");
        Directory.CreateDirectory(dir);
        var paths = new List<string>();
        for (var i = 1; i <= count; i++)
        {
            var path = Path.Combine(dir, $"demo-page-{i}.png");
            if (!File.Exists(path))
            {
                RenderDemoPage(path, i);
            }

            paths.Add(path);
        }

        return paths;
    }

    private static void RenderDemoPage(string path, int number)
    {
        const int width = 1240;  // A4 @ 150 DPI
        const int height = 1754;
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            ctx.FillRectangle(Brushes.White, new Rect(0, 0, width, height));
            var ink = new SolidColorBrush(Color.FromRgb(0x33, 0x3D, 0x4A));
            var line = new SolidColorBrush(Color.FromRgb(0xC9, 0xD0, 0xDA));
            var accent = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
            var typeface = new Typeface(FontFamily.Default);

            ctx.FillRectangle(accent, new Rect(110, 120, 220, 18));
            Draw(ctx, $"DEMO — Örnek sayfa {number}", 54, FontWeight.Bold, ink, typeface, new Point(110, 170));
            Draw(ctx, "Bu görüntü arayüz incelemesi için üretilmiştir; gerçek tarama değildir.", 26, FontWeight.Normal,
                ink, typeface, new Point(110, 260));

            var rng = new Random(number);
            for (var row = 0; row < 26; row++)
            {
                var y = 360 + (row * 48);
                var w = row % 7 == 6 ? 420 : 860 + rng.Next(-120, 120);
                ctx.FillRectangle(line, new Rect(110, y, w, 16), 8);
            }

            ctx.DrawRectangle(new Pen(line, 3), new Rect(110, 1640 - 20, 1020, 0.5));
            Draw(ctx, $"{number}", 26, FontWeight.Normal, ink, typeface, new Point(width / 2.0 - 8, 1650));
        }

        bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }

    private static void Draw(DrawingContext ctx, string text, double size, FontWeight weight, IBrush brush,
        Typeface typeface, Point origin)
    {
        var formatted = new FormattedText(text, System.Globalization.CultureInfo.GetCultureInfo("tr-TR"),
            FlowDirection.LeftToRight, new Typeface(typeface.FontFamily, FontStyle.Normal, weight), size, brush);
        ctx.DrawText(formatted, origin);
    }
}
