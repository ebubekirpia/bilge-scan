using BilgeScan.App.Updates;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Core.Updates;
using BilgeScan.Infrastructure.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Updates;

/// <summary>P008A: Ayarlar → Güncellemeler seçenekleri ve kurulu olmayan kopyada güvenli davranış.</summary>
public sealed class UpdateSettingsTests
{
    [Fact]
    public void Defaults_are_auto_check_on_install_on_exit_on_and_automatic_channel()
    {
        var s = AppSettings.Default;
        Assert.True(s.AutoCheckForUpdates);
        Assert.True(s.InstallUpdatesOnExit);
        Assert.Equal(UpdateChannelPreference.Automatic, s.UpdateChannel);
        Assert.Equal(UpdateChannelPreference.Automatic, (s with { UpdateChannel = (UpdateChannelPreference)42 }).Normalize(PlatformKind.Windows).UpdateChannel);
    }

    [Fact]
    public void Opting_out_of_update_checks_survives_an_older_version_rewriting_settings_json()
    {
        // Sahibin bilgisayarında Beta ve günlük paket aynı ayar klasörünü paylaşır; eski sürüm bilinmeyen alanları düşürür.
        var dir = Directory.CreateTempSubdirectory("bs-upd-side-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            var store = new JsonSettingsStore(path, PlatformKind.Windows);
            store.Save(store.Load() with { AutoCheckForUpdates = false, UpdateChannel = UpdateChannelPreference.Beta, InstallUpdatesOnExit = false, DisplayName = "Ayşe" });
            // eski sürüm (R3-2b) dosyayı güncelleme alanları olmadan yeniden yazar
            File.WriteAllText(path, """{ "theme": "Dark", "displayName": "Ayşe" }""");
            var again = new JsonSettingsStore(path, PlatformKind.Windows).Load();
            Assert.False(again.AutoCheckForUpdates);
            Assert.False(again.InstallUpdatesOnExit);
            Assert.Equal(UpdateChannelPreference.Beta, again.UpdateChannel);
            Assert.Equal("Ayşe", again.DisplayName);

            File.WriteAllText(Path.Combine(dir, JsonSettingsStore.UpdatePreferencesFileName), "bozuk{");
            Assert.True(new JsonSettingsStore(path, PlatformKind.Windows).Load().AutoCheckForUpdates); // bozuk yan dosya → ana dosya/varsayılan
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Old_settings_files_without_update_fields_keep_the_defaults_and_new_fields_round_trip()
    {
        var dir = Directory.CreateTempSubdirectory("bs-upd-set-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, """{ "theme": "Light", "displayName": "Ayşe" }""");
            var store = new JsonSettingsStore(path, PlatformKind.Windows);
            var loaded = store.Load();
            Assert.True(loaded.AutoCheckForUpdates);
            Assert.True(loaded.InstallUpdatesOnExit);
            store.Save(loaded with { AutoCheckForUpdates = false, UpdateChannel = UpdateChannelPreference.Beta, InstallUpdatesOnExit = false });
            var again = new JsonSettingsStore(path, PlatformKind.Windows).Load();
            Assert.False(again.AutoCheckForUpdates);
            Assert.False(again.InstallUpdatesOnExit);
            Assert.Equal(UpdateChannelPreference.Beta, again.UpdateChannel);
            Assert.Equal("Ayşe", again.DisplayName);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void Settings_toggles_persist_and_a_non_installed_copy_reports_unsupported_without_network()
    {
        var (vm, saved) = TestHelpers.CreateViewModel();
        var dir = Directory.CreateTempSubdirectory("bs-upd-vm-").FullName;
        try
        {
            var service = new UpdateService(new UpdateServiceOptions
            {
                BaseUri = new Uri(UpdateChannels.ProductionBaseUrl),
                Keys = [],
                StateStore = new UpdateStateStore(Path.Combine(dir, "durum.json")),
            });
            vm.AttachUpdates(service);
            Assert.Equal(UpdatePhase.Unsupported, service.Phase); // test süreci Velopack ile kurulmamış
            Assert.False(vm.IsUpdateSupported);
            Assert.False(vm.CheckForUpdatesNowCommand.CanExecute(null));
            Assert.False(vm.IsUpdateReady);
            Assert.False(vm.ShowUpdateOfferCard);
            vm.OpenUpdateSettingsCommand.Execute(null);
            Assert.True(vm.IsSettingsOpen);
            Assert.True(vm.IsSecurityUpdateCategorySelected);
            Assert.False(vm.DownloadUpdateCommand.CanExecute(null));
            Assert.False(string.IsNullOrWhiteSpace(vm.UpdateStatusText));

            vm.AutoCheckForUpdates = false;
            vm.IsBetaChannel = true;
            Assert.False(saved[^1].AutoCheckForUpdates);
            Assert.Equal(UpdateChannelPreference.Beta, saved[^1].UpdateChannel);
            vm.IsBetaChannel = false;
            Assert.Equal(UpdateChannelPreference.Stable, saved[^1].UpdateChannel);
            Assert.False(service.ApplyOnExitIfReady("1.0.0")); // hazır güncelleme yokken kapanışta hiçbir şey yapılmaz
            Assert.False(vm.ApplyUpdateOnExitIfConsented()); // eski InstallUpdatesOnExit tek başına onay sayılmaz
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Avalonia.Headless.XUnit.AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Update_offer_uses_document_palette_and_keeps_existing_commands(bool dark)
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel();
        var window = TestHelpers.ShowWindow(vm);
        try
        {
            window.RequestedThemeVariant = dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
            window.Width = 800;
            window.Height = 480;
            var card = TestHelpers.Find<Avalonia.Controls.Border>(window, "UpdateOfferCard");
            // Visual test only: no network request or installed update is simulated.
            card.IsVisible = true;
            TestHelpers.Pump();
            Assert.Equal(Avalonia.Media.Color.Parse(dark ? "#262A31" : "#FFFDF8"),
                Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(card.Background).Color);
            var later = TestHelpers.Find<Avalonia.Controls.Button>(window, "UpdateOfferLaterButton");
            var review = TestHelpers.Find<Avalonia.Controls.Button>(window, "UpdateOfferReviewButton");
            Assert.Same(vm.DismissUpdateForSessionCommand, later.Command);
            Assert.Same(vm.OpenUpdateSettingsCommand, review.Command);
            Assert.True(card.Bounds.Width > 0);
            Assert.True(review.Bounds.Width > 0);
            Assert.True(later.Bounds.Width > 0);
        }
        finally
        {
            window.Close();
            vm.Dispose();
        }
    }

    [Fact]
    public void Legacy_install_on_exit_flag_alone_is_never_treated_as_per_version_consent()
    {
        var dir = Directory.CreateTempSubdirectory("bs-upd-legacy-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            // Eski ayar dosyası (P008A): kapanınca kur = açık, ama sürüme özgü bir seçim HİÇ yapılmadı.
            File.WriteAllText(path, """{ "installUpdatesOnExit": true }""");
            var loaded = new JsonSettingsStore(path, PlatformKind.Windows).Load();
            Assert.True(loaded.InstallUpdatesOnExit); // alan okunur (dosya uyumluluğu)...
            Assert.Equal(UpdateInstallChoice.None, loaded.InstallChoice); // ...ama kurulum kararı için kullanılmaz
            Assert.Null(loaded.InstallChoiceVersion);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Install_choice_is_bound_to_one_exact_version_and_round_trips()
    {
        var dir = Directory.CreateTempSubdirectory("bs-upd-choice-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            var store = new JsonSettingsStore(path, PlatformKind.Windows);
            store.Save(store.Load() with { InstallChoice = UpdateInstallChoice.OnExit, InstallChoiceVersion = "1.4.0" });
            var again = new JsonSettingsStore(path, PlatformKind.Windows).Load();
            Assert.Equal(UpdateInstallChoice.OnExit, again.InstallChoice);
            Assert.Equal("1.4.0", again.InstallChoiceVersion);
            Assert.Equal(UpdateInstallChoice.None,
                (again with { InstallChoice = (UpdateInstallChoice)99 }).Normalize(PlatformKind.Windows).InstallChoice);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void Feedback_mail_draft_contains_only_versions_and_no_personal_data()
    {
        var settings = AppSettings.Default with { HasCompletedOnboarding = true, DisplayName = "Gizliİsim", LastSaveFolder = @"C:\Gizli\Klasor" };
        var (vm, _) = TestHelpers.CreateViewModel(settings);
        var uri = vm.FeedbackUri;
        Assert.Equal("mailto", uri.Scheme);
        var text = Uri.UnescapeDataString(uri.OriginalString);
        Assert.Contains(MainWindowViewModelFeedback.Address, text, StringComparison.Ordinal);
        Assert.Contains(vm.Info.Version, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Gizli", text, StringComparison.Ordinal);
        Assert.DoesNotContain("attach=", text, StringComparison.OrdinalIgnoreCase);
    }
}

internal static class MainWindowViewModelFeedback
{
    public const string Address = BilgeScan.App.ViewModels.MainWindowViewModel.FeedbackAddress;
}
