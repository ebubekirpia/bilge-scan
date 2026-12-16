using Avalonia.Headless.XUnit;
using BilgeScan.App.Localization;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Personalization;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Infrastructure.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Welcome;

/// <summary>
/// Selamlama, hitap adı (saklama/değiştirme/silme/atlama), kısayol koşulları, tarayıcı durumu ve hızlı profiller.
/// Greeting, display name (store/change/remove/skip), shortcut conditions, scanner status and quick profiles.
/// </summary>
public class WelcomeLogicTests
{
    // ---------------------------------------------------------------- Selamlama / greeting

    [AvaloniaTheory]
    [InlineData(5, 0, GreetingPeriod.Morning)]
    [InlineData(11, 59, GreetingPeriod.Morning)]
    [InlineData(12, 0, GreetingPeriod.Afternoon)]
    [InlineData(17, 59, GreetingPeriod.Afternoon)]
    [InlineData(18, 0, GreetingPeriod.Evening)]
    [InlineData(22, 59, GreetingPeriod.Evening)]
    [InlineData(23, 0, GreetingPeriod.Night)]
    [InlineData(0, 0, GreetingPeriod.Night)]
    [InlineData(4, 59, GreetingPeriod.Night)]
    public void Greeting_period_follows_the_agreed_hour_ranges(int hour, int minute, GreetingPeriod expected) =>
        Assert.Equal(expected, Greeting.PeriodFor(new TimeOnly(hour, minute)));

    [AvaloniaTheory]
    [InlineData(LanguagePreference.Turkish, 8, "Ebubekir", "Günaydın, Ebubekir")]
    [InlineData(LanguagePreference.Turkish, 13, "Ebubekir", "İyi günler, Ebubekir")]
    [InlineData(LanguagePreference.Turkish, 19, "Ebubekir", "İyi akşamlar, Ebubekir")]
    [InlineData(LanguagePreference.Turkish, 2, "Ebubekir", "İyi geceler, Ebubekir")]
    [InlineData(LanguagePreference.Turkish, 8, null, "Günaydın")]
    [InlineData(LanguagePreference.English, 8, "Ebubekir", "Good morning, Ebubekir")]
    [InlineData(LanguagePreference.English, 13, null, "Good afternoon")]
    [InlineData(LanguagePreference.English, 19, null, "Good evening")]
    [InlineData(LanguagePreference.English, 23, "Ebubekir", "Good night, Ebubekir")]
    public void Greeting_text_uses_local_time_language_and_optional_name(LanguagePreference language, int hour,
        string? name, string expected)
    {
        TestHelpers.ResetGlobals(language);
        var (vm, _) = Create(new AppSettings { HasCompletedOnboarding = true, DisplayName = name }, hour);
        Assert.Equal(expected, vm.Welcome.GreetingText);
        TestHelpers.ResetGlobals();
    }

    [AvaloniaFact]
    public void Greeting_refreshes_when_the_clock_moves_and_when_language_changes()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var clock = new FakeClock(11, 59);
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true, DisplayName = "Ebubekir" },
            showWelcome: true, clock: clock);
        Assert.Equal("Günaydın, Ebubekir", vm.Welcome.GreetingText);

        clock.Set(12, 0);
        vm.Welcome.RefreshGreeting();
        Assert.Equal("İyi günler, Ebubekir", vm.Welcome.GreetingText);

        Localizer.Instance.Apply(LanguagePreference.English);
        Assert.Equal("Good afternoon, Ebubekir", vm.Welcome.GreetingText);
        TestHelpers.ResetGlobals();
    }

    // ---------------------------------------------------------------- Hitap adı kuralları / name policy

    [AvaloniaTheory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  Ebubekir  ", "Ebubekir")]
    [InlineData("Ayşe   Nur", "Ayşe Nur")]
    [InlineData("Eb\u0000ubekir​", "Ebubekir")]
    [InlineData("İrem\r\n", "İrem")]
    public void Display_name_is_cleaned(string? input, string? expected) =>
        Assert.Equal(expected, DisplayNamePolicy.Normalize(input));

    [AvaloniaFact]
    public void Display_name_is_capped_at_the_maximum_length()
    {
        var name = DisplayNamePolicy.Normalize(new string('a', 100));
        Assert.Equal(DisplayNamePolicy.MaxLength, name!.Length);
    }

    // ---------------------------------------------------------------- Tanışma / onboarding

    [AvaloniaFact]
    public void First_run_shows_onboarding_and_welcome()
    {
        var (vm, _) = Create(AppSettings.Default, 9);
        Assert.True(vm.IsWelcomeVisible);
        Assert.True(vm.IsOnboardingVisible);
        Assert.Null(vm.Settings.DisplayName);
    }

    [AvaloniaFact]
    public void Starting_with_a_name_stores_it_locally_and_greets_with_it()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, saved) = Create(AppSettings.Default, 9);
        vm.OnboardingName = "  Ebubekir ";
        vm.CompleteOnboardingCommand.Execute(null);

        Assert.False(vm.IsOnboardingVisible);
        Assert.True(vm.IsWelcomeVisible);
        var last = saved[^1];
        Assert.Equal("Ebubekir", last.DisplayName);
        Assert.True(last.HasCompletedOnboarding);
        Assert.Equal("Günaydın, Ebubekir", vm.Welcome.GreetingText);
        Assert.Equal("Ebubekir", vm.EditableDisplayName);
    }

    [AvaloniaFact]
    public void Starting_without_a_name_is_allowed()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, saved) = Create(AppSettings.Default, 9);
        vm.CompleteOnboardingCommand.Execute(null);

        Assert.False(vm.IsOnboardingVisible);
        Assert.Null(saved[^1].DisplayName);
        Assert.True(saved[^1].HasCompletedOnboarding);
        Assert.Equal("Günaydın", vm.Welcome.GreetingText);
    }

    [AvaloniaFact]
    public void Skipping_never_asks_again_and_keeps_no_name()
    {
        var (vm, saved) = Create(AppSettings.Default, 9);
        vm.OnboardingName = "Yazıldı ama atlandı";
        vm.SkipOnboardingCommand.Execute(null);

        Assert.False(vm.IsOnboardingVisible);
        Assert.Null(saved[^1].DisplayName);
        Assert.True(saved[^1].HasCompletedOnboarding);

        // Sonraki açılış / next launch
        var (next, _) = Create(saved[^1], 9);
        Assert.False(next.IsOnboardingVisible);
        Assert.True(next.IsWelcomeVisible);
    }

    [AvaloniaFact]
    public void Name_can_be_changed_and_removed_from_settings()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, saved) = Create(new AppSettings { HasCompletedOnboarding = true, DisplayName = "Ebubekir" }, 20);
        Assert.Equal("Ebubekir", vm.EditableDisplayName);

        vm.EditableDisplayName = " Bekir ";
        vm.SaveDisplayNameCommand.Execute(null);
        Assert.Equal("Bekir", saved[^1].DisplayName);
        Assert.Equal("Bekir", vm.EditableDisplayName);
        Assert.Equal("İyi akşamlar, Bekir", vm.Welcome.GreetingText);

        vm.RemoveDisplayNameCommand.Execute(null);
        Assert.Null(saved[^1].DisplayName);
        Assert.Null(vm.EditableDisplayName);
        Assert.Equal("İyi akşamlar", vm.Welcome.GreetingText);
        Assert.False(vm.IsOnboardingVisible);
    }

    [AvaloniaFact]
    public void Saving_an_empty_name_in_settings_removes_it()
    {
        var (vm, saved) = Create(new AppSettings { HasCompletedOnboarding = true, DisplayName = "Ebubekir" }, 9);
        vm.EditableDisplayName = "   ";
        vm.SaveDisplayNameCommand.Execute(null);
        Assert.Null(saved[^1].DisplayName);
    }

    [AvaloniaFact]
    public void Name_and_onboarding_state_survive_a_restart_through_the_settings_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-name-" + Guid.NewGuid().ToString("N"));
        var store = new JsonSettingsStore(Path.Combine(dir, "settings.json"), PlatformKind.Windows);
        try
        {
            var vm = new MainWindowViewModel(store.Load(), s => store.Save(s), TestHelpers.FakeInfo, PlatformKind.Windows,
                new FakeClock(9));
            Assert.True(vm.IsOnboardingVisible);
            vm.OnboardingName = "Ebubekir";
            vm.CompleteOnboardingCommand.Execute(null);

            var reloaded = store.Load();
            Assert.Equal("Ebubekir", reloaded.DisplayName);
            Assert.True(reloaded.HasCompletedOnboarding);
            var json = File.ReadAllText(store.FilePath);
            Assert.Contains("\"displayName\": \"Ebubekir\"", json, StringComparison.Ordinal);

            var again = new MainWindowViewModel(reloaded, s => store.Save(s), TestHelpers.FakeInfo, PlatformKind.Windows,
                new FakeClock(9));
            Assert.False(again.IsOnboardingVisible);
            again.RemoveDisplayNameCommand.Execute(null);
            Assert.Null(store.Load().DisplayName);
            Assert.DoesNotContain("Ebubekir", File.ReadAllText(store.FilePath), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void Settings_from_older_versions_show_onboarding_once()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-old-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, """{ "schemaVersion": 1, "theme": "Dark", "language": "Turkish" }""");
        try
        {
            var loaded = new JsonSettingsStore(path, PlatformKind.Windows).Load();
            Assert.False(loaded.HasCompletedOnboarding);
            Assert.Null(loaded.DisplayName);
            Assert.Equal(ThemePreference.Dark, loaded.Theme);

            // Dosyada olmayan alanlar varsayılanlarını korur (Windows doğrulamasında bulunan hata).
            // Fields missing from the file keep their defaults (bug found during Windows verification).
            Assert.True(loaded.IsThumbnailPanelVisible);
            Assert.True(loaded.IsScanPanelVisible);
            Assert.Equal(AppSettings.DefaultThumbnailPanelWidth, loaded.ThumbnailPanelWidth);
            Assert.Equal(AppSettings.DefaultScanPanelWidth, loaded.ScanPanelWidth);
            Assert.Equal(ScanSettings.DefaultFor(PlatformKind.Windows), loaded.LastScanSettings);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void Partial_scan_settings_keep_their_defaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-partial-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "settings.json");
        File.WriteAllText(path, "\uFEFF{ \"lastScanSettings\": { \"dpi\": 600 } }");
        try
        {
            var loaded = new JsonSettingsStore(path, PlatformKind.Windows).Load();
            Assert.Equal(600, loaded.LastScanSettings!.Dpi);
            Assert.Equal(ColorModeKind.Color, loaded.LastScanSettings.ColorMode);
            Assert.Equal(PaperSizeKind.A4, loaded.LastScanSettings.PaperSize);
            Assert.Equal(ScanDriverKind.Wia, loaded.LastScanSettings.Driver);
            Assert.True(loaded.IsThumbnailPanelVisible);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---------------------------------------------------------------- Kısayollar / shortcuts

    [AvaloniaFact]
    public void New_scan_shortcut_works_only_on_the_welcome_screen_without_dialogs_or_onboarding()
    {
        var (vm, _) = Create(new AppSettings { HasCompletedOnboarding = true }, 9);
        Assert.True(vm.NewScanCommand.CanExecute(null));

        vm.OpenSettingsCommand.Execute(null);
        Assert.False(vm.NewScanCommand.CanExecute(null));
        vm.CloseDialogCommand.Execute(null);
        Assert.True(vm.NewScanCommand.CanExecute(null));

        vm.OpenSupportCommand.Execute(null);
        Assert.False(vm.NewScanCommand.CanExecute(null));
        vm.CloseDialogCommand.Execute(null);

        vm.NewScanCommand.Execute(null);
        Assert.False(vm.IsWelcomeVisible);
        Assert.False(vm.NewScanCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void Shortcuts_are_blocked_while_onboarding_is_open()
    {
        var (vm, _) = Create(AppSettings.Default, 9);
        Assert.True(vm.IsOnboardingVisible);
        Assert.False(vm.NewScanCommand.CanExecute(null));
        vm.SkipOnboardingCommand.Execute(null);
        Assert.True(vm.NewScanCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void Shortcuts_are_blocked_during_a_scan()
    {
        var (vm, _) = Create(new AppSettings { HasCompletedOnboarding = true }, 9);
        vm.Welcome.SetScannerState(new ScannerState(ScannerStatus.Scanning, "Test", 1, 0.5));
        Assert.False(vm.NewScanCommand.CanExecute(null));
        vm.Welcome.SetScannerState(ScannerState.NotAvailable);
        Assert.True(vm.NewScanCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void Import_and_refresh_shortcuts_stay_disabled_until_their_phases()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = Create(new AppSettings { HasCompletedOnboarding = true }, 9);
        Assert.False(vm.ImportFilesCommand.CanExecute(null));
        Assert.False(vm.RefreshScannersCommand.CanExecute(null));
        Assert.Contains("P004", vm.ImportToolTip, StringComparison.Ordinal);
        Assert.Equal("Bu sistemde tarama kullanılamıyor", vm.RefreshToolTip); // hizmet yok / no service
        Assert.Equal("F2", App.Services.AppShortcuts.NewScanText);
        Assert.Equal("F3", App.Services.AppShortcuts.ImportFilesText);
        Assert.Equal("F4", App.Services.AppShortcuts.RefreshScannersText);
    }

    // ---------------------------------------------------------------- Tarayıcı durumu / scanner status

    [AvaloniaFact]
    public void Without_scanner_integration_no_device_is_shown_and_the_beam_is_static()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = Create(new AppSettings { HasCompletedOnboarding = true }, 9);
        var welcome = vm.Welcome;

        Assert.Equal(ScannerStatus.NotAvailable, welcome.Scanner.Status);
        Assert.False(welcome.Scanner.HasDevice);
        Assert.False(welcome.IsScannerReady);
        Assert.False(welcome.IsScanAnimating);
        Assert.Equal("Bu sistemde tarama kullanılamıyor", welcome.StatusTitle);
        Assert.False(welcome.HasStatusDetail);
        Assert.Equal("Tarama alanını açar", welcome.NewScanSubtitle);
    }

    [AvaloniaFact]
    public void Scanner_states_map_to_texts_and_only_scanning_moves_the_beam()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = Create(new AppSettings { HasCompletedOnboarding = true }, 9);
        var w = vm.Welcome;

        w.SetScannerState(new ScannerState(ScannerStatus.Searching));
        Assert.Equal("Tarayıcı aranıyor…", w.StatusTitle);
        Assert.False(w.IsScanAnimating);

        w.SetScannerState(new ScannerState(ScannerStatus.Ready, "Cihaz A"));
        Assert.Equal("Cihaz A", w.StatusTitle);
        Assert.Equal("Hazır", w.StatusDetail);
        Assert.Equal("Cihaz A ile tara", w.NewScanSubtitle);
        Assert.True(w.IsStatusReady);
        Assert.False(w.IsScanAnimating);

        w.SetScannerState(new ScannerState(ScannerStatus.NotFound));
        Assert.Equal("Tarayıcı bulunamadı", w.StatusTitle);
        Assert.Equal("Tarayıcıyı bağlayıp F4 ile yenileyin", w.NewScanSubtitle);
        Assert.True(w.IsStatusNotFound);

        w.SetScannerState(new ScannerState(ScannerStatus.Busy, "Cihaz A"));
        Assert.Equal("Meşgul", w.StatusDetail);
        Assert.True(w.IsStatusBusy);
        Assert.False(w.IsScanAnimating);

        w.SetScannerState(new ScannerState(ScannerStatus.Scanning, "Cihaz A", 2, 0.4));
        Assert.Equal("Taranıyor", w.StatusTitle);
        Assert.Equal("Sayfa 2 · %40", w.StatusDetail);
        Assert.True(w.IsScanAnimating);

        // Tarama bitti veya iptal edildi → ışık durur / scan finished or cancelled → beam stops
        w.SetScannerState(new ScannerState(ScannerStatus.Ready, "Cihaz A"));
        Assert.False(w.IsScanAnimating);
    }

    // ---------------------------------------------------------------- Hızlı profiller / quick profiles

    [AvaloniaFact]
    public void Quick_profiles_update_scan_settings_and_selection()
    {
        var (vm, saved) = Create(new AppSettings { HasCompletedOnboarding = true }, 9);
        var profiles = vm.Welcome.Profiles;
        var document = profiles.Single(p => p.Kind == QuickProfileKind.Document);
        var photo = profiles.Single(p => p.Kind == QuickProfileKind.Photo);
        Assert.True(document.IsSelected);
        Assert.False(photo.IsSelected);

        photo.SelectCommand.Execute(null);
        Assert.Equal(600, vm.ScanPanel.CurrentSettings.Dpi);
        Assert.Equal(600, saved[^1].LastScanSettings!.Dpi);
        Assert.True(photo.IsSelected);
        Assert.False(document.IsSelected);

        // Sağ panelden 200 DPI seçilirse hiçbir çözünürlük profili seçili görünmez
        vm.ScanPanel.SelectedDpi = vm.ScanPanel.DpiOptions.Single(o => (int)o.Value == 200);
        Assert.False(photo.IsSelected);
        Assert.False(document.IsSelected);
    }

    [AvaloniaFact]
    public void Duplex_is_never_shown_as_active_without_a_supporting_device()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = Create(new AppSettings { HasCompletedOnboarding = true }, 9);
        var duplex = vm.Welcome.Profiles.Single(p => p.Kind == QuickProfileKind.Duplex);
        Assert.False(duplex.IsAvailable);
        Assert.False(duplex.IsSelected);
        Assert.False(duplex.SelectCommand.CanExecute(null));
        Assert.Equal("Tarayıcı özellikleri henüz doğrulanmadı.", vm.Welcome.ProfileNote);

        vm.Welcome.SetDuplexSupport(false);
        Assert.False(duplex.IsAvailable);
        Assert.Equal("Çift taraflı: bu tarayıcı desteklemiyor.", vm.Welcome.ProfileNote);

        vm.Welcome.SetDuplexSupport(true);
        Assert.True(duplex.SelectCommand.CanExecute(null));
        Assert.Equal("Çift taraflı: bu tarayıcı destekliyor.", vm.Welcome.ProfileNote);
    }

    [AvaloniaFact]
    public void Quick_profile_rules()
    {
        var start = ScanSettings.DefaultFor(PlatformKind.Windows) with { Dpi = 150, ColorMode = ColorModeKind.Grayscale };
        Assert.Null(QuickProfiles.MatchResolution(start));
        var document = QuickProfiles.Apply(start, QuickProfileKind.Document);
        Assert.Equal((300, ColorModeKind.Color), (document.Dpi, document.ColorMode));
        Assert.Equal(QuickProfileKind.Document, QuickProfiles.MatchResolution(document));
        Assert.Equal(QuickProfileKind.Photo, QuickProfiles.MatchResolution(QuickProfiles.Apply(start, QuickProfileKind.Photo)));
        Assert.Equal(PaperSourceKind.Duplex, QuickProfiles.Apply(start, QuickProfileKind.Duplex).PaperSource);
    }

    // ---------------------------------------------------------------- PİA bağlantısı / PİA link

    [AvaloniaFact]
    public async Task Pia_logo_opens_the_website_in_the_default_browser()
    {
        var opened = new List<Uri>();
        var (vm, _) = TestHelpers.CreateViewModel(showWelcome: true, clock: new FakeClock(9), openUri: uri =>
        {
            opened.Add(uri);
            return Task.FromResult(true);
        });
        await vm.OpenPiaWebsiteCommand.ExecuteAsync(null);
        Assert.Equal(new Uri("https://piateknoloji.net"), Assert.Single(opened));
    }

    [AvaloniaFact]
    public async Task Pia_logo_never_breaks_the_app_when_no_browser_or_network_is_available()
    {
        var (failing, _) = TestHelpers.CreateViewModel(showWelcome: true, clock: new FakeClock(9),
            openUri: _ => throw new InvalidOperationException("no browser"));
        await failing.OpenPiaWebsiteCommand.ExecuteAsync(null);

        var (refused, _) = TestHelpers.CreateViewModel(showWelcome: true, clock: new FakeClock(9),
            openUri: _ => Task.FromResult(false));
        await refused.OpenPiaWebsiteCommand.ExecuteAsync(null);

        var (none, _) = TestHelpers.CreateViewModel(showWelcome: true, clock: new FakeClock(9));
        await none.OpenPiaWebsiteCommand.ExecuteAsync(null);
        Assert.True(none.IsWelcomeVisible);
    }

    private static (MainWindowViewModel Vm, List<AppSettings> Saved) Create(AppSettings settings, int hour) =>
        TestHelpers.CreateViewModel(settings, showWelcome: true, clock: new FakeClock(hour));
}
