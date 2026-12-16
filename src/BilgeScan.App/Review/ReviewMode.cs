#if DEBUG
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BilgeScan.App.ViewModels;
using BilgeScan.App.Views;

namespace BilgeScan.App.Review;

/// <summary>
/// YALNIZCA Debug derlemesinde ve açık komut satırı argümanıyla (<c>--inceleme durum</c>) çalışan görsel doğrulama
/// modu. Release derlemesinde bu kod hiç yoktur; üretimde demo belge asla otomatik yüklenmez.
/// Pencere odak almadan açılır (ShowActivated = false) ve tüm klavye girişi yutulur: kullanıcı o sırada başka bir
/// uygulamaya yazıyorsa hiçbir tuş Bilge Scan'e düşmez (OI-21). Sayfalar "DEMO" etiketli sahte görüntülerdir.
/// DEBUG-ONLY visual review mode, enabled only by an explicit argument. The window never takes focus and swallows
/// all keyboard input, so the user's typing elsewhere can never land in Bilge Scan. Pages are labelled DEMO images.
/// </summary>
internal sealed class ReviewMode
{
    private static readonly int[] _groups = [24, 36, 4];

    private ReviewMode(string state, string? readyFile)
    {
        State = state;
        ReadyFile = readyFile;
    }

    public string State { get; }

    public string? ReadyFile { get; }

    public static ReviewMode? TryParse(IReadOnlyList<string>? args)
    {
        if (args is null)
        {
            return null;
        }

        string? state = null;
        string? ready = null;
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == "--inceleme")
            {
                state = args[i + 1];
            }
            else if (args[i] == "--hazir")
            {
                ready = args[i + 1];
            }
        }

        return state is null ? null : new ReviewMode(state, ready);
    }

    /// <summary>Pencere gösterilmeden önce çağrılır / called before the window is shown.</summary>
    public void PrepareWindow(MainWindow window)
    {
        window.ShowActivated = false;
        window.AutoMaximize = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = new PixelPoint(0, 0);
        window.Title += " — DEMO / inceleme";
        window.AddHandler(InputElement.KeyDownEvent, Swallow, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.KeyUpEvent, Swallow, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.TextInputEvent, Swallow, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.Opened += (_, _) => Dispatcher.UIThread.Post(() => Apply(window), DispatcherPriority.Background);
    }

    private static void Swallow(object? sender, RoutedEventArgs e) => e.Handled = true;

    /// <summary>Gerçek cihaz algılaması yapan (demo sayfa yüklemeyen) durumlar / states using real discovery.</summary>
    private static readonly string[] _realDiscoveryStates = ["tarayici-karsilama", "tarayici-calisma"];

    /// <summary>
    /// Gerçek tarayıcı algılaması; sahte cihaz veya sayfa yok. Doğrulama asla gerçek bir tarama başlatmaz: cihaz
    /// açıkken "Yeni tarama" taramayı da başlattığı için yalnızca çalışma alanına geçilir (2026-12-08 bulgusu).
    /// Real discovery, nothing simulated; verification never starts a real scan.
    /// </summary>
    internal static async Task<string> ApplyRealDiscoveryAsync(MainWindowViewModel vm, string state)
    {
        await vm.RefreshDevicesAsync().ConfigureAwait(true);
        if (state == "tarayici-calisma")
        {
            vm.IsWelcomeVisible = false;
        }

        return FormattableString.Invariant(
            $"{state};karsilama={vm.IsWelcomeVisible};sayfa={vm.Pages.Count};cihaz={vm.ScanPanel.Devices.Count};durum={vm.DeviceStatus};tarama={vm.IsScanInProgress}");
    }

    private async void Apply(MainWindow window)
    {
        if (window.DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        string report;
        if (_realDiscoveryStates.Contains(State))
        {
            report = await ApplyRealDiscoveryAsync(vm, State).ConfigureAwait(true);
        }
        else
        {
            report = ApplyState(vm, State, State == "bos" ? [] : DemoPages(64));
        }

        // Çizim tamamlandıktan sonra hazır işareti ve gerçekleşen durum özeti (betik doğrular)
        // Ready flag plus a summary of the applied state, written after rendering (checked by the script)
        if (ReadyFile is { } ready)
        {
            DispatcherTimer.RunOnce(() => File.WriteAllText(ready, report), TimeSpan.FromSeconds(1.5));
        }
    }

    /// <summary>
    /// Durumu uygular ve "durum;karsilama=…;sayfa=…" özetini döndürür. Testler de bunu kullanır.
    /// Applies the state and returns a summary; also used by tests.
    /// </summary>
    internal static string ApplyState(MainWindowViewModel vm, string state, IReadOnlyList<string> pages)
    {
        if (pages.Count > 0)
        {
            vm.LoadDemoPages(pages, _groups);
        }

        // Uygulama karşılama ekranıyla açılır; çalışma alanı durumları için belgeye geçilir.
        // The app opens on the welcome screen; workspace states switch to the document first.
        if (state is not ("karsilama" or "soru" or "kaydetmeden-kapat"))
        {
            if (vm.HasPages)
            {
                vm.ContinueDocumentCommand.Execute(null);
            }
            else
            {
                vm.NewScanCommand.Execute(null);
            }
        }

        switch (state)
        {
            case "coklu":
                vm.ActivatePage(vm.Pages[23], toggle: false, extend: false);
                break;
            case "secim":
                vm.ActivatePage(vm.Pages[25], toggle: false, extend: false);
                vm.ActivatePage(vm.Pages[27], toggle: false, extend: true);
                break;
            case "izgara":
                vm.ActivatePage(vm.Pages[23], toggle: false, extend: false);
                vm.ToggleGridCommand.Execute(null);
                break;
            case "ayarlar":
                vm.ActivatePage(vm.Pages[23], toggle: false, extend: false);
                vm.ToggleScanSettingsCommand.Execute(null);
                break;
            case "raf-kapali":
                vm.ActivatePage(vm.Pages[23], toggle: false, extend: false);
                vm.ToggleThumbnailPanelCommand.Execute(null);
                break;
            case "kucuk-resim":
                vm.ActivatePage(vm.Pages[23], toggle: false, extend: false);
                vm.SetThumbnailSizeCommand.Execute(Core.Documents.ShelfThumbnailSize.Small);
                break;
            case "soru":
                vm.NewScanCommand.Execute(null);
                break;
            case "kaydetmeden-kapat":
                vm.NewScanCommand.Execute(null);
                vm.RequestDiscardCommand.Execute(null);
                break;
        }

        return FormattableString.Invariant(
            $"{state};karsilama={vm.IsWelcomeVisible};sayfa={vm.Pages.Count};secili={vm.SelectedPages.Count};izgara={vm.IsGridVisible};ayar={vm.IsScanSettingsOpen};raf={vm.IsThumbnailPanelVisible};soru={vm.IsNewDocumentConfirmOpen};kapat={vm.IsDiscardConfirmOpen}");
    }

    /// <summary>"DEMO" yazılı sahte A4 sayfalar (önbellekli) / labelled synthetic A4 pages (cached).</summary>
    private static List<string> DemoPages(int count)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-inceleme-sayfalari");
        Directory.CreateDirectory(dir);
        var paths = new List<string>();
        for (var i = 1; i <= count; i++)
        {
            var path = Path.Combine(dir, $"demo-sayfa-{i}.png");
            if (!File.Exists(path))
            {
                Render(path, i);
            }

            paths.Add(path);
        }

        return paths;
    }

    private static void Render(string path, int number)
    {
        const int width = 1240;
        const int height = 1754;
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            ctx.FillRectangle(Brushes.White, new Rect(0, 0, width, height));
            var ink = new SolidColorBrush(Color.FromRgb(0x33, 0x3D, 0x4A));
            var line = new SolidColorBrush(Color.FromRgb(0xC9, 0xD0, 0xDA));
            var accent = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB));
            ctx.FillRectangle(accent, new Rect(110, 120, 220, 18));
            Draw(ctx, $"DEMO — Örnek sayfa {number}", 54, FontWeight.Bold, ink, new Point(110, 170));
            Draw(ctx, "Bu görüntü arayüz incelemesi için üretilmiştir; gerçek tarama değildir.", 26, FontWeight.Normal,
                ink, new Point(110, 260));
            var rng = new Random(number);
            for (var row = 0; row < 26; row++)
            {
                var w = row % 7 == 6 ? 420 : 860 + rng.Next(-120, 120);
                ctx.FillRectangle(line, new Rect(110, 360 + (row * 48), w, 16), 8);
            }

            Draw(ctx, $"{number}", 26, FontWeight.Normal, ink, new Point(width / 2.0 - 8, 1650));
        }

        bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }

    private static void Draw(DrawingContext ctx, string text, double size, FontWeight weight, IBrush brush, Point origin)
    {
        var formatted = new FormattedText(text, System.Globalization.CultureInfo.GetCultureInfo("tr-TR"),
            FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), size, brush);
        ctx.DrawText(formatted, origin);
    }
}
#endif
