using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Scanning;

/// <summary>
/// Tarama akışı — SİMÜLASYON testleri (<see cref="FakeScannerService"/>). Fiziksel cihaz testleri ayrıca raporlanır.
/// Scan flow — SIMULATION tests; physical-device tests are reported separately.
/// </summary>
public class ScanFlowTests
{
    private static readonly ScanDeviceInfo _wia = new(ScanDriverKind.Wia, "wia-1", "Örnek WIA tarayıcı");
    private static readonly ScanDeviceInfo _twain = new(ScanDriverKind.Twain, "twain-1", "Örnek TWAIN tarayıcı");

    private static readonly ScanDeviceCapabilities _flatbedOnly = new(
        [PaperSourceKind.Flatbed], [150, 300, 600], [ColorModeKind.Color, ColorModeKind.Grayscale],
        [PaperSizeKind.A4, PaperSizeKind.A5, PaperSizeKind.Letter]);

    private static async Task<(MainWindowViewModel Vm, FakeScannerService Fake, List<AppSettings> Saved)> CreateAsync(
        FakeScannerService? fake = null, AppSettings? settings = null, List<string>? deleted = null)
    {
        TestHelpers.ResetGlobals();
        fake ??= new FakeScannerService(_wia);
        var (vm, saved) = TestHelpers.CreateViewModel(settings, scanner: fake, deletePageFile: deleted is null ? null : deleted.Add);
        await vm.RefreshDevicesAsync();
        return (vm, fake, saved);
    }

    // ------------------------------------------------------------ Algılama / discovery

    [AvaloniaFact]
    public async Task Discovery_lists_real_service_devices_and_shows_ready()
    {
        var fake = new FakeScannerService(_wia, _twain) { Capabilities = _flatbedOnly };
        var (vm, _, _) = await CreateAsync(fake);

        Assert.Equal([_wia, _twain], vm.ScanPanel.Devices);
        Assert.Equal(_wia, vm.ScanPanel.SelectedDevice);
        Assert.Equal(ScannerStatus.Ready, vm.Welcome.Scanner.Status);
        Assert.Equal("Örnek WIA tarayıcı · WIA", vm.Welcome.StatusTitle);
        Assert.Equal("Örnek WIA tarayıcı · WIA", vm.ScannerPillText);
        Assert.True(vm.IsScanAvailable);
        Assert.True(vm.StartScanCommand.CanExecute(null));
        Assert.True(vm.RefreshScannersCommand.CanExecute(null));
        Assert.False(vm.Welcome.DuplexSupported);

        // Yalnızca camı olan cihaz için besleyici önerilmez (Brother DCP-1510 bulgusu) / no feeder hint for glass-only
        await WaitUntil(() => vm.ScanPanel.Capabilities is not null);
        Assert.Equal("Örnek WIA tarayıcı hazır. Belgeyi cama yerleştirin.", vm.ReadyBody);
    }

    [AvaloniaFact]
    public async Task No_device_means_not_found_and_scanning_stays_disabled()
    {
        var fake = new FakeScannerService();
        fake.FailingDrivers.Add(ScanDriverKind.Twain);
        var (vm, _, _) = await CreateAsync(fake);

        Assert.Empty(vm.ScanPanel.Devices);
        Assert.Equal(ScannerStatus.NotFound, vm.Welcome.Scanner.Status);
        Assert.Equal("Tarayıcı bulunamadı", vm.ReadyTitle);
        Assert.Contains("F4", vm.ReadyBody, StringComparison.Ordinal);
        Assert.False(vm.StartScanCommand.CanExecute(null));
        Assert.False(vm.CanPickScanner);
    }

    [AvaloniaFact]
    public async Task F4_refresh_finds_a_scanner_that_was_switched_on_later()
    {
        var fake = new FakeScannerService();
        var (vm, _, _) = await CreateAsync(fake);
        Assert.Equal(ScannerStatus.NotFound, vm.Welcome.Scanner.Status);

        fake.DevicesByDriver[ScanDriverKind.Wia] = [_wia];
        await vm.RefreshScannersCommand.ExecuteAsync(null);

        Assert.Equal(_wia, vm.ScanPanel.SelectedDevice);
        Assert.Equal(ScannerStatus.Ready, vm.Welcome.Scanner.Status);
    }

    [AvaloniaFact]
    public async Task The_last_used_scanner_is_remembered()
    {
        var (vm, _, saved) = await CreateAsync(new FakeScannerService(_wia, _twain));
        vm.ScanPanel.SelectedDevice = _twain;
        var last = saved[^1].LastScanSettings!;
        Assert.Equal("twain-1", last.DeviceId);
        Assert.Equal(ScanDriverKind.Twain, last.Driver);

        var (restarted, _, _) = await CreateAsync(new FakeScannerService(_wia, _twain), saved[^1]);
        Assert.Equal(_twain, restarted.ScanPanel.SelectedDevice);
    }

    [AvaloniaFact]
    public async Task Unsupported_device_options_are_disabled_and_settings_coerced()
    {
        var settings = AppSettings.Default with
        {
            HasCompletedOnboarding = true,
            LastScanSettings = new ScanSettings { PaperSource = PaperSourceKind.Duplex, Dpi = 1200, ColorMode = ColorModeKind.BlackAndWhite },
        };
        var (vm, _, saved) = await CreateAsync(new FakeScannerService(_wia) { Capabilities = _flatbedOnly }, settings);
        var panel = vm.ScanPanel;

        Assert.True(Option(panel.PaperSources, PaperSourceKind.Flatbed).IsEnabled);
        Assert.False(Option(panel.PaperSources, PaperSourceKind.Feeder).IsEnabled);
        Assert.False(Option(panel.PaperSources, PaperSourceKind.Duplex).IsEnabled);
        Assert.Equal("Bu tarayıcı desteklemiyor", Option(panel.PaperSources, PaperSourceKind.Duplex).ToolTip);
        Assert.False(Option(panel.ColorModes, ColorModeKind.BlackAndWhite).IsEnabled);
        Assert.False(Option(panel.DpiOptions, 1200).IsEnabled);
        Assert.False(Option(panel.PaperSizes, PaperSizeKind.A3).IsEnabled);

        var current = panel.CurrentSettings;
        Assert.Equal(PaperSourceKind.Flatbed, current.PaperSource);
        Assert.Equal(600, current.Dpi);
        Assert.Equal(ColorModeKind.Color, current.ColorMode);
        Assert.Equal(PaperSourceKind.Flatbed, saved[^1].LastScanSettings!.PaperSource);
        Assert.False(vm.Welcome.Profiles.Single(p => p.Kind == QuickProfileKind.Duplex).IsAvailable);
    }

    [AvaloniaFact]
    public void Turkish_source_names_follow_the_agreed_terms()
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel();
        Assert.Equal(["Tarayıcı camı", "Besleyici (ADF)", "Çift taraflı"], vm.ScanPanel.PaperSources.Select(o => o.Display));
    }

    // ------------------------------------------------------------ Tarama / scanning

    [AvaloniaFact]
    public async Task F2_scans_and_pages_arrive_on_the_shelf_as_scan_group_1()
    {
        var (vm, fake, _) = await CreateAsync();

        await vm.StartScanAsync();

        Assert.Equal(1, fake.ScanCalls);
        Assert.Equal(3, vm.Pages.Count);
        Assert.All(vm.Pages, p => Assert.False(p.IsDemo));
        Assert.All(vm.Pages, p => Assert.NotNull(p.Thumbnail));
        Assert.Equal(["Tarama 1"], vm.Groups.Select(g => g.Title));
        Assert.Equal(3, vm.CurrentPage!.Number); // son taranan sayfa önizlemede / newest page previewed
        Assert.NotNull(vm.PreviewImage);
        Assert.True(vm.IsDocumentDirty);
        Assert.False(vm.IsDemoContent);
        Assert.Equal("Tarama tamamlandı — 3 sayfa eklendi", vm.ScanMessageTitle);
        Assert.False(vm.IsScanInProgress);
        Assert.Equal("wia-1", fake.ScannedWith[0].DeviceId);
    }

    [AvaloniaFact]
    public async Task Adding_pages_creates_a_new_group_and_keeps_existing_pages()
    {
        var (vm, _, _) = await CreateAsync();
        await vm.StartScanAsync();
        var first = vm.Pages.ToList();

        Assert.Equal("Sayfa tara", vm.ScanButtonText);
        await vm.StartScanAsync();

        Assert.Equal(6, vm.Pages.Count);
        Assert.Equal(first, vm.Pages.Take(3));
        Assert.Equal(["Tarama 1", "Tarama 2"], vm.Groups.Select(g => g.Title));
        Assert.Equal([1, 2, 3, 4, 5, 6], vm.Pages.Select(p => p.Number));
    }

    /// <summary>
    /// P009B-008: cihaz gerçekten hazırsa karşılama kökenli tarama artık karşılamada kalır (önceden
    /// çalışma alanına anında geçilip gerçek alım orada görünmez olurdu); alım bitince gerçek sayfalar aktarılır.
    /// With a genuinely ready device, a welcome-origin scan stays on welcome until acquisition finishes.
    /// </summary>
    [AvaloniaFact]
    public async Task Welcome_new_scan_stays_on_welcome_until_acquisition_finishes()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeScannerService(_wia);
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: true, scanner: fake);
        await vm.RefreshDevicesAsync();
        Assert.Equal("Örnek WIA tarayıcı · WIA ile tara", vm.Welcome.NewScanSubtitle);

        var gate = new TaskCompletionSource();
        var remaining = new TaskCompletionSource();
        fake.BeforePage = (number, ct) => (number == 1 ? gate.Task : remaining.Task).WaitAsync(ct);
        vm.PrimaryScanCommand.Execute(null);

        // Gerçek alım sürerken (ilk sayfa henüz gelmedi) karşılama ekranında kalınır; gerçek durum orada görünür.
        // While the real acquisition runs (no page yet), the welcome screen stays up and shows the genuine state.
        Assert.True(vm.IsWelcomeVisible);
        Assert.True(vm.IsScanInProgress);
        Assert.True(vm.Welcome.IsScanAnimating); // tarama ışığı yalnızca gerçek taramada / beam only while scanning

        gate.SetResult();
        await WaitUntil(() => vm.Pages.Count > 0);
        Assert.True(vm.IsWelcomeVisible);
        Assert.True(vm.IsScanInProgress);
        Assert.True(vm.Welcome.IsScanAnimating);
        Assert.False(vm.ContinueDocumentCommand.CanExecute(null));
        remaining.SetResult();
        await WaitUntil(() => !vm.IsScanInProgress);
        Assert.False(vm.IsWelcomeVisible);
        Assert.Equal(3, vm.Pages.Count);
        Assert.False(vm.Welcome.IsScanAnimating);
    }

    /// <summary>P009B-008: hazır cihaz yoksa eski davranış korunur — boş çalışma alanına geçilir, otomatik tarama
    /// başlamaz. Without a ready device the previous behaviour is kept: an empty workspace opens, no auto-scan.</summary>
    [AvaloniaFact]
    public void Welcome_new_scan_without_a_device_still_opens_an_empty_workspace()
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: true);

        vm.NewScanCommand.Execute(null);

        Assert.False(vm.IsWelcomeVisible);
        Assert.False(vm.IsScanInProgress);
        Assert.Empty(vm.Pages);
    }

    /// <summary>P009B-008: karşılama kökenli tarama sıfır sayfayla iptal edilirse (iptal daha ilk sayfa gelmeden
    /// istenirse) karşılamada kalınır ve gerçek sonuç orada gösterilir; sayfa yoksa sessizce silinecek bir şey de
    /// yoktur. If a welcome-origin scan is cancelled before any page, the welcome screen stays up and shows the
    /// genuine result; with zero pages there is nothing to silently lose.</summary>
    [AvaloniaFact]
    public async Task Welcome_new_scan_cancelled_before_any_page_stays_on_welcome_with_the_real_message()
    {
        TestHelpers.ResetGlobals();
        var gate = new TaskCompletionSource();
        var fake = new FakeScannerService(_wia) { BeforePage = (_, ct) => gate.Task.WaitAsync(ct) };
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: true, scanner: fake);
        await vm.RefreshDevicesAsync();

        vm.PrimaryScanCommand.Execute(null);
        Assert.True(vm.IsWelcomeVisible);
        Assert.True(vm.EscapeCommand.CanExecute(null));
        vm.EscapeCommand.Execute(null);
        await WaitUntil(() => !vm.IsScanInProgress);

        Assert.True(vm.IsWelcomeVisible); // sıfır sayfa: karşılamadan çıkılmaz / zero pages: never leaves welcome
        Assert.Empty(vm.Pages);
        Assert.Equal("Tarama iptal edildi", vm.ScanMessageTitle);
        Assert.True(vm.HasWelcomeMessage);
    }

    [AvaloniaFact]
    public async Task Welcome_device_button_requests_cancel_and_keeps_the_scan_state_truthful()
    {
        TestHelpers.ResetGlobals();
        var gate = new TaskCompletionSource();
        var fake = new FakeScannerService(_wia) { BeforePage = (_, ct) => gate.Task.WaitAsync(ct) };
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: true, scanner: fake);
        await vm.RefreshDevicesAsync();

        Assert.True(vm.DeviceScanCommand.CanExecute(null));
        vm.DeviceScanCommand.Execute(null);
        Assert.True(vm.IsWelcomeVisible);
        Assert.True(vm.IsScanInProgress);
        Assert.True(vm.DeviceScanCommand.CanExecute(null));
        Assert.False(vm.PrimaryScanCommand.CanExecute(null));
        Assert.Equal("İptal", vm.DeviceScanLabel);
        vm.DeviceScanCommand.Execute(null);
        await WaitUntil(() => !vm.IsScanInProgress);
        Assert.True(vm.IsWelcomeVisible);
        Assert.False(vm.Welcome.IsScanAnimating);
        Assert.Equal(1, fake.ScanCalls);
        Assert.Equal("Taramayı başlat", vm.DeviceScanLabel);
        Assert.Empty(vm.Pages);
    }

    [AvaloniaFact]
    public async Task Only_one_scan_runs_at_a_time_and_the_ui_keeps_working()
    {
        var gate = new TaskCompletionSource();
        var fake = new FakeScannerService(_wia) { BeforePage = (_, _) => gate.Task };
        var (vm, _, _) = await CreateAsync(fake);

        var scan = vm.StartScanAsync();
        Assert.True(vm.IsScanInProgress);
        Assert.False(vm.StartScanCommand.CanExecute(null));
        Assert.False(vm.PrimaryScanCommand.CanExecute(null));
        Assert.False(vm.RefreshScannersCommand.CanExecute(null));
        await vm.StartScanAsync(); // ikinci çağrı yok sayılır / a second call is ignored
        Assert.Equal(1, fake.ScanCalls);

        // Tarama sürerken arayüz komutları çalışır, karşılamaya dönüş engellenir / UI stays responsive
        vm.ToggleThumbnailPanelCommand.Execute(null);
        Assert.False(vm.IsThumbnailPanelVisible);
        Assert.False(vm.GoHomeCommand.CanExecute(null));

        gate.SetResult();
        await scan;
        Assert.Equal(1, fake.MaxConcurrentScans);
        Assert.True(vm.StartScanCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Esc_cancels_safely_and_received_pages_are_kept()
    {
        var release = new SemaphoreSlim(0);
        var fake = new FakeScannerService(_wia)
        {
            PagesPerScan = 5,
            BeforePage = async (n, ct) =>
            {
                if (n > 2)
                {
                    await release.WaitAsync(ct).ConfigureAwait(true);
                }
            },
        };
        var (vm, _, _) = await CreateAsync(fake);

        var scan = vm.StartScanAsync();
        await WaitUntil(() => vm.Pages.Count == 2);
        Assert.Equal("2 sayfa alındı", vm.ScannedCountText);
        Assert.True(vm.EscapeCommand.CanExecute(null));
        vm.EscapeCommand.Execute(null);
        await scan;

        Assert.False(vm.IsScanInProgress);
        Assert.Equal(2, vm.Pages.Count);
        Assert.Equal("Tarama iptal edildi — 2 sayfa korundu", vm.ScanMessageTitle);
        Assert.False(vm.IsScanMessageError);
        Assert.True(vm.StartScanCommand.CanExecute(null));
    }

    /// <summary>
    /// Gerçek cihaz bulgusu (Brother DCP-1510, WIA): sürücü iptali kafa geçişi bitene kadar (~11 sn) uygulamaz.
    /// Bu sürede arayüz isteği hemen onaylar, ikinci iptali kabul etmez ve boş sahne "hazır" demez.
    /// Real-device finding: the driver honours cancel only after the head pass; the UI acknowledges at once.
    /// </summary>
    [AvaloniaFact]
    public async Task Slow_driver_cancel_is_acknowledged_at_once_and_existing_pages_are_kept()
    {
        var driverBusy = new SemaphoreSlim(0);
        var fake = new FakeScannerService(_wia) { PagesPerScan = 1 };
        var (vm, _, _) = await CreateAsync(fake);
        await vm.StartScanAsync(); // önceki 1 sayfa / one existing page
        Assert.Single(vm.Pages);

        // Sürücü iptal belirtecini yok sayar / the driver ignores the token until its pass ends
        fake.BeforePage = (_, _) => driverBusy.WaitAsync(CancellationToken.None);
        var scan = vm.StartScanAsync();
        Assert.True(vm.IsScanInProgress);
        Assert.Equal("Taranıyor…", vm.ScanningTitle);
        Assert.Equal("Taranıyor…", vm.ReadyTitle);
        Assert.StartsWith("Örnek WIA tarayıcı taranıyor", vm.ReadyBody, StringComparison.Ordinal);

        vm.EscapeCommand.Execute(null);
        Assert.True(vm.IsCancellingScan);
        Assert.True(vm.IsScanInProgress);
        Assert.Equal("İptal ediliyor…", vm.ScanningTitle);
        Assert.Equal("İptal ediliyor…", vm.ReadyTitle);
        Assert.False(vm.CancelScanCommand.CanExecute(null));
        Assert.False(vm.StartScanCommand.CanExecute(null));

        driverBusy.Release();
        await scan;
        Assert.False(vm.IsCancellingScan);
        Assert.False(vm.IsScanInProgress);
        Assert.Single(vm.Pages);
        Assert.Equal("Tarama iptal edildi", vm.ScanMessageTitle);
        Assert.Equal("Taranıyor…", vm.ScanningTitle);
        Assert.Equal("Taramaya hazır", vm.ReadyTitle);
    }

    [AvaloniaTheory]
    [InlineData(ScanErrorKind.PaperJam, "Kâğıt sıkıştı")]
    [InlineData(ScanErrorKind.FeederEmpty, "Besleyici boş")]
    [InlineData(ScanErrorKind.DeviceOffline, "Tarayıcı kapalı veya bağlantısı kesildi")]
    [InlineData(ScanErrorKind.DriverError, "Tarayıcı sürücüsü hatası")]
    [InlineData(ScanErrorKind.StorageError, "Taranan sayfa diske yazılamadı")]
    public async Task Errors_keep_earlier_pages_and_ask_to_check_the_paper_order(ScanErrorKind kind, string title)
    {
        var fake = new FakeScannerService(_wia) { PagesPerScan = 4 };
        var (vm, _, _) = await CreateAsync(fake);
        await vm.StartScanAsync(); // 4 önceki sayfa / 4 existing pages
        fake.Failure = (2, kind);

        await vm.StartScanAsync();

        Assert.Equal(6, vm.Pages.Count); // önceki 4 + hatadan önceki 2 / 4 earlier + 2 before the error
        Assert.Equal(title, vm.ScanMessageTitle);
        Assert.True(vm.IsScanMessageError);
        Assert.Contains("2 sayfa korundu", vm.ScanMessageBody, StringComparison.Ordinal);
        if (kind != ScanErrorKind.StorageError)
        {
            Assert.Contains("Kâğıt sırasını kontrol edin", vm.ScanMessageBody, StringComparison.Ordinal);
        }

        Assert.False(vm.IsScanInProgress);
        Assert.True(vm.StartScanCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task An_error_before_any_page_says_so_without_fake_pages()
    {
        var fake = new FakeScannerService(_wia) { Failure = (0, ScanErrorKind.DeviceBusy) };
        var (vm, _, _) = await CreateAsync(fake);

        await vm.StartScanAsync();

        Assert.Empty(vm.Pages);
        Assert.Empty(vm.Groups);
        Assert.Equal("Tarayıcı meşgul", vm.ScanMessageTitle);
        Assert.Equal("Tarayıcıyı kontrol edip yeniden deneyin.", vm.ScanMessageBody);
    }

    [AvaloniaFact]
    public async Task No_pages_and_no_error_is_reported_honestly()
    {
        var (vm, _, _) = await CreateAsync(new FakeScannerService(_wia) { PagesPerScan = 0 });
        await vm.StartScanAsync();
        Assert.Empty(vm.Pages);
        Assert.Equal("Hiç sayfa alınmadı", vm.ScanMessageTitle);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Percentage_is_shown_only_when_the_driver_reports_progress(bool real)
    {
        var gate = new TaskCompletionSource();
        var fake = new FakeScannerService(_wia) { ReportProgress = real, BeforePage = (_, _) => gate.Task };
        var (vm, _, _) = await CreateAsync(fake);

        var scan = vm.StartScanAsync();
        await WaitUntil(() => vm.IsScanInProgress && (!real || vm.HasRealProgress));
        await Task.Delay(50);
        TestHelpers.Pump();
        Assert.Equal(real, vm.HasRealProgress);
        Assert.Equal(real ? "Sayfa 1 · %50" : "Sayfa 1", vm.Welcome.StatusDetail);
        gate.SetResult();
        await scan;
    }

    // ------------------------------------------------------------ Veri güvenliği / data safety

    [AvaloniaFact]
    public async Task Closing_the_app_with_unsaved_scans_asks_first()
    {
        var (vm, _, _) = await CreateAsync();
        Assert.True(vm.RequestExit()); // sayfa yok → kapanabilir / nothing to lose

        await vm.StartScanAsync();
        var confirmed = false;
        vm.ExitConfirmed += (_, _) => confirmed = true;

        Assert.False(vm.RequestExit());
        Assert.True(vm.IsExitConfirmOpen);
        Assert.Contains("3 sayfa", vm.ExitBodyText, StringComparison.Ordinal);
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.IsExitConfirmOpen);
        Assert.Equal(3, vm.Pages.Count);

        Assert.False(vm.RequestExit());
        vm.ConfirmExitCommand.Execute(null);
        Assert.True(confirmed);
    }

    [AvaloniaFact]
    public async Task Discarding_the_document_removes_its_page_files_only_after_confirmation()
    {
        var deleted = new List<string>();
        var (vm, _, _) = await CreateAsync(deleted: deleted);
        await vm.StartScanAsync();
        var files = vm.Pages.Select(p => p.ImagePath).ToList();

        vm.GoHomeCommand.Execute(null);
        vm.NewScanCommand.Execute(null);
        Assert.Empty(deleted);
        vm.RequestDiscardCommand.Execute(null);
        Assert.Empty(deleted);
        vm.ConfirmDiscardCommand.Execute(null);

        Assert.Equal(files, deleted);
        await WaitUntil(() => !vm.IsScanInProgress);
    }

    // ------------------------------------------------------------ Arayüz / UI

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_dock_shows_progress_and_the_cancel_button_stops_the_scan(bool realProgress)
    {
        var gate = new TaskCompletionSource();
        var fake = new FakeScannerService(_wia) { ReportProgress = realProgress, BeforePage = (_, ct) => gate.Task.WaitAsync(ct) };
        var (vm, _, _) = await CreateAsync(fake);
        var window = TestHelpers.ShowWindow(vm);

        Assert.Equal("Örnek WIA tarayıcı · WIA", TestHelpers.Find<TextBlock>(window, "ScannerPillText").Text);
        Assert.True(TestHelpers.Find<Button>(window, "ScanButton").IsEffectivelyEnabled);
        window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.F2, RawInputModifiers.None);
        await WaitUntil(() => vm.IsScanInProgress && vm.HasRealProgress == realProgress);

        Assert.True(TestHelpers.Find<Control>(window, "ScanningPanel").IsEffectivelyVisible);
        var indeterminate = window.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("indet"));
        Assert.Equal(!realProgress, indeterminate.IsEffectivelyVisible); // sahte yüzde yok / no fake percentage
        var cancel = TestHelpers.Find<Button>(window, "CancelScanButton");
        Assert.True(cancel.IsEffectivelyEnabled);
        if (realProgress)
        {
            // Gerçek fare tıklaması. Not: headless ortamda çalışan animasyon varken fare girdisi iletilmiyor;
            // bu yüzden tıklama, belirli ilerleme (animasyonsuz) durumunda doğrulanır. Gerçek Windows'ta ayrıca denenir.
            TestHelpers.Click(cancel);
        }
        else
        {
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        }

        Assert.True(vm.ScanCancelRequested);
        await WaitUntil(() => !vm.IsScanInProgress);
        TestHelpers.Pump();
        Assert.False(TestHelpers.Find<Control>(window, "ScanningPanel").IsVisible);
        Assert.True(TestHelpers.Find<Control>(window, "ScanMessageBanner").IsEffectivelyVisible);
        window.Close();
    }

    private static OptionItem Option(IReadOnlyList<OptionItem> items, object value) => items.Single(o => Equals(o.Value, value));

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
            TestHelpers.Pump();
        }

        Assert.True(condition(), "Koşul zamanında sağlanmadı / condition not met in time");
    }
}
