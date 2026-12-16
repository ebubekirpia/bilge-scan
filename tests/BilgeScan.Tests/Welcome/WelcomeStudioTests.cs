using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using BilgeScan.App.ViewModels;
using BilgeScan.App.Views;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Welcome;

/// <summary>P007B karşılama stüdyosu: cihaz önceliği, hızlı renk, profil çipleri, araçlar, devam şeridi.</summary>
public class WelcomeStudioTests
{
    private static readonly ScanDeviceInfo _cam = new(ScanDriverKind.Wia, "cam", "Integrated Camera");
    private static readonly ScanDeviceInfo _scanner = new(ScanDriverKind.Wia, "sc", "Canon LiDE 300");
    private static readonly ScanDeviceInfo _scanner2 = new(ScanDriverKind.Wia, "sc2", "Brother DCP");

    [Fact]
    public void Camera_like_devices_are_detected_by_name()
    {
        Assert.True(_cam.IsCameraLike);
        Assert.True(new ScanDeviceInfo(ScanDriverKind.Wia, "x", "USB Web Cam").IsCameraLike);
        Assert.False(_scanner.IsCameraLike);
    }

    [AvaloniaFact]
    public async Task Physical_scanners_are_listed_and_selected_before_cameras()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeScannerService(_cam, _scanner);
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true }, scanner: fake);
        try
        {
            await vm.RefreshDevicesAsync();
            Assert.Equal(_scanner, vm.ScanPanel.SelectedDevice);
            Assert.Equal(_scanner, vm.ScanPanel.Devices[0]);
            Assert.Contains(_cam, vm.ScanPanel.Devices); // kamera yine de seçilebilir
        }
        finally
        {
            vm.Dispose();
        }
    }

    [AvaloniaFact]
    public async Task Quick_colour_and_device_switch_do_not_rewrite_the_saved_profile()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeScannerService(_scanner, _scanner2)
        {
            Capabilities = new ScanDeviceCapabilities([PaperSourceKind.Flatbed], [150, 300],
                [ColorModeKind.Color, ColorModeKind.Grayscale, ColorModeKind.BlackAndWhite], [PaperSizeKind.A4]),
        };
        var profile = new ScanProfile
        {
            Id = Guid.NewGuid(), Name = "Fatura", Favorite = true,
            Scan = new ScanSettings { Driver = ScanDriverKind.Wia, DeviceId = _scanner.Id, Dpi = 300, ColorMode = ColorModeKind.Color },
        };
        var (vm, saved) = TestHelpers.CreateViewModel(
            new AppSettings { HasCompletedOnboarding = true, ScanProfiles = new ScanProfileList([profile]) }, scanner: fake);
        try
        {
            await vm.RefreshDevicesAsync();
            vm.SelectProfileChipCommand.Execute(Assert.Single(vm.ProfileRows));
            Assert.True(vm.IsQuickColor);

            vm.SetQuickColorCommand.Execute(ColorModeKind.Grayscale);
            Assert.True(vm.IsQuickGray);
            Assert.False(vm.IsQuickColor);
            Assert.True(vm.HasSelectedProfileModifiedNote);
            Assert.Equal(ColorModeKind.Color, vm.SavedProfiles.Single().Scan.ColorMode); // profil dosyada değişmedi

            vm.SelectWelcomeDeviceCommand.Execute(_scanner2);
            Assert.Equal(_scanner2, vm.ScanPanel.SelectedDevice);
            Assert.Equal(_scanner.Id, vm.SavedProfiles.Single().Scan.DeviceId);

            // profile yeniden basmak hızlı değişiklikleri geri alır
            vm.SelectProfileChipCommand.Execute(vm.ProfileRows[0]);
            Assert.True(vm.IsQuickColor);
        }
        finally
        {
            vm.Dispose();
        }
    }

    [AvaloniaFact]
    public void Welcome_offers_one_import_area_the_four_tools_and_a_continue_strip_only_for_unsaved_work()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true }, showWelcome: true);
        var window = TestHelpers.ShowWindow(vm);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        var texts = TestHelpers.VisibleTexts(window).ToList();
        foreach (var label in new[] { "Dosya Aktarımı", "Birleştir", "Böl", "Sıkıştır", "Resimlerden PDF", "Dosyaları buraya bırakın" })
        {
            Assert.Contains(label, texts);
        }

        Assert.Single(welcome.GetVisualDescendants().OfType<Button>(), b => b.Name == "ImportCard");
        Assert.Equal(1, texts.Count(t => t == "Dosya içe aktar" || t == "Dosyaları buraya bırakın"));
        Assert.False(Find(welcome, "ContinueRow").IsEffectivelyVisible);
        // araçlar, dosya alma kullanılabilirliğini izler (belge hizmeti yoksa hepsi birlikte devre dışı)
        var importEnabled = Find(welcome, "ImportCard").IsEffectivelyEnabled;
        Assert.Equal(importEnabled, Find(welcome, "MergeToolButton").IsEffectivelyEnabled);
        Assert.Equal(importEnabled, Find(welcome, "SplitToolButton").IsEffectivelyEnabled);
        Assert.Equal(importEnabled, Find(welcome, "ImagesToolButton").IsEffectivelyEnabled);
        Assert.Equal(importEnabled, Find(welcome, "PagesToolButton").IsEffectivelyEnabled);
        Assert.Equal(importEnabled, Find(welcome, "OcrToolButton").IsEffectivelyEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void Paper_source_and_dpi_controls_on_the_welcome_screen_bind_to_the_real_scan_panel()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true }, showWelcome: true);
        var window = TestHelpers.ShowWindow(vm);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        var sourceList = Find<ListBox>(welcome, "PaperSourceList");
        var dpiCombo = Find<ComboBox>(welcome, "DpiCombo");
        Assert.Same(vm.ScanPanel.SelectedPaperSource, sourceList.SelectedItem);
        Assert.Same(vm.ScanPanel.SelectedDpi, dpiCombo.SelectedItem);

        // Kontrolden seçim değiştirmek gerçek tarama ayarını değiştirir (sahte cihaz/veriler yok)
        var feeder = vm.ScanPanel.PaperSources.Single(o => (PaperSourceKind)o.Value == PaperSourceKind.Feeder);
        sourceList.SelectedItem = feeder;
        TestHelpers.Pump();
        Assert.Equal(PaperSourceKind.Feeder, vm.ScanPanel.CurrentSettings.PaperSource);

        var dpi600 = vm.ScanPanel.DpiOptions.Single(o => (int)o.Value == 600);
        dpiCombo.SelectedItem = dpi600;
        TestHelpers.Pump();
        Assert.Equal(600, vm.ScanPanel.CurrentSettings.Dpi);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Paper_source_and_dpi_options_the_device_does_not_support_are_disabled_on_the_welcome_screen()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var fake = new FakeScannerService(_scanner)
        {
            Capabilities = new ScanDeviceCapabilities([PaperSourceKind.Flatbed], [150, 300],
                [ColorModeKind.Color, ColorModeKind.Grayscale, ColorModeKind.BlackAndWhite], [PaperSizeKind.A4]),
        };
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true }, showWelcome: true, scanner: fake);
        var window = TestHelpers.ShowWindow(vm);
        var welcome = window.GetVisualDescendants().OfType<WelcomeView>().Single();

        await vm.RefreshDevicesAsync();
        TestHelpers.Pump();

        var sourceList = Find<ListBox>(welcome, "PaperSourceList");
        var dpiCombo = Find<ComboBox>(welcome, "DpiCombo");
        var feederItem = sourceList.GetVisualDescendants().OfType<ListBoxItem>()
            .Single(i => ((OptionItem)i.DataContext!).Value is PaperSourceKind.Feeder);
        Assert.False(feederItem.IsEffectivelyEnabled);

        // Yetenek dışı DPI değerleri de devre dışı (model düzeyi, açılır kutunun kendi mekanizması)
        var dpi600 = vm.ScanPanel.DpiOptions.Single(o => (int)o.Value == 600);
        Assert.False(dpi600.IsEnabled);
        var dpi150 = vm.ScanPanel.DpiOptions.Single(o => (int)o.Value == 150);
        Assert.True(dpi150.IsEnabled);
        Assert.Same(dpiCombo.ItemsSource, vm.ScanPanel.DpiOptions);

        window.Close();
    }

    /// <summary>P009B-006: "Sayfaları düzenle" dosya seçer, içe aktarır ve mevcut büyük odak düzenleyiciyi açar.</summary>
    [AvaloniaFact]
    public async Task Pages_tool_imports_a_file_and_opens_the_existing_page_editor()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true },
            showWelcome: true, documents: fake.Services);
        var source = Path.Combine(FakeDocumentServices.NewDir(), "Belge.pdf");
        File.WriteAllBytes(source, [0]);
        fake.Dialogs.OpenAnswer = [source];

        Assert.True(vm.OpenPagesToolCommand.CanExecute(null));
        await vm.OpenPagesToolCommand.ExecuteAsync(null);

        Assert.False(vm.IsWelcomeVisible);
        Assert.True(vm.IsEditorOpen);
        Assert.NotNull(vm.EditorPage);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Pages_tool_does_nothing_when_the_file_pick_is_cancelled()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true },
            showWelcome: true, documents: fake.Services);
        fake.Dialogs.OpenAnswer = [];

        await vm.OpenPagesToolCommand.ExecuteAsync(null);

        Assert.True(vm.IsWelcomeVisible);
        Assert.False(vm.IsEditorOpen);
        vm.Dispose();
    }

    /// <summary>
    /// P009B-006: "Metin tanıma" dosya seçer, içe aktarır ve çalışma alanının mevcut OCR menüsünü (profil düğmesi)
    /// açmasını ister; OCR ayarını DEĞİŞTİRMEZ ve hiçbir kaydetme/dışa aktarma çağrısı yapmaz (motor kendiliğinden çalışmaz).
    /// </summary>
    [AvaloniaFact]
    public async Task Ocr_tool_imports_a_file_and_requests_the_existing_ocr_menu_without_running_ocr()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true },
            showWelcome: true, documents: fake.Services);
        var source = Path.Combine(FakeDocumentServices.NewDir(), "Belge.pdf");
        File.WriteAllBytes(source, [0]);
        fake.Dialogs.OpenAnswer = [source];
        var requested = 0;
        vm.OcrMenuOpenRequested += (_, _) => requested++;
        var ocrSettingBefore = vm.Settings.PdfOcr;

        Assert.True(vm.OpenOcrToolCommand.CanExecute(null));
        await vm.OpenOcrToolCommand.ExecuteAsync(null);

        Assert.False(vm.IsWelcomeVisible);
        Assert.Equal(1, requested);
        Assert.Equal(ocrSettingBefore, vm.Settings.PdfOcr); // ayar kendiliğinden değişmez
        Assert.Empty(fake.Exporter.PdfCalls); // OCR/kaydetme otomatik çalışmaz
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Ocr_tool_does_nothing_when_the_file_pick_is_cancelled()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true },
            showWelcome: true, documents: fake.Services);
        fake.Dialogs.OpenAnswer = [];
        var requested = 0;
        vm.OcrMenuOpenRequested += (_, _) => requested++;

        await vm.OpenOcrToolCommand.ExecuteAsync(null);

        Assert.True(vm.IsWelcomeVisible);
        Assert.Equal(0, requested);
        vm.Dispose();
    }

    /// <summary>P009B-007: başarısız içe aktarma (sahte dosya bozuk) düzenleyiciyi açmaz; başarısız/iptal edilen
    /// içe aktarma hiçbir önceki sayfaya değil, yalnızca gerçek yeni sayfaya bağlıdır.
    /// A failed import must never open the editor, even though the screen already left the welcome view.</summary>
    [AvaloniaFact]
    public async Task Pages_tool_does_not_open_the_editor_when_the_import_fails()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true },
            showWelcome: true, documents: fake.Services);
        var source = Path.Combine(FakeDocumentServices.NewDir(), "bozuk.pdf");
        File.WriteAllBytes(source, [0]);
        fake.Dialogs.OpenAnswer = [source];
        fake.Importer.Failures["bozuk.pdf"] = ImportErrorKind.Corrupt;

        await vm.OpenPagesToolCommand.ExecuteAsync(null);

        Assert.False(vm.IsEditorOpen);
        Assert.Empty(vm.Pages);
        vm.Dispose();
    }

    /// <summary>P009B-007: aynı başarısız içe aktarma kuralı "Metin tanıma" için de geçerli.</summary>
    [AvaloniaFact]
    public async Task Ocr_tool_does_not_request_the_ocr_menu_when_the_import_fails()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true },
            showWelcome: true, documents: fake.Services);
        var source = Path.Combine(FakeDocumentServices.NewDir(), "bozuk.pdf");
        File.WriteAllBytes(source, [0]);
        fake.Dialogs.OpenAnswer = [source];
        fake.Importer.Failures["bozuk.pdf"] = ImportErrorKind.Corrupt;
        var requested = 0;
        vm.OcrMenuOpenRequested += (_, _) => requested++;

        await vm.OpenOcrToolCommand.ExecuteAsync(null);

        Assert.Equal(0, requested);
        Assert.Empty(vm.Pages);
        vm.Dispose();
    }

    /// <summary>
    /// P009B-007: kaydedilmemiş belge varken "Sayfaları düzenle" seçilince önce onay sorulur; "PDF olarak
    /// kaydet, sonra yeni belge" ile kabul edilince araç niyeti (düzenleyiciyi aç) korunur ve asıl yeni içe
    /// aktarmadan sonra uygulanır — önceki belgenin sayfalarına değil.
    /// The tool intent survives the unsaved-document confirmation and fires only after the queued import.
    /// </summary>
    [AvaloniaFact]
    public async Task Pages_tool_preserves_its_intent_through_an_accepted_unsaved_document_confirmation()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true },
            showWelcome: false, documents: fake.Services);
        var firstDir = FakeDocumentServices.NewDir();
        fake.Importer.PageCounts["eski.pdf"] = 2;
        await vm.ImportPathsAsync([Path.Combine(firstDir, "eski.pdf")]);
        vm.GoHomeCommand.Execute(null);
        Assert.True(vm.IsWelcomeVisible);
        Assert.True(vm.IsDocumentDirty);

        var newDir = FakeDocumentServices.NewDir();
        var newFile = Path.Combine(newDir, "yeni.pdf");
        File.WriteAllBytes(newFile, [0]);
        fake.Dialogs.OpenAnswer = [newFile];

        await vm.OpenPagesToolCommand.ExecuteAsync(null);
        Assert.True(vm.IsNewDocumentConfirmOpen);
        Assert.False(vm.IsEditorOpen);

        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(firstDir, "kaydedilen.pdf"));
        await vm.SaveThenNewCommand.ExecuteAsync(null);

        Assert.False(vm.IsWelcomeVisible);
        Assert.True(vm.IsEditorOpen);
        Assert.Single(vm.Pages); // yalnızca yeni içe aktarılan sayfa, eski belgenin sayfaları değil
        Assert.Equal("yeni.pdf", vm.Groups[0].Title);
        vm.Dispose();
    }

    /// <summary>
    /// P009B-007: kaydedilmemiş belge sorusunda "Vazgeç" seçilince araç niyeti ve kuyruktaki dosyalar tamamen
    /// silinir; sonradan "kaydetmeden kapat" akışı tetiklense bile ne içe aktarma ne de düzenleyici açılışı olur.
    /// Cancelling the confirmation clears the queued intent entirely — a later discard never imports it.
    /// </summary>
    [AvaloniaFact]
    public async Task Pages_tool_clears_the_pending_intent_when_the_confirmation_is_cancelled()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true },
            showWelcome: false, documents: fake.Services);
        fake.Importer.PageCounts["eski.pdf"] = 2;
        await vm.ImportPathsAsync([Path.Combine(FakeDocumentServices.NewDir(), "eski.pdf")]);
        vm.GoHomeCommand.Execute(null);

        var newFile = Path.Combine(FakeDocumentServices.NewDir(), "yeni.pdf");
        File.WriteAllBytes(newFile, [0]);
        fake.Dialogs.OpenAnswer = [newFile];
        await vm.OpenPagesToolCommand.ExecuteAsync(null);
        Assert.True(vm.IsNewDocumentConfirmOpen);

        vm.CancelNewDocumentCommand.Execute(null);
        Assert.False(vm.IsNewDocumentConfirmOpen);
        Assert.Equal(2, vm.Pages.Count); // belge korunur / the document is kept

        vm.RequestDiscardCommand.Execute(null);
        vm.ConfirmDiscardCommand.Execute(null);

        Assert.Empty(vm.Pages); // belge kapatıldı ama bekleyen içe aktarma yok / closed, nothing queued to import
        Assert.False(vm.IsEditorOpen);
        Assert.Equal(["eski.pdf"], fake.Importer.Calls.Select(Path.GetFileName)); // "yeni.pdf" asla içe aktarılmadı
        vm.Dispose();
    }

    private static Control Find(Control root, string name) =>
        root.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);

    private static T Find<T>(Visual root, string name)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
}
