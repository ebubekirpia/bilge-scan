using Avalonia.Headless.XUnit;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Scanning;

/// <summary>
/// P018A akıllı tarama: profile özgü otomatik eğrilik/kırpma ve boş sayfa adayı işaretleme (SİMÜLASYON).
/// Hiçbir fiziksel cihaz veya gerçek görüntü işleme kullanılmaz; <see cref="FakeScannerService"/> ve
/// <see cref="FakeDocumentServices"/> (sahte <c>IImageEnhancer</c>) ile doğrulanır.
/// P018A smart scan: per-profile auto deskew/crop and blank-candidate flagging — SIMULATION tests only.
/// </summary>
public sealed class SmartScanTests
{
    private static readonly ScanDeviceInfo _wia = new(ScanDriverKind.Wia, "wia-1", "Örnek WIA tarayıcı");

    private static async Task<(BilgeScan.App.ViewModels.MainWindowViewModel Vm, FakeScannerService Fake, FakeDocumentServices Docs)> CreateAsync(
        ScanProfile? profile = null, int pagesPerScan = 2, bool disableEnhancer = false, FakeJournal? journal = null, bool noJournal = false)
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeScannerService(_wia) { PagesPerScan = pagesPerScan };
        var docs = new FakeDocumentServices { DisableEnhancer = disableEnhancer };
        var settings = AppSettings.Default with
        {
            HasCompletedOnboarding = true,
            ScanProfiles = profile is null ? [] : [profile],
        };
        // P018AB-R1: varsayılan AÇIKÇA başarılı bir günlükle çalışır (gerçek bir günlük var ve ham ön-günlük
        // normalde başarılı olur) — pozitif testler artık "günlük yok" (Journal=null) belirsizliğine değil,
        // açık bir başarıya dayanır. Yalnızca başarısızlık senaryolarını test edenler kendi FakeJournal'ını verir.
        // Default now runs with an EXPLICITLY successful journal (a real journal is attached and the raw
        // pre-flush normally succeeds) — positive tests rely on an explicit success, not the ambiguity of "no
        // journal at all" (Journal=null). Only failure-scenario tests supply their own FakeJournal.
        var services = docs.Services with { Journal = noJournal ? null : journal ?? new FakeJournal() };
        var (vm, _) = TestHelpers.CreateViewModel(settings, scanner: fake, documents: services,
            deletePageFile: docs.Deleted.Add);
        await vm.RefreshDevicesAsync();
        if (profile is not null)
        {
            vm.SelectedSavedProfile = vm.SavedProfiles[0];
        }

        return (vm, fake, docs);
    }

    private static ScanProfile Profile(bool deskew, bool autoCrop, bool blank) => new()
    {
        Name = "Akıllı",
        Scan = new ScanSettings { Driver = ScanDriverKind.Wia, DeviceId = "wia-1" },
        AutoDeskew = deskew,
        AutoCrop = autoCrop,
        AutoBlankDetect = blank,
    };

    // ------------------------------------------------------------ varsayılan kapalı / off by default

    [AvaloniaFact]
    public void New_profile_properties_default_to_off()
    {
        var p = new ScanProfile();
        Assert.False(p.AutoDeskew);
        Assert.False(p.AutoCrop);
        Assert.False(p.AutoBlankDetect);
    }

    [AvaloniaFact]
    public async Task No_profile_selected_means_no_automatic_processing_at_all()
    {
        var (vm, _, docs) = await CreateAsync();
        await vm.StartScanAsync();

        Assert.Empty(docs.Enhancer.Calls);
        Assert.Equal(2, vm.Pages.Count);
        Assert.All(vm.Pages, p => Assert.False(p.IsBlankCandidate));
        Assert.False(vm.IsBlankConfirmOpen);
    }

    // ------------------------------------------------------------ eğrilik + kırpma / deskew + crop

    [AvaloniaFact]
    public async Task A_profile_with_auto_deskew_and_crop_enabled_processes_only_new_raw_pages_and_keeps_the_raw_undoable()
    {
        var (vm, _, docs) = await CreateAsync(Profile(deskew: true, autoCrop: true, blank: false));

        await vm.StartScanAsync();

        Assert.Equal(2, docs.Enhancer.Calls.Count);
        Assert.All(docs.Enhancer.Calls, c => Assert.True(c.Options.Deskew && c.Options.AutoCrop));
        Assert.Equal(2, vm.Pages.Count);
        Assert.All(vm.Pages, p => Assert.Contains(p.ImagePath, docs.Enhancer.Created)); // ham değil, iyileştirilmiş dosya gösteriliyor

        // Ham sayfa kaybolmadı: geri alma ham taranan sayfayı geri getirir (kaynağa asla yazılmaz)
        Assert.True(vm.CanUndo);
        var enhanced = vm.Pages.ToList();
        vm.UndoCommand.Execute(null);
        Assert.NotEqual(enhanced[1].ImagePath, vm.Pages[1].ImagePath);
        Assert.True(File.Exists(vm.Pages[1].ImagePath)); // özgün dosya hâlâ var ve erişilebilir
    }

    [AvaloniaFact]
    public async Task Previously_scanned_groups_are_never_touched_by_a_later_auto_processed_scan()
    {
        var (vm, _, docs) = await CreateAsync(profile: null);
        await vm.StartScanAsync(); // profilsiz, 2 sayfa (grup 1)
        var firstGroupPaths = vm.Pages.Select(p => p.ImagePath).ToList();

        // Şimdi profili seç ve ikinci bir tarama yap (grup 2)
        var p = Profile(deskew: true, autoCrop: false, blank: false);
        vm.SavedProfiles.Add(p);
        vm.SelectedSavedProfile = vm.SavedProfiles[0];
        await vm.StartScanAsync();

        Assert.Equal(4, vm.Pages.Count);
        Assert.Equal(firstGroupPaths, vm.Pages.Take(2).Select(p => p.ImagePath)); // grup 1 dokunulmadı
        Assert.Equal(2, docs.Enhancer.Calls.Count); // yalnızca grup 2'nin 2 sayfası işlendi
    }

    [AvaloniaFact]
    public async Task Manually_changed_settings_after_picking_a_profile_do_not_inherit_its_auto_processing()
    {
        var (vm, _, docs) = await CreateAsync(Profile(deskew: true, autoCrop: true, blank: true));
        vm.ScanPanel.SelectedDpi = vm.ScanPanel.DpiOptions.First(o => (int)o.Value != vm.ScanPanel.CurrentSettings.Dpi);
        Assert.True(vm.IsSelectedProfileModified);

        await vm.StartScanAsync();

        Assert.Empty(docs.Enhancer.Calls);
        Assert.All(vm.Pages, p => Assert.False(p.IsBlankCandidate));
    }

    [AvaloniaFact]
    public async Task A_failed_enhancement_leaves_the_raw_page_untouched_and_is_reported_honestly()
    {
        var (vm, _, docs) = await CreateAsync(Profile(deskew: true, autoCrop: false, blank: false));
        docs.Enhancer.FailOnCall = 1;

        await vm.StartScanAsync();

        Assert.Equal(2, vm.Pages.Count); // hiçbir sayfa kaybolmadı/çiftlenmedi
        Assert.Contains("1", vm.ScanMessageBody, StringComparison.Ordinal); // hata sayısı dürüstçe bildirilir
    }

    // ------------------------------------------------------------ boş sayfa adayı / blank candidate

    [AvaloniaFact]
    public async Task Blank_detection_flags_a_candidate_on_the_original_image_and_opens_the_existing_review_dialog_without_deleting()
    {
        var (vm, fake, docs) = await CreateAsync(Profile(deskew: false, autoCrop: false, blank: true));
        var blankPath = Path.Combine(fake.Dir, "scan-1-2.png");
        docs.Enhancer.BlankCandidatePaths.Add(blankPath);

        await vm.StartScanAsync();

        Assert.True(vm.IsBlankConfirmOpen);
        Assert.Equal(2, vm.Pages.Count); // hiçbir şey otomatik silinmedi
        Assert.True(vm.Pages[1].IsBlankCandidate);
        Assert.False(vm.Pages[0].IsBlankCandidate);

        // Elle "Boş sayfaları bul" akışı aynen çalışır / the manual find-blank flow still works unchanged
        vm.CancelBlankPagesCommand.Execute(null);
        Assert.False(vm.IsBlankConfirmOpen);
        Assert.Equal(2, vm.Pages.Count);
    }

    [AvaloniaFact]
    public async Task Confirming_the_auto_detected_blank_candidate_deletes_it_through_the_normal_undoable_path()
    {
        var (vm, fake, docs) = await CreateAsync(Profile(deskew: false, autoCrop: false, blank: true));
        docs.Enhancer.BlankCandidatePaths.Add(Path.Combine(fake.Dir, "scan-1-2.png"));

        await vm.StartScanAsync();
        vm.ConfirmBlankPagesCommand.Execute(null);

        Assert.Single(vm.Pages);
        Assert.True(vm.CanUndo);
        vm.UndoCommand.Execute(null);
        Assert.Equal(2, vm.Pages.Count); // geri alınabilir, kalıcı silme değil
    }

    // ------------------------------------------------------------ R1: kalıcı özgün / durable original

    [AvaloniaFact]
    public async Task A_corrected_page_keeps_a_durable_reference_to_its_raw_capture_and_can_restore_it()
    {
        var (vm, _, _) = await CreateAsync(Profile(deskew: true, autoCrop: true, blank: false));
        await vm.StartScanAsync();

        var corrected = vm.Pages[0];
        Assert.True(corrected.HasOriginal);
        var rawPath = corrected.OriginalImagePath!;
        Assert.True(File.Exists(rawPath));

        vm.SelectedPages.Add(corrected);
        Assert.True(vm.RestoreOriginalPageCommand.CanExecute(null));
        vm.RestoreOriginalPageCommand.Execute(null);

        Assert.Equal(rawPath, vm.Pages[0].ImagePath);
        Assert.False(vm.Pages[0].HasOriginal); // artık kendisi özgün, zincir uzamaz
        Assert.True(vm.CanUndo);

        vm.UndoCommand.Execute(null); // geri yüklemeyi geri al
        Assert.Equal(corrected.ImagePath, vm.Pages[0].ImagePath);
        Assert.True(vm.Pages[0].HasOriginal);
    }

    [AvaloniaFact]
    public async Task The_raw_file_stays_alive_across_undo_and_redo_of_the_automatic_correction()
    {
        var (vm, _, docs) = await CreateAsync(Profile(deskew: true, autoCrop: false, blank: false));
        await vm.StartScanAsync();
        var corrected = vm.Pages.ToArray();
        var originals = corrected.Select(p => p.OriginalImagePath!).ToArray();

        // Each correction is one undo step, in acquisition order. Neither step may remove a scan.
        vm.UndoCommand.Execute(null);
        Assert.Equal(2, vm.Pages.Count);
        Assert.Equal(corrected[0].ImagePath, vm.Pages[0].ImagePath);
        Assert.Equal(originals[1], vm.Pages[1].ImagePath);
        vm.UndoCommand.Execute(null);
        Assert.Equal(2, vm.Pages.Count);
        Assert.Equal(originals, vm.Pages.Select(p => p.ImagePath));
        Assert.All(originals, path =>
        {
            Assert.True(File.Exists(path));
            Assert.DoesNotContain(path, docs.Deleted);
        });

        vm.RedoCommand.Execute(null);
        Assert.Equal(2, vm.Pages.Count);
        Assert.Equal(corrected[0].ImagePath, vm.Pages[0].ImagePath);
        Assert.Equal(originals[1], vm.Pages[1].ImagePath);
        vm.RedoCommand.Execute(null);
        Assert.Equal(2, vm.Pages.Count);
        Assert.Equal(corrected.Select(p => p.ImagePath), vm.Pages.Select(p => p.ImagePath));
        Assert.All(originals, path => Assert.True(File.Exists(path)));
    }

    [AvaloniaFact]
    public async Task Auto_processing_identifies_its_own_result_by_mapping_even_if_focus_moved_during_the_await()
    {
        var (vm, fake, docs) = await CreateAsync(profile: null, pagesPerScan: 1);
        await vm.StartScanAsync(); // profilsiz ilk sayfa (grup 1)
        var firstPage = vm.Pages[0];

        var profile = Profile(deskew: true, autoCrop: false, blank: true);
        vm.SavedProfiles.Add(profile);
        vm.SelectedSavedProfile = vm.SavedProfiles[0];

        var rawPath = Path.Combine(fake.Dir, "scan-2-1.png");
        docs.Enhancer.BlankCandidatePaths.Add(rawPath);
        docs.Enhancer.Gate = new TaskCompletionSource();

        var run = vm.StartScanAsync();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Single(docs.Enhancer.Calls);

        // Bekleme sırasında kullanıcı başka bir sayfaya odaklanmış gibi davranır (R1 öncesi hata: sonuç CurrentPage
        // üzerinden bulunuyordu) / simulate the user's focus moving elsewhere while the correction is pending
        vm.CurrentPage = firstPage;
        docs.Enhancer.Gate.SetResult();
        await run;

        Assert.Equal(2, vm.Pages.Count);
        var newPage = vm.Pages[1];
        Assert.True(newPage.IsBlankCandidate); // doğru (yeni) sayfa işaretlendi
        Assert.False(firstPage.IsBlankCandidate); // odak değişimi başka bir sayfayı yanlışlıkla işaretlemedi
        Assert.Contains(newPage.ImagePath, docs.Enhancer.Created);
    }

    // ------------------------------------------------------------ R2: çökme güvenliği / crash safety

    [AvaloniaFact]
    public async Task A_failed_durable_journal_write_after_a_correction_safely_falls_back_to_the_raw_page()
    {
        // SİMÜLASYON: gerçek disk/elektrik kesintisi değil, günlük yazmanın (deterministik olarak) başarısız olduğu
        // durum. Gerçek fiziksel güç kaybı senaryosu doğrulanmadı (TEST EDİLMEDİ) — yalnızca bu yazılım durumu.
        // SIMULATION: a deterministic durable-write failure, not an actual power-loss test (NOT TESTED physically).
        // Ham sayfanın ÖN günlüğü (çift olmayan çağrılar) her zaman BAŞARILI — bu test yalnızca düzeltme-SONRASI
        // kalıcı kaydın başarısız olduğu durumu doğrular (P018AB-R1: ön günlük başarısız olsaydı düzeltme hiç
        // denenmezdi, bkz. aşağıdaki "absent"/"fail-first" testleri).
        // The raw page's PRE-flush (odd-numbered calls) always succeeds — this test isolates only the
        // POST-correction durable write failing (P018AB-R1: if the pre-flush itself failed, correction would
        // never be attempted at all — see the "absent"/"fail-first" tests below).
        var journal = new FakeJournal { FailWriteNumber = n => n % 2 == 0 };
        var (vm, _, docs) = await CreateAsync(Profile(deskew: true, autoCrop: false, blank: false), journal: journal);

        await vm.StartScanAsync();

        Assert.Equal(2, docs.Enhancer.Calls.Count); // düzeltme her iki sayfa için de denendi
        Assert.Equal(2, vm.Pages.Count); // hiçbir sayfa kaybolmadı/çiftlenmedi
        Assert.All(vm.Pages, p => Assert.False(p.HasOriginal)); // kalıcı kayıt yoktu: güvenle ham sayfaya dönüldü
        Assert.Contains("2", vm.ScanMessageBody, StringComparison.Ordinal); // durum dürüstçe bildirilir
        Assert.All(docs.Enhancer.Created, p => Assert.Contains(p, docs.Deleted)); // üretilen düzeltme dosyaları serbest bırakıldı
        Assert.False(vm.CanUndo); // asla güvenle kaydedilmemiş bir adım geri alma geçmişinde kalmaz
    }

    [AvaloniaFact]
    public async Task A_missing_journal_never_allows_automatic_correction()
    {
        var (vm, _, docs) = await CreateAsync(Profile(deskew: true, autoCrop: false, blank: false), noJournal: true);
        await vm.StartScanAsync();

        Assert.Empty(docs.Enhancer.Calls);
        Assert.Equal(2, vm.Pages.Count);
        Assert.All(vm.Pages, page =>
        {
            Assert.False(page.HasOriginal);
            Assert.True(File.Exists(page.ImagePath));
        });
        Assert.False(string.IsNullOrWhiteSpace(vm.ScanMessageBody));
    }

    [AvaloniaFact]
    public async Task A_journal_that_never_durably_commits_the_raw_page_skips_correction_entirely()
    {
        // P018AB-R1: ham sayfanın ÖN günlüğü her zaman başarısız olursa (gerçek bir günlük var ama hiç kalıcı
        // yazamıyor — "absent" / kalıcı kayıt yok), düzeltme hiç DENENMEZ: iyileştirici asla çağrılmaz, ham sayfa
        // olduğu gibi kalır ve durum dürüstçe bildirilir.
        // P018AB-R1: if the raw page's pre-flush always fails (a real journal is attached but can never durably
        // write — "absent" durable record), correction is never ATTEMPTED at all: the enhancer is never called,
        // the raw page is kept as-is, and the limitation is reported honestly.
        var journal = new FakeJournal { FailWrites = true };
        var (vm, _, docs) = await CreateAsync(Profile(deskew: true, autoCrop: false, blank: false), journal: journal);

        await vm.StartScanAsync();

        Assert.Empty(docs.Enhancer.Calls); // düzeltme hiç denenmedi
        Assert.Equal(2, vm.Pages.Count); // ham sayfalar kayıpsız kaldı
        Assert.All(vm.Pages, p => Assert.False(p.HasOriginal)); // hiçbir şey işlenmiş gibi davranılmadı
        Assert.Contains("2", vm.ScanMessageBody, StringComparison.Ordinal); // durum dürüstçe bildirilir
        Assert.False(vm.CanUndo);
    }

    [AvaloniaFact]
    public async Task A_raw_page_whose_first_journal_write_fails_skips_only_that_pages_correction()
    {
        // P018AB-R1: yalnızca İLK günlük yazımı (sayfa 1'in ham ön-günlüğü) başarısız olur; sonrakiler normal
        // çalışır. Sayfa 1'in düzeltmesi hiç denenmez (ham korunur, dürüst hata), ama sayfa 2'nin ham ön-günlüğü
        // başarılı olduğundan onun düzeltmesi normal şekilde denenir ve kalıcı kaydedilir.
        // Only the VERY FIRST journal write (page 1's raw pre-flush) fails; later ones succeed normally. Page 1's
        // correction is never attempted (raw kept, honest failure), but page 2's raw pre-flush succeeds, so its
        // correction proceeds normally and is durably committed.
        var journal = new FakeJournal { FailWriteNumber = n => n == 1 };
        var (vm, _, docs) = await CreateAsync(Profile(deskew: true, autoCrop: false, blank: false), journal: journal);

        await vm.StartScanAsync();

        Assert.Single(docs.Enhancer.Calls); // yalnızca sayfa 2 için denendi
        Assert.Equal(2, vm.Pages.Count);
        Assert.False(vm.Pages[0].HasOriginal); // sayfa 1: düzeltme hiç denenmedi, ham kaldı
        Assert.True(vm.Pages[1].HasOriginal); // sayfa 2: düzeltme denendi ve kalıcı kaydedildi
        Assert.Contains("1", vm.ScanMessageBody, StringComparison.Ordinal); // tek sayfalık hata dürüstçe bildirilir
    }

    [AvaloniaFact]
    public async Task A_missing_enhancer_is_reported_honestly_instead_of_pretending_success()
    {
        var (vm, _, docs) = await CreateAsync(Profile(deskew: true, autoCrop: false, blank: true), disableEnhancer: true);

        await vm.StartScanAsync();

        Assert.Equal(2, vm.Pages.Count); // ham sayfalar kayıpsız kaldı
        Assert.All(vm.Pages, p => Assert.False(p.HasOriginal)); // hiçbir şey işlenmiş gibi davranılmadı
        Assert.All(vm.Pages, p => Assert.False(p.IsBlankCandidate));
        Assert.Contains(BilgeScan.App.Localization.Localizer.Instance["Profile_AutoEnhanceUnavailable"],
            vm.ScanMessageBody, StringComparison.Ordinal);
    }
}
