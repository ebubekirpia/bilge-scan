using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Scanning;

/// <summary>
/// P018B otomatik kaydetme — çalışma alanı akışı. SİMÜLASYON tarayıcı (<see cref="FakeScannerService"/>) ve
/// SİMÜLASYON dışa aktarma (<see cref="FakeDocumentServices"/>) kullanılır; fiziksel cihaz veya gerçek dosya
/// motoruna gidilmez. Autosave workspace flow — simulated scanner and export services throughout.
/// </summary>
public sealed class AutosaveFlowTests : IDisposable
{
    private static readonly ScanDeviceInfo _wia = new(ScanDriverKind.Wia, "wia-1", "Örnek WIA tarayıcı");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bilgescan-autosave-ui", Guid.NewGuid().ToString("N"));

    public AutosaveFlowTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static ScanProfile AutosaveProfile(string folder, bool enabled = true, ScanDeviceInfo? device = null)
    {
        // Gerçek kullanımda bir profil kaydedilirken cihaz da yakalanır (bkz. CaptureProfile: Scan = CurrentScan);
        // burada da aynısı yapılır ki MatchesCurrent, bu profil gerçekten uygulandıktan hemen sonra doğru şekilde
        // true dönsün (P018AB-R1 savunma derinliği kontrolü için gerekli).
        // Real usage captures the device when a profile is saved (see CaptureProfile: Scan = CurrentScan); this
        // mirrors that so MatchesCurrent correctly reads true right after this profile is genuinely applied
        // (needed for the P018AB-R1 defense-in-depth check).
        var d = device ?? _wia;
        return new ScanProfile
        {
            Name = "Otomatik",
            Scan = new ScanSettings { Driver = d.Driver, DeviceId = d.Id },
            Autosave = new AutosaveOptions { Enabled = enabled, Folder = folder, FileNameTemplate = "Tarama-{sayac}" },
        };
    }

    private static async Task<(MainWindowViewModel Vm, FakeScannerService Fake, FakeDocumentServices Docs)> CreateAsync(
        ScanProfile? profile = null, FakeScannerService? fake = null)
    {
        TestHelpers.ResetGlobals();
        fake ??= new FakeScannerService(_wia);
        var docs = new FakeDocumentServices();
        var settings = AppSettings.Default with
        {
            HasCompletedOnboarding = true,
            ScanProfiles = profile is null ? [] : [profile],
            LastScanProfileId = profile?.Id,
        };
        var (vm, _) = TestHelpers.CreateViewModel(settings, scanner: fake, documents: docs.Services with { Journal = new FakeJournal() });
        await vm.RefreshDevicesAsync();

        if (profile is not null)
        {
            // P018AB-R1: açılışta seçili/eşleşen kalmak kendiliğinden niyet KURMAZ — pozitif testler, gerçek bir
            // kullanıcı gibi, cihaz keşfinden SONRA profili kasıtlı olarak uygular (burada: aynı çipe yeniden
            // basarak — mevcut "ApplyProfile" komut yolu).
            // Merely staying selected/matching at startup never arms intent — positive tests deliberately apply
            // the profile AFTER device discovery, like a real user would (here: re-pressing the same chip, which
            // goes through the existing ApplyProfile path).
            vm.SelectedSavedProfile = null;
            vm.SelectedSavedProfile = vm.SavedProfiles.First(p => p.Id == profile.Id);
        }

        return (vm, fake, docs);
    }

    [AvaloniaFact]
    public async Task Quick_automation_status_matches_the_actual_scan_profile_and_autosave_intent()
    {
        var profile = AutosaveProfile(_dir) with { AutoCrop = true };
        var (vm, _, _) = await CreateAsync(profile);
        Assert.Equal("Hazır", vm.SmartScanStatus);
        Assert.Equal("Hazır", vm.AutosaveStatus);
        Assert.Equal(_dir, vm.AutosaveDestination);
        vm.ToggleProfileAutosaveCommand.Execute(vm.SelectedAutomationRow);
        Assert.Equal("Kapalı", vm.AutosaveStatus);
        vm.ToggleProfileAutoCropCommand.Execute(vm.SelectedAutomationRow);
        Assert.Equal("Kapalı", vm.SmartScanStatus);
        vm.ToggleProfileAutosaveCommand.Execute(vm.SelectedAutomationRow);
        Assert.Equal("Hazır", vm.AutosaveStatus);
        vm.SelectedSavedProfile = null;
        Assert.Equal("Kapalı", vm.AutosaveStatus);
        Assert.Null(vm.SelectedAutomationRow);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task A_fully_successful_scan_with_a_matching_enabled_profile_autosaves_the_new_group_as_pdf()
    {
        var (vm, _, docs) = await CreateAsync(AutosaveProfile(_dir));

        await vm.StartScanAsync();
        await WaitBusy(vm);

        var written = Assert.Single(docs.Exporter.PdfCalls);
        Assert.Equal(3, written.Pages.Count); // yalnızca bu taramanın sayfaları / only this scan's pages

        // Dışa aktarıcı her zaman bir EVRELEME adına yazar, nihai ada değil — evreleme adı _dir içindedir ama
        // gerçek ".pdf" adı değildir. The exporter is always called with a STAGING name, never the final name.
        var stage = Path.GetDirectoryName(written.Path)!;
        Assert.Equal(_dir, Path.GetDirectoryName(stage));
        Assert.StartsWith(".bilgescan-autosave-", Path.GetFileName(stage), StringComparison.Ordinal);
        Assert.False(Directory.Exists(stage));
        Assert.NotEqual(Path.Combine(_dir, "Tarama-1.pdf"), written.Path);
        Assert.Equal("output.pdf", Path.GetFileName(written.Path));

        // Gerçek nihai yol yalnızca vm.LastOutputPath üzerinden bilinir ve orada gerçekten vardır/doğru içeriktedir.
        // The real final path is only known via vm.LastOutputPath, and the file genuinely exists there with the right bytes.
        var finalPath = Path.Combine(_dir, "Tarama-1.pdf");
        Assert.Equal(finalPath, vm.LastOutputPath);
        Assert.True(File.Exists(finalPath));
        Assert.Equal("%PDF-1.7 fake 3", await File.ReadAllTextAsync(finalPath));

        // Evreleme dosyası temizlenmiştir; klasörde başka hiçbir şey kalmamıştır.
        // The staging file was cleaned up; nothing else is left in the folder.
        Assert.Equal([finalPath], Directory.GetFileSystemEntries(_dir));

        Assert.Equal("Tarama 1: otomatik kaydedildi", vm.ScanMessageTitle);
        Assert.True(vm.IsDocumentDirty); // otomatik kaydetme belgeyi "kaydedildi" yapmaz / never marks the document saved
        Assert.Equal(3, vm.Pages.Count); // belge sessizce değişmedi / the live document is untouched
    }

    [AvaloniaFact]
    public async Task Adding_a_second_scan_group_autosaves_only_the_new_group_not_the_first()
    {
        var (vm, _, docs) = await CreateAsync(AutosaveProfile(_dir));

        await vm.StartScanAsync();
        await WaitBusy(vm);
        docs.Exporter.PdfCalls.Clear();

        await vm.StartScanAsync();
        await WaitBusy(vm);

        var written = Assert.Single(docs.Exporter.PdfCalls);
        Assert.Equal(3, written.Pages.Count); // yalnızca "Tarama 2" grubu, önceki 3 sayfa değil
        Assert.Equal(["Tarama 1", "Tarama 2"], vm.Groups.Select(g => g.Title));
        Assert.Equal(6, vm.Pages.Count); // önceki sayfalar belgede kalır, silinmez
    }

    [AvaloniaFact]
    public async Task With_both_smart_scan_and_autosave_enabled_only_the_new_groups_corrected_pages_are_exported_while_raw_originals_and_the_earlier_group_stay_intact()
    {
        // İki özellik aynı profilde BİRLİKTE: otomatik eğrilik/kırpma (P018A) VE otomatik kaydetme (P018B).
        // Both features enabled on the same profile TOGETHER: auto deskew/crop (P018A) AND autosave (P018B).
        var profile = AutosaveProfile(_dir) with { AutoDeskew = true, AutoCrop = true };
        var (vm, _, docs) = await CreateAsync(profile);

        await vm.StartScanAsync(); // grup 1: düzeltilir ve otomatik kaydedilir
        await WaitBusy(vm);
        var firstGroupRawPaths = vm.Pages.Select(p => p.OriginalImagePath!).ToList();
        var firstGroupCorrectedPaths = vm.Pages.Select(p => p.ImagePath).ToList();
        docs.Exporter.PdfCalls.Clear();

        await vm.StartScanAsync(); // grup 2: aynı şekilde düzeltilir ve otomatik kaydedilir
        await WaitBusy(vm);

        var written = Assert.Single(docs.Exporter.PdfCalls);
        var secondGroupPages = vm.Groups[1].Pages;
        Assert.Equal(3, secondGroupPages.Count);
        Assert.All(secondGroupPages, p => Assert.True(p.HasOriginal)); // ikisi de düzeltildi

        // Dışa aktarılan yollar, grup 2'nin NİHAİ DÜZELTİLMİŞ sayfalarıdır — ham değil, önceki grup hiç değil.
        // The exported paths are group 2's FINAL CORRECTED pages — never raw, never the earlier group.
        Assert.Equal(secondGroupPages.Select(p => p.ImagePath).ToList(), written.Pages.Select(p => p.ImagePath).ToList());
        Assert.DoesNotContain(written.Pages, p => firstGroupCorrectedPaths.Contains(p.ImagePath));
        Assert.DoesNotContain(written.Pages, p => secondGroupPages.Select(sp => sp.OriginalImagePath).Contains(p.ImagePath));

        // Grup 1'in hem ham hem düzeltilmiş dosyaları hâlâ diskte ve belgede dokunulmamış durumda.
        // Group 1's raw and corrected files are both still on disk and untouched in the document.
        Assert.All(firstGroupRawPaths, path => Assert.True(File.Exists(path)));
        Assert.Equal(firstGroupCorrectedPaths, vm.Groups[0].Pages.Select(p => p.ImagePath));
    }

    [AvaloniaFact]
    public async Task A_scan_that_fails_after_a_correction_already_ran_never_autosaves()
    {
        // Düzeltme başarıyla tamamlanmış olsa bile, bu taramanın kendisi hatayla bittiyse otomatik kaydetme
        // ASLA çalışmaz. Even though the correction itself already succeeded, a scan that ends in an error never
        // autosaves — regardless of how far smart-scan processing got.
        var profile = AutosaveProfile(_dir) with { AutoDeskew = true };
        var fake = new FakeScannerService(_wia) { PagesPerScan = 2, Failure = (1, ScanErrorKind.PaperJam) };
        var (vm, _, docs) = await CreateAsync(profile, fake);

        await vm.StartScanAsync();

        Assert.Single(vm.Pages); // ilk sayfa düzeltildi ve korundu
        Assert.True(vm.Pages[0].HasOriginal);
        Assert.Empty(docs.Exporter.PdfCalls);
        Assert.Empty(docs.Exporter.ImageCalls);
    }

    [AvaloniaFact]
    public async Task A_cancelled_scan_never_autosaves()
    {
        var gate = new TaskCompletionSource();
        var fake = new FakeScannerService(_wia) { BeforePage = (_, ct) => gate.Task.WaitAsync(ct) };
        var (vm, _, docs) = await CreateAsync(AutosaveProfile(_dir), fake);

        var scan = vm.StartScanAsync();
        await WaitUntil(() => vm.EscapeCommand.CanExecute(null));
        vm.EscapeCommand.Execute(null);
        await scan;

        Assert.Empty(docs.Exporter.PdfCalls);
        Assert.Equal("Tarama iptal edildi", vm.ScanMessageTitle);
    }

    [AvaloniaFact]
    public async Task A_scan_error_never_autosaves_even_with_pages_kept()
    {
        var fake = new FakeScannerService(_wia) { PagesPerScan = 4, Failure = (2, ScanErrorKind.PaperJam) };
        var (vm, _, docs) = await CreateAsync(AutosaveProfile(_dir), fake);

        await vm.StartScanAsync();

        Assert.Equal(2, vm.Pages.Count); // sayfalar korunur ama otomatik kaydedilmez
        Assert.Empty(docs.Exporter.PdfCalls);
        Assert.Equal("Kâğıt sıkıştı", vm.ScanMessageTitle);
    }

    [AvaloniaFact]
    public async Task Zero_pages_produce_no_autosave_output()
    {
        var (vm, _, docs) = await CreateAsync(AutosaveProfile(_dir), new FakeScannerService(_wia) { PagesPerScan = 0 });

        await vm.StartScanAsync();

        Assert.Empty(vm.Pages);
        Assert.Empty(docs.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task Manually_changing_a_setting_after_picking_the_profile_disables_autosave_for_that_scan()
    {
        var (vm, _, docs) = await CreateAsync(AutosaveProfile(_dir));
        vm.ScanPanel.SelectedDpi = vm.ScanPanel.DpiOptions.First(o => (int)o.Value != vm.ScanPanel.CurrentSettings.Dpi);
        Assert.True(vm.IsSelectedProfileModified);

        await vm.StartScanAsync();
        await WaitUntil(() => !vm.IsScanInProgress);

        Assert.Empty(docs.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task A_quick_preset_that_happens_to_match_the_profile_settings_does_not_arm_autosave()
    {
        // P018B bulgusu #2: ayarların bir profille sadece TESADÜFEN eşleşmesi otomatik kaydetmeyi tetiklememeli.
        var profile = AutosaveProfile(_dir);
        var (vm, _, docs) = await CreateAsync(profile);

        vm.ScanPanel.Apply(profile.Scan); // "hızlı" bir uygulama — kasıtlı profil seçimi değil

        await vm.StartScanAsync();
        await WaitUntil(() => !vm.IsScanInProgress);

        Assert.Empty(docs.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task Changing_then_reverting_a_setting_still_disables_autosave_for_that_scan()
    {
        var (vm, _, docs) = await CreateAsync(AutosaveProfile(_dir));
        var original = vm.ScanPanel.SelectedDpi;
        vm.ScanPanel.SelectedDpi = vm.ScanPanel.DpiOptions.First(o => (int)o.Value != vm.ScanPanel.CurrentSettings.Dpi);
        vm.ScanPanel.SelectedDpi = original; // ayarlar eski haline döndü ama niyet asla YENİDEN KURULMAZ

        await vm.StartScanAsync();
        await WaitUntil(() => !vm.IsScanInProgress);

        Assert.Empty(docs.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task Selecting_a_different_scanner_after_applying_the_profile_disables_autosave()
    {
        var deviceA = new ScanDeviceInfo(ScanDriverKind.Wia, "wia-a", "Tarayıcı A");
        var deviceB = new ScanDeviceInfo(ScanDriverKind.Wia, "wia-b", "Tarayıcı B");
        var (vm, _, docs) = await CreateAsync(AutosaveProfile(_dir, device: deviceA), new FakeScannerService(deviceA, deviceB));

        vm.ScanPanel.SelectedDevice = vm.ScanPanel.Devices.First(d => d != vm.ScanPanel.SelectedDevice);

        await vm.StartScanAsync();
        await WaitUntil(() => !vm.IsScanInProgress);

        Assert.Empty(docs.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task Applying_a_profile_whose_saved_device_is_missing_never_arms_autosave()
    {
        // Kayıtlı cihaz artık yoksa (ör. başka makineye taşınmış profil), uygulama "cihaz eksik" uyarısı
        // gösterir ama otomatik kaydetmeyi KÖR olarak kurmaz — bkz. ApplyProfile.
        // When the saved device is no longer present (e.g. a profile moved from another machine), applying it
        // warns "device missing" but never arms autosave blind — see ApplyProfile.
        var profile = AutosaveProfile(_dir) with { Scan = new ScanSettings { Driver = _wia.Driver, DeviceId = "cihaz-yok" } };
        var (vm, _, docs) = await CreateAsync(profile);

        await vm.StartScanAsync();
        await WaitUntil(() => !vm.IsScanInProgress);

        Assert.Empty(docs.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task Explicitly_reselecting_the_same_profile_rearms_autosave_after_a_manual_change()
    {
        var (vm, _, docs) = await CreateAsync(AutosaveProfile(_dir));
        vm.ScanPanel.SelectedDpi = vm.ScanPanel.DpiOptions.First(o => (int)o.Value != vm.ScanPanel.CurrentSettings.Dpi);

        // Açık yeniden seçim: önce boş, sonra aynı profil / explicit reselection: null, then the same profile again
        vm.SelectedSavedProfile = null;
        vm.SelectedSavedProfile = vm.SavedProfiles[0];

        await vm.StartScanAsync();
        await WaitBusy(vm);

        Assert.Single(docs.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task Restarting_with_settings_that_still_match_the_last_profile_never_autosaves_without_reapplying()
    {
        // P018AB-R1 düzeltmesi: açılışta son kullanılan profilin yalnızca ayarlarla eşleşmesi (eski davranışta
        // olduğu gibi) otomatik kaydetmeyi ASLA kendiliğinden tetiklemez — kullanıcı cihaz keşfinden sonra
        // profili kasıtlı olarak yeniden uygulamadıkça.
        // P018AB-R1 fix: at startup, the last-used profile merely matching the restored settings (as the old
        // behavior did) never arms autosave on its own — not until the user deliberately reapplies the profile
        // after device discovery.
        TestHelpers.ResetGlobals();
        var profile = AutosaveProfile(_dir);
        var settings = AppSettings.Default with
        {
            HasCompletedOnboarding = true,
            ScanProfiles = [profile],
            LastScanProfileId = profile.Id,
            LastScanSettings = profile.Scan, // oturum kapanırken durum tam olarak buydu / this really was the state at close
        };
        var docs = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(settings, scanner: new FakeScannerService(_wia), documents: docs.Services);
        await vm.RefreshDevicesAsync();

        await vm.StartScanAsync();
        await WaitUntil(() => !vm.IsScanInProgress);

        Assert.Empty(docs.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task Restarting_then_deliberately_reapplying_the_matching_profile_arms_autosave()
    {
        // Pozitif tamamlayıcı: aynı açılış durumu, ama kullanıcı cihaz keşfinden SONRA profili (çipe yeniden
        // basarak) kasıtlı olarak uyguluyor — bu kez otomatik kaydetme gerçekten çalışır.
        // Positive counterpart: same startup state, but the user deliberately reapplies the profile (re-pressing
        // the chip) AFTER device discovery — this time autosave genuinely runs.
        TestHelpers.ResetGlobals();
        var profile = AutosaveProfile(_dir);
        var settings = AppSettings.Default with
        {
            HasCompletedOnboarding = true,
            ScanProfiles = [profile],
            LastScanProfileId = profile.Id,
            LastScanSettings = profile.Scan,
        };
        var docs = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(settings, scanner: new FakeScannerService(_wia), documents: docs.Services);
        await vm.RefreshDevicesAsync();

        vm.SelectedSavedProfile = null;
        vm.SelectedSavedProfile = vm.SavedProfiles[0];

        await vm.StartScanAsync();
        await WaitBusy(vm);

        Assert.Single(docs.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task Restarting_with_settings_that_diverged_from_the_last_profile_does_not_autosave()
    {
        TestHelpers.ResetGlobals();
        var profile = AutosaveProfile(_dir);
        var settings = AppSettings.Default with
        {
            HasCompletedOnboarding = true,
            ScanProfiles = [profile],
            LastScanProfileId = profile.Id,
            // Kapanmadan önce manuel/hızlı bir değişiklik yapılmıştı: kayıtlı profille artık eşleşmiyor.
            LastScanSettings = profile.Scan with { ColorMode = ColorModeKind.Grayscale },
        };
        var docs = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(settings, scanner: new FakeScannerService(_wia), documents: docs.Services);
        await vm.RefreshDevicesAsync();

        await vm.StartScanAsync();
        await WaitUntil(() => !vm.IsScanInProgress);

        Assert.Empty(docs.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task No_profile_selected_means_no_autosave_even_with_an_export_service_available()
    {
        var (vm, _, docs) = await CreateAsync();

        await vm.StartScanAsync();
        await WaitUntil(() => !vm.IsScanInProgress);

        Assert.Empty(docs.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task A_profile_with_autosave_turned_off_never_autosaves()
    {
        var (vm, _, docs) = await CreateAsync(AutosaveProfile(_dir, enabled: false));

        await vm.StartScanAsync();
        await WaitUntil(() => !vm.IsScanInProgress);

        Assert.Empty(docs.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task A_missing_autosave_folder_fails_honestly_and_keeps_the_scanned_pages()
    {
        var missing = Path.Combine(_dir, "silinmis");
        var (vm, _, docs) = await CreateAsync(AutosaveProfile(missing));

        await vm.StartScanAsync();
        await WaitBusy(vm);

        Assert.Empty(docs.Exporter.PdfCalls); // dışa aktarıcı hiç çağrılmadı: klasör önce denetlendi
        Assert.Equal(3, vm.Pages.Count); // taranan sayfalar korunur / scanned pages are kept either way
        Assert.Contains("otomatik kayıt başarısız", vm.ScanMessageTitle, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_missing_export_engine_reports_honest_failure_instead_of_silently_skipping()
    {
        TestHelpers.ResetGlobals();
        var profile = AutosaveProfile(_dir);
        var fake = new FakeScannerService(_wia);
        var settings = AppSettings.Default with
        {
            HasCompletedOnboarding = true,
            ScanProfiles = [profile],
            LastScanProfileId = profile.Id,
            LastScanSettings = profile.Scan,
        };
        // Dışa aktarıcı YOK (ör. eksik bileşen); yine de dürüst bir hata bildirilmeli, sessizce atlanmamalı.
        var (vm, _) = TestHelpers.CreateViewModel(settings, scanner: fake,
            documents: new BilgeScan.App.Services.DocumentServices(null, null, null, null));
        await vm.RefreshDevicesAsync();

        vm.SelectedSavedProfile = null;
        vm.SelectedSavedProfile = vm.SavedProfiles[0];

        await vm.StartScanAsync();
        await WaitUntil(() => !vm.IsScanInProgress);

        Assert.Equal("Tarama 1: otomatik kayıt başarısız", vm.ScanMessageTitle);
        Assert.Equal(3, vm.Pages.Count); // taranan sayfalar korunur
    }

    [AvaloniaFact]
    public async Task Autosave_writes_only_the_newly_scanned_group_in_the_chosen_image_format()
    {
        var profile = AutosaveProfile(_dir) with
        {
            Autosave = new AutosaveOptions { Enabled = true, Folder = _dir, Format = AutosaveFormat.Jpeg },
        };
        var (vm, _, docs) = await CreateAsync(profile);

        await vm.StartScanAsync();
        await WaitBusy(vm);

        var written = Assert.Single(docs.Exporter.ImageCalls);
        Assert.Equal(BilgeScan.Core.Documents.ImageExportFormat.Jpeg, written.Format);
        Assert.Equal(3, written.Pages.Count);
    }

    [AvaloniaFact]
    public async Task Cancelling_the_autosave_itself_leaves_no_output_file_and_keeps_the_scanned_pages()
    {
        var (vm, _, docs) = await CreateAsync(AutosaveProfile(_dir));
        docs.Exporter.Gate = new TaskCompletionSource();

        var scan = vm.StartScanAsync();
        await WaitUntil(() => vm.IsBusy);
        Assert.True(vm.CancelBusyCommand.CanExecute(null));
        vm.CancelBusyCommand.Execute(null);
        docs.Exporter.Gate.TrySetResult();
        await scan;
        await WaitBusy(vm);

        Assert.Empty(Directory.GetFiles(_dir));
        Assert.Equal(3, vm.Pages.Count); // belge korunur, iptal sessizce yeniden denenmez
        // İptal dürüstçe bildirilir — sessizce "Tarama tamamlandı" gibi görünmez (P018AB-R1).
        // The cancellation is reported honestly — it never silently reads as a plain "scan done" (P018AB-R1).
        Assert.Contains("iptal edildi", vm.ScanMessageTitle, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Autosave_never_races_an_offered_blank_page_review_and_is_skipped_with_an_honest_note()
    {
        // Boş sayfa adayı bulunup onay penceresi AÇILDIYSA, otomatik kaydetme bu taramada ÇALIŞMAZ — kullanıcının
        // onayı (geri alınabilir) silme yapabilir, ve bu dışa aktarımla aynı anda yarışmamalıdır (P018AB-R1).
        // If a blank-page candidate is found and its review dialog OPENS, autosave never runs for this scan — the
        // user's confirmation can delete pages (undoable), and that must never race an export (P018AB-R1).
        var profile = AutosaveProfile(_dir) with { AutoBlankDetect = true };
        var fake = new FakeScannerService(_wia);
        var (vm, _, docs) = await CreateAsync(profile, fake);
        docs.Enhancer.BlankCandidatePaths.Add(Path.Combine(fake.Dir, "scan-1-2.png"));

        await vm.StartScanAsync();
        await WaitUntil(() => !vm.IsScanInProgress);

        Assert.True(vm.IsBlankConfirmOpen);
        Assert.Empty(docs.Exporter.PdfCalls);
        Assert.Empty(docs.Exporter.ImageCalls);
        Assert.Contains("atlandı", vm.ScanMessageBody, StringComparison.Ordinal);

        // Boş sayfa önerisi iptal edilsin; sayfalar otomatik SİLİNMEZ (zararsız kalır).
        vm.CancelBlankPagesCommand.Execute(null);
        Assert.Equal(3, vm.Pages.Count);
    }

    private static async Task WaitBusy(MainWindowViewModel vm) => await WaitUntil(() => !vm.IsBusy && !vm.IsScanInProgress);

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
