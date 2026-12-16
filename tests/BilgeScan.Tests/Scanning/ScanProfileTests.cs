using Avalonia.Headless.XUnit;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Infrastructure.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Scanning;

/// <summary>P005 kayıtlı tarama profilleri (OI-28) ve açılış tercihi (OI-16). Gerçek cihaz yok; SİMÜLASYON.</summary>
public sealed class ScanProfileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bilgescan-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    // ------------------------------------------------------------------ çekirdek kurallar

    [Fact]
    public void Names_are_trimmed_collapsed_and_checked_case_insensitively()
    {
        Assert.Equal("Fatura tarama", ScanProfiles.NormalizeName("  Fatura \t  tarama\u0007 "));
        Assert.Equal(string.Empty, ScanProfiles.NormalizeName("   "));
        var existing = new[] { new ScanProfile { Name = "Fatura" } };
        Assert.Equal(ProfileNameProblem.Empty, ScanProfiles.CheckName(" ", existing));
        Assert.Equal(ProfileNameProblem.TooLong, ScanProfiles.CheckName(new string('a', 41), existing));
        Assert.Equal(ProfileNameProblem.Duplicate, ScanProfiles.CheckName("fatura", existing));
        Assert.Equal(ProfileNameProblem.None, ScanProfiles.CheckName("fatura", existing, existing[0].Id)); // kendi adı
        Assert.Equal(ProfileNameProblem.None, ScanProfiles.CheckName("Sözleşme", existing));
    }

    [Fact]
    public void A_damaged_profile_list_is_cleaned_instead_of_crashing()
    {
        var id = Guid.NewGuid();
        var list = new List<ScanProfile?>
        {
            new() { Id = id, Name = "A", Scan = new ScanSettings { Dpi = 12345, ColorMode = (ColorModeKind)99 }, PdfQuality = (PdfQualityProfile)42 },
            new() { Id = id, Name = "a" },                // çift ad
            new() { Id = id, Name = "B" },                // çift kimlik
            new() { Name = "   " },                        // boş ad
            null,
        };
        list.AddRange(Enumerable.Range(0, 40).Select(i => (ScanProfile?)new ScanProfile { Name = "P" + i }));

        var cleaned = ScanProfiles.Normalize(list, PlatformKind.Windows);

        Assert.Equal(ScanProfiles.MaxProfiles, cleaned.Count);
        Assert.Equal("A", cleaned[0].Name);
        Assert.Equal(ColorModeKind.Color, cleaned[0].Scan.ColorMode);
        Assert.Equal(PdfProfiles.Default, cleaned[0].PdfQuality);
        Assert.Equal("B", cleaned[1].Name);
        Assert.Equal(cleaned.Count, cleaned.Select(p => p.Id).Distinct().Count());
    }

    [Fact]
    public void Profiles_last_profile_and_startup_mode_round_trip_through_the_settings_file_and_old_files_get_defaults()
    {
        var path = Path.Combine(_dir, "settings.json");
        var store = new JsonSettingsStore(path, PlatformKind.Windows);
        var profile = new ScanProfile
        {
            Name = "Fatura",
            Scan = new ScanSettings { Driver = ScanDriverKind.Wia, DeviceId = "dev-1", PaperSource = PaperSourceKind.Duplex, Dpi = 300, ColorMode = ColorModeKind.Grayscale, PaperSize = PaperSizeKind.A4 },
            PdfQuality = PdfQualityProfile.Small,
            Ocr = true,
            AutoDeskew = true,
            AutoCrop = true,
            AutoBlankDetect = true,
        };
        store.Save(AppSettings.Default with { ScanProfiles = [profile], LastScanProfileId = profile.Id, StartupMode = StartupMode.Workspace });

        var loaded = store.Load();
        var back = Assert.Single(loaded.ScanProfiles);
        Assert.Equal(profile, back);
        Assert.Equal(profile.Id, loaded.LastScanProfileId);
        Assert.Equal(StartupMode.Workspace, loaded.StartupMode);

        File.WriteAllText(path, """{ "theme": "Light" }""");
        var old = store.Load();
        Assert.Empty(old.ScanProfiles);
        Assert.Null(old.LastScanProfileId);
        Assert.Equal(StartupMode.Welcome, old.StartupMode);

        // P018A: alanları olmayan ESKİ bir profil kaydı güvenle varsayılan (kapalı) alır, çökmez
        File.WriteAllText(path, """{ "scanProfiles": [ { "name": "Eski" } ] }""");
        var legacy = Assert.Single(store.Load().ScanProfiles);
        Assert.False(legacy.AutoDeskew);
        Assert.False(legacy.AutoCrop);
        Assert.False(legacy.AutoBlankDetect);

        File.WriteAllText(path, """{ "startupMode": 99, "scanProfiles": [ { "name": "" }, { "name": "Tamam" } ], "lastScanProfileId": "00000000-0000-0000-0000-000000000001" }""");
        var odd = store.Load();
        Assert.Equal(StartupMode.Welcome, odd.StartupMode);
        Assert.Equal("Tamam", Assert.Single(odd.ScanProfiles).Name);
    }

    // ------------------------------------------------------------------ ViewModel

    private static (BilgeScan.App.ViewModels.MainWindowViewModel Vm, List<AppSettings> Saved) Create(AppSettings? settings = null, bool showWelcome = false)
    {
        TestHelpers.ResetGlobals();
        return TestHelpers.CreateViewModel(settings ?? AppSettings.Default with { HasCompletedOnboarding = true }, showWelcome: showWelcome);
    }

    private static void SetDpi(BilgeScan.App.ViewModels.MainWindowViewModel vm, int dpi) =>
        vm.ScanPanel.SelectedDpi = vm.ScanPanel.DpiOptions.First(o => (int)o.Value == dpi);

    [AvaloniaFact]
    public void Settings_profiles_can_be_named_and_renamed_without_changing_identity()
    {
        var (vm, saved) = Create();
        vm.QuickAddProfileCommand.Execute(null);
        Assert.NotNull(vm.NewSettingsProfileError);
        Assert.Empty(vm.SavedProfiles);
        vm.NewSettingsProfileName = "Fatura";
        vm.QuickAddProfileCommand.Execute(null);
        var original = Assert.Single(vm.SavedProfiles);
        Assert.Equal("Fatura", original.Name);
        vm.NewSettingsProfileName = "fatura";
        vm.QuickAddProfileCommand.Execute(null);
        Assert.NotNull(vm.NewSettingsProfileError);
        Assert.Single(vm.SavedProfiles);
        var row = Assert.Single(vm.ProfileRows);
        row.EditableName = "Servis Formu";
        vm.ApplySettingsProfileNameCommand.Execute(row);
        var renamed = Assert.Single(vm.SavedProfiles);
        Assert.Equal(original with { Name = "Servis Formu" }, renamed);
        Assert.Equal(renamed, Assert.Single(saved[^1].ScanProfiles));
    }

    [AvaloniaFact]
    public void Saving_the_current_settings_captures_every_field_and_remembers_the_profile()
    {
        var (vm, saved) = Create();
        SetDpi(vm, 600);
        vm.ScanPanel.SelectedColorMode = vm.ScanPanel.ColorModes.First(o => (ColorModeKind)o.Value == ColorModeKind.Grayscale);
        vm.SetPdfProfileCommand.Execute(PdfQualityProfile.Small);

        vm.NewProfileCommand.Execute(null);
        Assert.True(vm.IsProfileNameEditing);
        Assert.Equal("Profil 1", vm.ProfileNameText); // önerilen ad
        vm.ProfileNameText = "  Fatura  ";
        vm.CommitProfileNameCommand.Execute(null);

        var profile = Assert.Single(vm.SavedProfiles);
        Assert.Equal("Fatura", profile.Name);
        Assert.Equal(600, profile.Scan.Dpi);
        Assert.Equal(ColorModeKind.Grayscale, profile.Scan.ColorMode);
        Assert.Equal(PdfQualityProfile.Small, profile.PdfQuality);
        Assert.False(profile.Ocr);
        Assert.Same(profile, vm.SelectedSavedProfile);
        Assert.False(vm.IsProfileNameEditing);
        Assert.Equal(profile.Id, saved[^1].LastScanProfileId);
        Assert.Equal(profile, Assert.Single(saved[^1].ScanProfiles));
        Assert.Contains("Fatura", vm.ProfileChipText, StringComparison.Ordinal);
        Assert.False(vm.IsSelectedProfileModified);
    }

    [AvaloniaFact]
    public void Name_errors_are_shown_and_nothing_is_saved_and_cancel_closes_the_editor()
    {
        var (vm, saved) = Create();
        vm.NewProfileCommand.Execute(null);
        vm.ProfileNameText = "A";
        vm.CommitProfileNameCommand.Execute(null);

        vm.NewProfileCommand.Execute(null);
        vm.ProfileNameText = "  ";
        vm.CommitProfileNameCommand.Execute(null);
        Assert.Equal("Bir ad yazın.", vm.ProfileNameError);
        vm.ProfileNameText = "a";
        vm.CommitProfileNameCommand.Execute(null);
        Assert.Equal("Bu adda bir profil zaten var.", vm.ProfileNameError);
        Assert.Single(vm.SavedProfiles);
        Assert.True(vm.IsProfileNameEditing);

        vm.CancelProfileNameCommand.Execute(null);
        Assert.False(vm.IsProfileNameEditing);
        Assert.Single(saved[^1].ScanProfiles);
    }

    [AvaloniaFact]
    public void Picking_a_profile_applies_scan_settings_pdf_quality_and_ocr_and_remembers_it()
    {
        var other = new ScanProfile
        {
            Name = "Arşiv",
            Scan = new ScanSettings { PaperSource = PaperSourceKind.Duplex, Dpi = 600, ColorMode = ColorModeKind.BlackAndWhite, PaperSize = PaperSizeKind.A5 },
            PdfQuality = PdfQualityProfile.High,
            Ocr = true,
        };
        var (vm, saved) = Create(AppSettings.Default with { HasCompletedOnboarding = true, ScanProfiles = [other] });
        Assert.Null(vm.SelectedSavedProfile);

        vm.SelectedSavedProfile = vm.SavedProfiles[0];

        var scan = vm.ScanPanel.CurrentSettings;
        Assert.Equal(PaperSourceKind.Duplex, scan.PaperSource);
        Assert.Equal(600, scan.Dpi);
        Assert.Equal(ColorModeKind.BlackAndWhite, scan.ColorMode);
        Assert.Equal(PaperSizeKind.A5, scan.PaperSize);
        Assert.Equal(PdfQualityProfile.High, vm.Settings.PdfProfile);
        Assert.True(vm.Settings.PdfOcr);
        Assert.Equal(other.Id, saved[^1].LastScanProfileId);
        Assert.False(vm.IsSelectedProfileModified);
        Assert.Contains("Arşiv", vm.ProfileChipText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Changing_settings_after_picking_shows_modified_without_touching_the_profile_and_update_adopts_them()
    {
        var p = new ScanProfile { Name = "Belge", Scan = new ScanSettings { Dpi = 300 }, AutoDeskew = true, AutoBlankDetect = true };
        var (vm, saved) = Create(AppSettings.Default with { HasCompletedOnboarding = true, ScanProfiles = [p] });
        vm.SelectedSavedProfile = vm.SavedProfiles[0];
        SetDpi(vm, 600);

        Assert.True(vm.IsSelectedProfileModified);
        Assert.Equal(300, vm.SavedProfiles[0].Scan.Dpi);          // profil sessizce değişmedi
        Assert.Contains("*", vm.ProfileChipText, StringComparison.Ordinal);
        Assert.Contains("farklı", vm.SelectedProfileStatus, StringComparison.Ordinal);

        vm.UpdateProfileCommand.Execute(null);
        Assert.Equal(600, vm.SavedProfiles[0].Scan.Dpi);
        Assert.Equal(p.Id, vm.SavedProfiles[0].Id);
        Assert.False(vm.IsSelectedProfileModified);
        Assert.Equal(600, saved[^1].ScanProfiles[0].Scan.Dpi);

        // P018A: tarama ayarlarını güncellemek, bu arayüzde denetimi olmayan akıllı tarama anahtarlarını SİLMEZ
        Assert.True(vm.SavedProfiles[0].AutoDeskew);
        Assert.True(vm.SavedProfiles[0].AutoBlankDetect);
        Assert.False(vm.SavedProfiles[0].AutoCrop);
    }

    [AvaloniaFact]
    public void Rename_keeps_the_id_and_rejects_a_taken_name_and_delete_needs_a_second_step()
    {
        var a = new ScanProfile { Name = "A" };
        var b = new ScanProfile { Name = "B" };
        var (vm, saved) = Create(AppSettings.Default with { HasCompletedOnboarding = true, ScanProfiles = [a, b], LastScanProfileId = a.Id });
        Assert.Same(vm.SavedProfiles[0], vm.SelectedSavedProfile); // son kullanılan hatırlandı

        vm.RenameProfileCommand.Execute(null);
        Assert.Equal("A", vm.ProfileNameText);
        vm.ProfileNameText = "b";
        vm.CommitProfileNameCommand.Execute(null);
        Assert.Equal("Bu adda bir profil zaten var.", vm.ProfileNameError);
        vm.ProfileNameText = "Yeni ad";
        vm.CommitProfileNameCommand.Execute(null);
        Assert.Equal("Yeni ad", vm.SavedProfiles[0].Name);
        Assert.Equal(a.Id, vm.SavedProfiles[0].Id);

        vm.DeleteProfileCommand.Execute(null);
        Assert.True(vm.IsProfileDeleteArmed);
        Assert.Equal(2, vm.SavedProfiles.Count); // henüz silinmedi
        vm.CancelDeleteProfileCommand.Execute(null);
        Assert.Equal(2, saved[^1].ScanProfiles.Count);

        vm.DeleteProfileCommand.Execute(null);
        vm.ConfirmDeleteProfileCommand.Execute(null);
        Assert.Equal(["B"], vm.SavedProfiles.Select(x => x.Name));
        Assert.Null(vm.SelectedSavedProfile);
        Assert.Null(saved[^1].LastScanProfileId);
        Assert.Equal(["B"], saved[^1].ScanProfiles.Select(x => x.Name));
    }

    [AvaloniaFact]
    public void A_profile_whose_scanner_is_gone_still_applies_the_other_settings_and_says_so()
    {
        var p = new ScanProfile { Name = "Eski", Scan = new ScanSettings { DeviceId = "yok-1", Dpi = 150, ColorMode = ColorModeKind.Grayscale } };
        var (vm, _) = Create(AppSettings.Default with { HasCompletedOnboarding = true, ScanProfiles = [p] });
        vm.SelectedSavedProfile = vm.SavedProfiles[0];
        Assert.Equal(150, vm.ScanPanel.CurrentSettings.Dpi);
        Assert.Equal("Profildeki tarayıcı bulunamadı", vm.ScanMessageTitle);
    }

    [AvaloniaFact]
    public void The_last_used_profile_survives_a_restart()
    {
        var (vm, saved) = Create();
        vm.NewProfileCommand.Execute(null);
        vm.ProfileNameText = "Günlük";
        vm.CommitProfileNameCommand.Execute(null);

        var (again, _) = Create(saved[^1]);
        Assert.Equal("Günlük", again.SelectedSavedProfile?.Name);
        Assert.True(again.HasSavedProfiles);
    }

    [AvaloniaFact]
    public void The_profile_count_is_capped()
    {
        var many = new ScanProfileList(Enumerable.Range(0, ScanProfiles.MaxProfiles).Select(i => new ScanProfile { Name = "P" + i }));
        var (vm, _) = Create(AppSettings.Default with { HasCompletedOnboarding = true, ScanProfiles = many });
        Assert.False(vm.CanAddProfile);
        Assert.False(vm.NewProfileCommand.CanExecute(null));
    }

    // ------------------------------------------------------------------ açılış tercihi (OI-16)

    [AvaloniaFact]
    public void Startup_defaults_to_the_welcome_screen_and_can_open_the_workspace_directly()
    {
        var (welcome, _) = Create(AppSettings.Default with { HasCompletedOnboarding = true }, showWelcome: true);
        Assert.True(welcome.IsWelcomeVisible);

        var (direct, _) = Create(AppSettings.Default with { HasCompletedOnboarding = true, StartupMode = StartupMode.Workspace }, showWelcome: true);
        Assert.False(direct.IsWelcomeVisible);
        Assert.False(direct.HasPages);

        // İlk açılış her zaman karşılama / the very first run always shows the welcome screen
        var (first, _) = Create(AppSettings.Default with { StartupMode = StartupMode.Workspace }, showWelcome: true);
        Assert.True(first.IsWelcomeVisible);
    }

    [AvaloniaFact]
    public void The_startup_choice_is_in_settings_and_is_remembered_without_any_prompt()
    {
        var (vm, saved) = Create();
        Assert.Equal(["Karşılama ekranı", "Doğrudan çalışma alanı"], vm.StartupOptions.Select(o => o.Display));
        Assert.Equal(StartupMode.Welcome, vm.SelectedStartupOption.Value);
        vm.SelectedStartupOption = vm.StartupOptions[1];
        Assert.Equal(StartupMode.Workspace, saved[^1].StartupMode);
        Assert.False(vm.IsAnyDialogOpen);
    }

    [AvaloniaFact]
    public void The_scan_settings_card_with_the_profile_editor_open_fits_a_1366_by_768_window()
    {
        var a = new ScanProfile { Name = "Fatura" };
        var (vm, _) = Create(AppSettings.Default with { HasCompletedOnboarding = true, ScanProfiles = [a], LastScanProfileId = a.Id });
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(2), [2]);
        var window = TestHelpers.ShowWindow(vm, 1366, 768);
        vm.IsScanSettingsOpen = true;
        vm.RenameProfileCommand.Execute(null);
        vm.ProfileNameError = "Bu adda bir profil zaten var.";
        TestHelpers.Pump();

        var card = TestHelpers.Find<Avalonia.Controls.Border>(window, "ScanSettingsCard");
        Assert.True(card.IsEffectivelyVisible);
        var top = Avalonia.VisualExtensions.TranslatePoint(card, new Avalonia.Point(0, 0), window)!.Value;
        Assert.True(top.Y >= 0, $"kart üstten taşıyor: {top.Y}");
        Assert.True(top.Y + card.Bounds.Height <= 768, "kart alttan taşıyor");
        Assert.NotNull(TestHelpers.Find<Avalonia.Controls.TextBox>(window, "ProfileNameBox"));
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Profile_text_buttons_are_wide_enough_for_their_labels()
    {
        // Gerçek pencerede "Şu anki ayarları kaydet" düğmesi 30 px'e kırpılıyordu (simge düğmesi stili metin düğmelerine uygulanmıştı).
        var a = new ScanProfile { Name = "Fatura" };
        var (vm, _) = Create(AppSettings.Default with { HasCompletedOnboarding = true, ScanProfiles = [a], LastScanProfileId = a.Id });
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(2), [2]);
        var window = TestHelpers.ShowWindow(vm, 1366, 768);
        vm.IsScanSettingsOpen = true;
        TestHelpers.Pump();

        foreach (var name in new[] { "NewProfileButton", "UpdateProfileButton", "RenameProfileButton", "DeleteProfileButton" })
        {
            var button = TestHelpers.Find<Avalonia.Controls.Button>(window, name);
            Assert.True(button.IsEffectivelyVisible, name + " görünür olmalı");
            var label = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(button).OfType<Avalonia.Controls.TextBlock>().First();
            // metin ölçülü genişliğinde olmalı: kırpılmış düğmede etiket ~10 px'e sıkışır (30 px düğme - 2x10 dolgu)
            var textWidth = new Avalonia.Media.FormattedText(label.Text ?? string.Empty, System.Globalization.CultureInfo.CurrentCulture,
                Avalonia.Media.FlowDirection.LeftToRight, new Avalonia.Media.Typeface(label.FontFamily), label.FontSize,
                Avalonia.Media.Brushes.Black).Width;
            Assert.True(label.Bounds.Width >= textWidth - 1, $"{name} metni kırpılıyor: etiket {label.Bounds.Width}, metin {textWidth}");
            Assert.True(button.Bounds.Width >= textWidth, $"{name} düğmesi metne sığmıyor: {button.Bounds.Width} < {textWidth}");
        }

        window.Close();
        vm.Dispose();
    }
}
