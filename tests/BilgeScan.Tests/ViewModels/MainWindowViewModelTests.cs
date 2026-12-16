using Avalonia.Headless.XUnit;
using BilgeScan.App.Localization;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Core.Viewing;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.ViewModels;

/// <summary>
/// ViewModel davranışları. Tema/dil gibi süreç genelindeki durumlara dokunduğu için UI thread'inde çalışır.
/// View-model behaviour; runs on the UI thread because it touches process-wide theme/language state.
/// </summary>
public class MainWindowViewModelTests
{
    // P001R1: eski üst araç çubuğu yerini Stüdyo Çalışma Alanı eylemlerine bıraktı (tarama çubuğu, hızlı işlem
    // çubuğu, seçim araçları, Diğer işlemler). Aynı kural geçerli: hazır olmayan her eylem devre dışı ve aşamasını söyler.
    // P001R1: the old toolbar became the studio workspace actions; the same rule applies.
    [AvaloniaFact]
    public void Unimplemented_workspace_actions_are_disabled_and_name_their_phase()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel();

        // P002: Tara gerçek; P003: döndürme ve silme gerçek / scanning, rotate and delete are real now
        var implemented = new[] { vm.EditAction, vm.RotateAction, vm.RotateLeftAction, vm.DeleteAction };
        Assert.All(implemented, item => Assert.True(item.IsImplemented));
        var items = vm.WorkspaceActions.Except(implemented).ToList();

        Assert.Equal(8, items.Count);
        Assert.All(items, item =>
        {
            Assert.False(item.IsImplemented);
            Assert.False(item.Command.CanExecute(null));
            Assert.Contains(item.PlannedPhase!, item.ToolTip, StringComparison.Ordinal);
            Assert.Contains("henüz kullanılamıyor", item.ToolTip, StringComparison.Ordinal);
        });
    }

    [AvaloniaFact]
    public void Workspace_contains_every_required_action_in_order()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel();

        var labels = vm.WorkspaceActions.Select(i => i.Label).ToList();

        Assert.Equal(
            ["PDF olarak kaydet", "Resim", "Yazdır", "Metin tanıma (OCR)", "PDF sıkıştır", "PDF böl", "Düzenle", "Döndür",
                "Sola döndür", "Sil", "Ayrı belge", "Ayraç"],
            labels);
    }

    [AvaloniaFact]
    public void Scanning_is_not_simulated_no_devices_and_start_disabled()
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel();

        Assert.Empty(vm.ScanPanel.Devices);
        Assert.False(vm.ScanPanel.IsDeviceDetectionAvailable);
        Assert.False(vm.StartScanCommand.CanExecute(null));
        Assert.False(vm.RefreshScannersCommand.CanExecute(null));
        Assert.False(vm.IsScanInProgress);
        Assert.Empty(vm.Pages);
        Assert.False(vm.IsDemoContent);
    }

    [AvaloniaFact]
    public void Scan_settings_changes_are_persisted()
    {
        TestHelpers.ResetGlobals();
        var (vm, saved) = TestHelpers.CreateViewModel();

        vm.ScanPanel.SelectedDpi = vm.ScanPanel.DpiOptions.Single(o => (int)o.Value == 600);
        vm.ScanPanel.SelectedColorMode = vm.ScanPanel.ColorModes.Single(o => (ColorModeKind)o.Value == ColorModeKind.Grayscale);
        vm.ScanPanel.SelectedPaperSource = vm.ScanPanel.PaperSources.Single(o => (PaperSourceKind)o.Value == PaperSourceKind.Duplex);

        var last = saved[^1].LastScanSettings!;
        Assert.Equal(600, last.Dpi);
        Assert.Equal(ColorModeKind.Grayscale, last.ColorMode);
        Assert.Equal(PaperSourceKind.Duplex, last.PaperSource);
    }

    [AvaloniaFact]
    public void Windows_scan_panel_offers_only_windows_drivers()
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel(platform: PlatformKind.Windows);
        Assert.Equal(
            [ScanDriverKind.Wia, ScanDriverKind.Twain, ScanDriverKind.Escl],
            vm.ScanPanel.Drivers.Select(d => (ScanDriverKind)d.Value));
    }

    [AvaloniaFact]
    public void Shelf_toggle_and_thumbnail_size_are_persisted()
    {
        TestHelpers.ResetGlobals();
        var (vm, saved) = TestHelpers.CreateViewModel();

        vm.ToggleThumbnailPanelCommand.Execute(null);
        Assert.False(vm.IsThumbnailPanelVisible);
        Assert.False(saved[^1].IsThumbnailPanelVisible);

        vm.SetThumbnailSizeCommand.Execute(BilgeScan.Core.Documents.ShelfThumbnailSize.Large);
        Assert.Equal(BilgeScan.Core.Documents.ShelfThumbnailSize.Large, saved[^1].ThumbnailSize);

        vm.UpdateShelfWidth(360);
        Assert.Equal(360, saved[^1].ThumbnailPanelWidth);
    }

    [AvaloniaFact]
    public void Language_change_updates_view_model_texts_and_is_persisted()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, saved) = TestHelpers.CreateViewModel(new AppSettings { Language = LanguagePreference.Turkish });
        Assert.Equal("0 sayfa", vm.PageCountText);

        vm.SelectedLanguageOption = vm.LanguageOptions.Single(o => (LanguagePreference)o.Value == LanguagePreference.English);

        Assert.Equal("en-US", Localizer.Instance.Culture.Name);
        Assert.Equal("0 pages", vm.PageCountText);
        Assert.Equal("Save as PDF", vm.WorkspaceActions[0].Label);
        Assert.Equal(LanguagePreference.English, saved[^1].Language);
        TestHelpers.ResetGlobals();
    }

    [AvaloniaFact]
    public void Dialogs_open_one_at_a_time_and_close()
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel();

        vm.OpenSettingsCommand.Execute(null);
        Assert.True(vm.IsSettingsOpen);
        vm.OpenSupportCommand.Execute(null);
        Assert.False(vm.IsSettingsOpen);
        Assert.True(vm.IsSupportOpen);
        Assert.True(vm.IsAnyDialogOpen);
        vm.CloseDialogCommand.Execute(null);
        Assert.False(vm.IsAnyDialogOpen);
    }

    /// <summary>P017A: Ayarlar kategorileri varsayılan olarak Genel'dir, yalnızca seçili kategori görünür ve
    /// kategori seçimi dil değişince de doğru kalır.
    /// Settings categories default to General, only the selected category is visible, and the selection
    /// survives a language change.</summary>
    [AvaloniaFact]
    public void Settings_categories_default_to_general_and_switch_exclusively()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel();

        Assert.Equal(SettingsCategory.General, vm.SelectedSettingsCategoryOption.Value);
        Assert.True(vm.IsGeneralCategorySelected);
        Assert.False(vm.IsScanProfilesCategorySelected);
        Assert.False(vm.IsAppearanceCategorySelected);
        Assert.False(vm.IsShortcutsCategorySelected);
        Assert.False(vm.IsSecurityUpdateCategorySelected);

        vm.SelectedSettingsCategoryOption = vm.SettingsCategoryOptions.Single(o =>
            (SettingsCategory)o.Value == SettingsCategory.SecurityUpdate);

        Assert.True(vm.IsSecurityUpdateCategorySelected);
        Assert.False(vm.IsGeneralCategorySelected);
        Assert.False(vm.IsScanProfilesCategorySelected);
        Assert.False(vm.IsAppearanceCategorySelected);
        Assert.False(vm.IsShortcutsCategorySelected);

        var selectedBefore = (SettingsCategory)vm.SelectedSettingsCategoryOption.Value;
        vm.SelectedLanguageOption = vm.LanguageOptions.Single(o => (LanguagePreference)o.Value == LanguagePreference.English);
        Assert.Equal(selectedBefore, vm.SelectedSettingsCategoryOption.Value);
        Assert.True(vm.IsSecurityUpdateCategorySelected);
        TestHelpers.ResetGlobals();
    }

    [AvaloniaFact]
    public void Zoom_and_navigation_are_disabled_without_pages()
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel();

        Assert.False(vm.ZoomInCommand.CanExecute(null));
        Assert.False(vm.FitPageCommand.CanExecute(null));
        Assert.False(vm.NextPageCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void Demo_pages_are_always_flagged_and_status_says_they_are_not_real()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel();

        vm.LoadDemoPages(TestHelpers.CreateDemoPages(3));

        Assert.True(vm.IsDemoContent);
        Assert.All(vm.Pages, p => Assert.True(p.IsDemo));
        Assert.Contains("gerçek tarama değil", vm.StatusText, StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], vm.Pages.Select(p => p.Number));
        Assert.Equal("1 / 3", vm.PageIndicatorText);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Zoom_commands_change_scale_and_mode()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel();
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(2));
        vm.SetViewport(900, 700);

        Assert.Equal(ZoomMode.FitPage, vm.ZoomMode);
        vm.ActualSizeCommand.Execute(null);
        Assert.Equal(1.0, vm.ZoomScale);
        Assert.Equal("%100", vm.ZoomText); // Türkçe yüzde biçimi / Turkish percent format
        vm.ZoomInCommand.Execute(null);
        Assert.Equal(1.25, vm.ZoomScale);
        vm.FitWidthCommand.Execute(null);
        Assert.Equal(ZoomMode.FitWidth, vm.ZoomMode);
        vm.NextPageCommand.Execute(null);
        Assert.Equal(2, vm.CurrentPage!.Number);
        Assert.False(vm.NextPageCommand.CanExecute(null));
        vm.Dispose();
    }
}
