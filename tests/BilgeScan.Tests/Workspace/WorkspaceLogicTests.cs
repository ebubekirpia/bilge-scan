using Avalonia.Headless.XUnit;
using BilgeScan.App.Services;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Workspace;

/// <summary>
/// Stüdyo Çalışma Alanı davranışları: belge durumu ve kaydetme kuralları, karşılamaya dönüş (OI-19), kaydedilmemiş
/// belge koruması, raf, seçim, kapsam, kalıcılık ve hazır olmayan işlevlerin devre dışı kalması.
/// Studio workspace behaviour: save rules, return home, unsaved-document protection, shelf, selection, scope,
/// persistence and disabled unfinished features.
/// </summary>
public class WorkspaceLogicTests
{
    private static readonly int[] _groups = [24, 36, 4];

    private static MainWindowViewModel CreateWithPages(out List<AppSettings> saved, int count = 64, int[]? groups = null)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, s) = TestHelpers.CreateViewModel();
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(count), groups ?? _groups);
        vm.SetShelfViewport(AppSettings.DefaultThumbnailPanelWidth);
        saved = s;
        return vm;
    }

    // ------------------------------------------------------------ Kaydetme kuralları / save rules

    [Fact]
    public void Document_state_follows_the_save_rules()
    {
        var doc = new DocumentState();
        Assert.False(doc.IsDirty);

        doc.MarkChanged(64);
        Assert.True(doc.IsDirty);

        // İptal ve hata belgeyi "kaydedilmedi" bırakır / cancel and failure keep it unsaved
        Assert.False(doc.ApplySaveResult(SaveScope.AllPages, SaveOutcome.Cancelled));
        Assert.False(doc.ApplySaveResult(SaveScope.AllPages, SaveOutcome.Failed));

        // Seçili sayfalar veya bir grup kaydedilince tüm belge kaydedilmiş sayılmaz
        // Saving selected pages or one group never marks the whole document saved
        Assert.False(doc.ApplySaveResult(SaveScope.SelectedPages, SaveOutcome.Saved));
        Assert.False(doc.ApplySaveResult(SaveScope.SelectedGroup, SaveOutcome.Saved));
        Assert.True(doc.IsDirty);

        Assert.True(doc.ApplySaveResult(SaveScope.AllPages, SaveOutcome.Saved));
        Assert.False(doc.IsDirty);

        // Kayıttan sonraki değişiklik yeniden "kaydedilmedi" yapar / a later change makes it unsaved again
        doc.MarkChanged(65);
        Assert.True(doc.IsDirty);

        doc.Reset();
        Assert.False(doc.IsDirty);
        Assert.Equal(0, doc.PageCount);
    }

    [AvaloniaFact]
    public void Saving_only_selected_pages_keeps_the_document_unsaved()
    {
        var vm = CreateWithPages(out _);
        vm.ActivatePage(vm.Pages[2], toggle: true, extend: false);
        vm.SetSaveScopeCommand.Execute(SaveScope.SelectedPages);

        vm.CompleteSave(SaveScope.SelectedPages, SaveOutcome.Saved);
        Assert.True(vm.IsDocumentDirty);
        Assert.Equal("Kaydedilmedi", vm.QuickState);

        vm.CompleteSave(SaveScope.AllPages, SaveOutcome.Cancelled);
        Assert.True(vm.IsDocumentDirty);
        Assert.Equal(64, vm.Pages.Count);

        vm.CompleteSave(SaveScope.AllPages, SaveOutcome.Failed);
        Assert.True(vm.IsDocumentDirty);
        Assert.Equal(64, vm.Pages.Count);

        vm.CompleteSave(SaveScope.AllPages, SaveOutcome.Saved);
        Assert.False(vm.IsDocumentDirty);
        Assert.Equal("Kaydedildi", vm.QuickState);
        vm.Dispose();
    }

    // ------------------------------------------------------------ Karşılamaya dönüş / return home (OI-19)

    [AvaloniaFact]
    public void Returning_home_keeps_the_document_and_continue_restores_it()
    {
        var vm = CreateWithPages(out _);
        vm.ActivatePage(vm.Pages[23], toggle: false, extend: false);
        vm.ActivatePage(vm.Pages[25], toggle: true, extend: false);

        Assert.True(vm.GoHomeCommand.CanExecute(null));
        vm.GoHomeCommand.Execute(null);

        Assert.True(vm.IsWelcomeVisible);
        Assert.Equal(64, vm.Pages.Count);
        Assert.Equal(26, vm.CurrentPage!.Number);
        Assert.Single(vm.SelectedPages);
        Assert.True(vm.ContinueDocumentCommand.CanExecute(null));
        Assert.Equal("Adsız belge · 64 sayfa · kaydedilmedi", vm.ContinueDocumentText);

        vm.ContinueDocumentCommand.Execute(null);
        Assert.False(vm.IsWelcomeVisible);
        Assert.Equal(26, vm.CurrentPage!.Number);
        Assert.True(vm.IsDocumentDirty);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Returning_home_is_blocked_while_scanning()
    {
        var vm = CreateWithPages(out _);
        vm.SetScanInProgress(true);

        Assert.False(vm.GoHomeCommand.CanExecute(null));
        Assert.Contains("Tarama sürerken", vm.BrandToolTip, StringComparison.Ordinal);

        vm.SetScanInProgress(false);
        Assert.True(vm.GoHomeCommand.CanExecute(null));
        Assert.Contains("belge açık kalır", vm.BrandToolTip, StringComparison.Ordinal);

        // Karşılama ekranındaki tarama ışını da (gerçek tarama) dönüşü engeller
        vm.Welcome.SetScannerState(new ScannerState(ScannerStatus.Scanning, "Tarayıcı", 1, 0.5));
        Assert.False(vm.GoHomeCommand.CanExecute(null));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void New_scan_with_an_unsaved_document_asks_first_and_never_deletes_silently()
    {
        var vm = CreateWithPages(out _);
        vm.GoHomeCommand.Execute(null);

        vm.NewScanCommand.Execute(null);
        Assert.True(vm.IsNewDocumentConfirmOpen);
        Assert.True(vm.IsWelcomeVisible);
        Assert.Equal(64, vm.Pages.Count);

        // Vazgeç, Esc ve arka plan tıklaması belgeyi korur / cancel, Esc and backdrop keep the document
        vm.CancelNewDocumentCommand.Execute(null);
        Assert.False(vm.IsConfirmOpen);
        vm.NewScanCommand.Execute(null);
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.IsConfirmOpen);
        vm.NewScanCommand.Execute(null);
        vm.CloseDialogCommand.Execute(null);
        Assert.False(vm.IsConfirmOpen);
        Assert.Equal(64, vm.Pages.Count);

        // Kaydetmeden kapat ikinci bir onay ister / discard needs a second confirmation
        vm.NewScanCommand.Execute(null);
        vm.RequestDiscardCommand.Execute(null);
        Assert.True(vm.IsDiscardConfirmOpen);
        Assert.False(vm.IsNewDocumentConfirmOpen);
        Assert.Equal(64, vm.Pages.Count);
        vm.CancelDiscardCommand.Execute(null);
        Assert.True(vm.IsNewDocumentConfirmOpen);
        Assert.Equal(64, vm.Pages.Count);

        vm.RequestDiscardCommand.Execute(null);
        Assert.Contains("64", vm.DiscardBodyText, StringComparison.Ordinal);
        vm.ConfirmDiscardCommand.Execute(null);

        Assert.Empty(vm.Pages);
        Assert.Empty(vm.Groups);
        Assert.False(vm.IsDocumentDirty);
        Assert.False(vm.IsConfirmOpen);
        Assert.False(vm.IsWelcomeVisible);
        Assert.False(vm.IsDemoContent);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Continue_from_the_question_keeps_everything()
    {
        var vm = CreateWithPages(out _);
        vm.GoHomeCommand.Execute(null);
        vm.NewScanCommand.Execute(null);

        vm.ContinueDocumentCommand.Execute(null);

        Assert.False(vm.IsConfirmOpen);
        Assert.False(vm.IsWelcomeVisible);
        Assert.Equal(64, vm.Pages.Count);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Save_then_new_is_not_offered_as_working_before_P004()
    {
        var vm = CreateWithPages(out _);
        Assert.False(vm.SaveThenNewCommand.CanExecute(null));
        Assert.Contains("P004", vm.SaveThenNewToolTip, StringComparison.Ordinal);
        Assert.False(vm.ConfirmDiscardCommand.CanExecute(null));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void New_scan_without_a_document_opens_an_empty_workspace()
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel(showWelcome: true,
            settings: AppSettings.Default with { HasCompletedOnboarding = true });

        vm.NewScanCommand.Execute(null);

        Assert.False(vm.IsConfirmOpen);
        Assert.False(vm.IsWelcomeVisible);
        Assert.False(vm.HasPages);
        Assert.False(vm.ContinueDocumentCommand.CanExecute(null));
    }

    // ------------------------------------------------------------ Raf / shelf

    [AvaloniaFact]
    public void Scan_groups_are_named_scan_n_and_kept_in_the_background()
    {
        var vm = CreateWithPages(out _);

        Assert.Equal(["Tarama 1", "Tarama 2", "Tarama 3"], vm.Groups.Select(g => g.Title));
        Assert.Equal(["24 sayfa", "36 sayfa", "4 sayfa"], vm.Groups.Select(g => g.Summary));
        Assert.DoesNotContain(vm.Groups, g => g.Title.Contains("Parti", StringComparison.OrdinalIgnoreCase));
        Assert.All(vm.Pages.Take(24), p => Assert.Same(vm.Groups[0], p.Group));

        // P007B: raf tek kesintisiz listedir; gruplar arka planda korunur, başlık satırı yoktur
        Assert.Empty(vm.ShelfRows.OfType<ShelfGroupRow>());
        Assert.Equal(vm.Pages.Count, vm.ShelfRows.OfType<ShelfPageRow>().Sum(r => r.Cells.Count));
        Assert.Equal(Enumerable.Range(1, vm.Pages.Count), vm.Pages.Select(p => p.Number));
        vm.Groups[1].ToggleCommand.Execute(null); // eski kapatma durumu rafı etkilemez
        Assert.Equal(vm.Pages.Count, vm.ShelfRows.OfType<ShelfPageRow>().Sum(r => r.Cells.Count));
        vm.Groups[1].ToggleCommand.Execute(null);
        vm.Dispose();
    }

    [AvaloniaTheory]
    [InlineData(ShelfThumbnailSize.Small, 4)]
    [InlineData(ShelfThumbnailSize.Medium, 3)]
    [InlineData(ShelfThumbnailSize.Large, 2)]
    public void Thumbnail_size_sets_the_shelf_columns(ShelfThumbnailSize size, int columns)
    {
        var vm = CreateWithPages(out var saved);
        vm.SetThumbnailSizeCommand.Execute(size);

        Assert.Equal(size, vm.ThumbnailSize);
        Assert.Equal(columns, vm.ShelfColumns);
        Assert.All(vm.ShelfRows.OfType<ShelfPageRow>(), r => Assert.True(r.Cells.Count <= columns));
        Assert.Equal(vm.ThumbWidth, vm.ShelfRows.OfType<ShelfPageRow>().First().Cells[0].ThumbWidth);
        if (size != ShelfThumbnailSize.Medium)
        {
            Assert.Equal(size, saved[^1].ThumbnailSize);
        }

        // Daha geniş raf daha çok sütun / a wider shelf gets more columns
        vm.SetShelfViewport(AppSettings.MaxPanelWidth);
        Assert.True(vm.ShelfColumns > columns);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Shelf_settings_survive_a_restart()
    {
        var vm = CreateWithPages(out var saved);
        vm.SetThumbnailSizeCommand.Execute(ShelfThumbnailSize.Small);
        vm.UpdateShelfWidth(380);
        vm.ToggleThumbnailPanelCommand.Execute(null);
        vm.Dispose();

        var (restarted, _) = TestHelpers.CreateViewModel(saved[^1]);
        Assert.Equal(ShelfThumbnailSize.Small, restarted.ThumbnailSize);
        Assert.Equal(380, restarted.ThumbnailPanelWidth);
        Assert.False(restarted.IsThumbnailPanelVisible);

        // Aşırı genişlikler sınırlanır / out-of-range widths are clamped
        restarted.UpdateShelfWidth(5000);
        Assert.Equal(AppSettings.MaxPanelWidth, restarted.ThumbnailPanelWidth);
    }

    [AvaloniaFact]
    public void Thumbnails_are_small_and_full_images_stay_on_disk()
    {
        var vm = CreateWithPages(out _, count: 4, groups: [4]);
        Assert.All(vm.Pages, p => Assert.True(p.Thumbnail!.PixelSize.Width <= PageItemViewModel.ThumbnailDecodeWidth));
        Assert.True(vm.PreviewImage!.PixelSize.Width <= MainWindowViewModel.PreviewMaxDecodeWidth);
        Assert.All(vm.Pages, p => Assert.True(File.Exists(p.ImagePath)));
        vm.Dispose();
    }

    // ------------------------------------------------------------ Seçim ve kapsam / selection and scope

    [AvaloniaFact]
    public void Click_ctrl_click_and_shift_click_select_pages()
    {
        var vm = CreateWithPages(out _);

        vm.ActivatePage(vm.Pages[4], toggle: false, extend: false);
        Assert.Equal(5, vm.CurrentPage!.Number);
        Assert.Empty(vm.SelectedPages);
        Assert.True(vm.Pages[4].IsCurrent);

        vm.ActivatePage(vm.Pages[6], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[8], toggle: true, extend: false);
        Assert.Equal([7, 9], vm.SelectedPages.Select(p => p.Number).Order());
        Assert.True(vm.Pages[6].IsSelected);
        Assert.Equal("2 sayfa seçili", vm.SelectedCountText);
        Assert.Equal("64 sayfa · 2 seçili", vm.QuickTitle);

        vm.ActivatePage(vm.Pages[8], toggle: true, extend: false);
        Assert.Equal([7], vm.SelectedPages.Select(p => p.Number));

        vm.ActivatePage(vm.Pages[10], toggle: false, extend: false);
        vm.ActivatePage(vm.Pages[13], toggle: false, extend: true);
        Assert.Equal([11, 12, 13, 14], vm.SelectedPages.Select(p => p.Number).Order());
        Assert.Equal(14, vm.CurrentPage!.Number);

        vm.EscapeCommand.Execute(null);
        Assert.Empty(vm.SelectedPages);
        Assert.All(vm.Pages, p => Assert.False(p.IsSelected));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Save_scope_defaults_to_all_pages_and_follows_the_selection()
    {
        var vm = CreateWithPages(out _);
        Assert.Equal(SaveScope.AllPages, vm.SaveScope);
        Assert.Equal("Tümü", vm.ScopeText);
        Assert.False(vm.SetSaveScopeCommand.CanExecute(SaveScope.SelectedPages));
        Assert.True(vm.SetSaveScopeCommand.CanExecute(SaveScope.SelectedGroup));

        vm.ActivatePage(vm.Pages[30], toggle: false, extend: false);
        vm.ActivatePage(vm.Pages[32], toggle: false, extend: true);
        Assert.True(vm.SetSaveScopeCommand.CanExecute(SaveScope.SelectedPages));
        vm.SetSaveScopeCommand.Execute(SaveScope.SelectedPages);
        Assert.Equal("Seçili (3)", vm.ScopeText);

        vm.SetSaveScopeCommand.Execute(SaveScope.SelectedGroup);
        Assert.Equal("Tarama 2", vm.ScopeText);
        Assert.Equal("Seçili tarama grubu (Tarama 2)", vm.ScopeGroupText);

        vm.SetSaveScopeCommand.Execute(SaveScope.SelectedPages);
        vm.ClearSelectionCommand.Execute(null);
        Assert.Equal(SaveScope.AllPages, vm.SaveScope);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Group_scope_needs_more_than_one_scan_group()
    {
        var vm = CreateWithPages(out _, count: 5, groups: [5]);
        Assert.False(vm.SetSaveScopeCommand.CanExecute(SaveScope.SelectedGroup));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Go_to_page_and_grid_navigation()
    {
        var vm = CreateWithPages(out _);
        vm.GoToPageText = "40";
        vm.GoToPageCommand.Execute(null);
        Assert.Equal(40, vm.CurrentPage!.Number);

        vm.GoToPageText = "999";
        vm.GoToPageCommand.Execute(null);
        Assert.Equal(40, vm.CurrentPage!.Number);
        Assert.Equal("40", vm.GoToPageText);

        vm.SetGridViewport(860);
        vm.ToggleGridCommand.Execute(null);
        Assert.True(vm.IsGridVisible);
        Assert.Equal(10, vm.GridRows[0].Columns);
        Assert.Equal(64, vm.GridRows.Sum(r => r.Cells.Count));

        vm.OpenFromGrid(vm.Pages[2], toggle: true, extend: false);
        Assert.True(vm.IsGridVisible); // Ctrl ile seçim ızgarayı kapatmaz / Ctrl-select keeps the grid open
        vm.OpenFromGrid(vm.Pages[2], toggle: false, extend: false);
        Assert.False(vm.IsGridVisible);
        Assert.Equal(3, vm.CurrentPage!.Number);
        vm.Dispose();
    }

    // ------------------------------------------------------------ Hazır olmayan işlevler / unfinished features

    [AvaloniaFact]
    public void Unfinished_engines_are_disabled_and_never_pretend_to_work()
    {
        var vm = CreateWithPages(out _);

        Assert.False(vm.SavePdfCommand.CanExecute(null));
        Assert.False(vm.PrimaryScanCommand.CanExecute(null));
        Assert.False(vm.StartScanCommand.CanExecute(null)); // tarayıcı hizmeti yok / no scanner service
        Assert.False(vm.ImportFilesCommand.CanExecute(null));
        Assert.False(vm.RefreshScannersCommand.CanExecute(null));
        foreach (var action in new[] { vm.SavePdfAction, vm.SaveImageAction, vm.PrintAction, vm.OcrAction,
                     vm.SplitOffAction, vm.SeparatorAction })
        {
            Assert.False(action.Command.CanExecute(null));
            Assert.Contains("aşamasında gelecek", action.ToolTip, StringComparison.Ordinal);
        }

        Assert.Contains("P004", vm.SavePdfAction.ToolTip, StringComparison.Ordinal);
        Assert.Contains("F8", vm.SavePdfAction.ToolTip, StringComparison.Ordinal);
        Assert.Equal("Bu sistemde tarama kullanılamıyor", vm.ScannerPillToolTip);
        Assert.Empty(vm.ScanPanel.Devices);
        vm.Dispose();
    }

    [Fact]
    public void Shortcut_table_is_complete_and_unique()
    {
        var gestures = AppShortcuts.Gestures;
        Assert.Equal(Enum.GetValues<ShortcutAction>().Length, gestures.Count);
        Assert.Equal(gestures.Count, gestures.Values.Select(g => g.ToString()).Distinct().Count());
        Assert.Equal("F2", AppShortcuts.Text(ShortcutAction.Scan));
        Assert.Equal("F6", AppShortcuts.ScanSettingsText);
        Assert.Equal("F7", AppShortcuts.ShelfText);
        Assert.Equal("F8", AppShortcuts.SavePdfText);
        Assert.Equal("F9", AppShortcuts.HomeText);
        Assert.Equal("Esc", AppShortcuts.Text(ShortcutAction.Cancel));
    }

    [AvaloniaFact]
    public void Workspace_shortcuts_are_inactive_on_the_welcome_screen_and_under_dialogs()
    {
        var vm = CreateWithPages(out _);
        Assert.True(vm.CommandFor(ShortcutAction.Shelf).CanExecute(null));
        Assert.True(vm.CommandFor(ShortcutAction.ScanSettings).CanExecute(null));
        Assert.True(vm.CommandFor(ShortcutAction.NextPage).CanExecute(null));

        vm.OpenSettingsCommand.Execute(null);
        Assert.False(vm.CommandFor(ShortcutAction.Shelf).CanExecute(null));
        Assert.False(vm.CommandFor(ShortcutAction.ScanSettings).CanExecute(null));
        Assert.False(vm.CommandFor(ShortcutAction.NextPage).CanExecute(null));
        Assert.False(vm.CommandFor(ShortcutAction.Home).CanExecute(null));
        Assert.True(vm.CommandFor(ShortcutAction.Cancel).CanExecute(null));
        vm.CloseDialogCommand.Execute(null);

        vm.GoHomeCommand.Execute(null);
        Assert.False(vm.CommandFor(ShortcutAction.Shelf).CanExecute(null));
        Assert.False(vm.CommandFor(ShortcutAction.ScanSettings).CanExecute(null));
        Assert.False(vm.CommandFor(ShortcutAction.Home).CanExecute(null));
        Assert.False(vm.CommandFor(ShortcutAction.SavePdf).CanExecute(null));
        Assert.True(vm.CommandFor(ShortcutAction.Scan).CanExecute(null)); // karşılamada F2 = yeni tarama
        vm.Dispose();
    }
}

/// <summary>
/// Görsel doğrulama (inceleme) modu: Debug derlemesinde yalnızca açık argümanla çalışır; Release derlemesinde
/// hiç bulunmaz. Normal açılışta demo belge asla yüklenmez.
/// Review mode: Debug-only and argument-gated; absent from Release builds. A normal start never loads demo pages.
/// </summary>
public class ReviewModeTests
{
    private const string ReviewModeTypeName = "BilgeScan.App.Review.ReviewMode";

#if DEBUG
    [Theory]
    [InlineData("")]
    [InlineData("belge.pdf")]
    [InlineData("--inceleme")]
    public void Normal_start_never_enters_review_mode(string args) =>
        Assert.Null(BilgeScan.App.Review.ReviewMode.TryParse(args.Split(' ', StringSplitOptions.RemoveEmptyEntries)));

    [Fact]
    public void Review_mode_reads_state_and_ready_file()
    {
        var mode = BilgeScan.App.Review.ReviewMode.TryParse(["--inceleme", "coklu", "--hazir", "x.txt"]);
        Assert.NotNull(mode);
        Assert.Equal("coklu", mode!.State);
        Assert.Equal("x.txt", mode.ReadyFile);
    }

    [AvaloniaTheory]
    [InlineData("bos", "karsilama=False;sayfa=0")]
    [InlineData("coklu", "karsilama=False;sayfa=64;secili=0")]
    [InlineData("secim", "karsilama=False;sayfa=64;secili=3")]
    [InlineData("izgara", "izgara=True")]
    [InlineData("ayarlar", "ayar=True")]
    [InlineData("raf-kapali", "raf=False")]
    [InlineData("karsilama", "karsilama=True;sayfa=64")]
    [InlineData("soru", "soru=True")]
    [InlineData("kaydetmeden-kapat", "kapat=True")]
    public void Review_states_reach_the_intended_screen(string state, string expected)
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel(showWelcome: true,
            settings: AppSettings.Default with { HasCompletedOnboarding = true });
        var report = BilgeScan.App.Review.ReviewMode.ApplyState(vm, state,
            state == "bos" ? [] : TestHelpers.CreateDemoPages(64));
        Assert.Contains(expected, report, StringComparison.Ordinal);
        Assert.Equal(state != "bos", vm.IsDemoContent);
        vm.Dispose();
    }

    /// <summary>Doğrulama ekranı, cihaz açıkken bile gerçek tarama başlatmaz / verification never starts a real scan.</summary>
    [AvaloniaTheory]
    [InlineData("tarayici-karsilama", "karsilama=True")]
    [InlineData("tarayici-calisma", "karsilama=False")]
    public async Task Real_discovery_review_states_never_start_a_scan(string state, string expected)
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeScannerService(new ScanDeviceInfo(ScanDriverKind.Wia, "wia-1", "Gerçek cihaz"));
        var (vm, _) = TestHelpers.CreateViewModel(showWelcome: true, scanner: fake,
            settings: AppSettings.Default with { HasCompletedOnboarding = true });
        var report = await BilgeScan.App.Review.ReviewMode.ApplyRealDiscoveryAsync(vm, state);
        Assert.Contains(expected, report, StringComparison.Ordinal);
        Assert.Contains("cihaz=1", report, StringComparison.Ordinal);
        Assert.Contains("tarama=False", report, StringComparison.Ordinal);
        Assert.Equal(0, fake.ScanCalls);
        vm.Dispose();
    }

    [Fact]
    public void Debug_build_contains_the_review_mode() =>
        Assert.NotNull(typeof(BilgeScan.App.App).Assembly.GetType(ReviewModeTypeName));
#else
    /// <summary>Üretim (Release) derlemesine inceleme/demo modu sızmaz / no review mode in Release.</summary>
    [Fact]
    public void Release_build_contains_no_review_mode() =>
        Assert.Null(typeof(BilgeScan.App.App).Assembly.GetType(ReviewModeTypeName));
#endif

    [AvaloniaFact]
    public void A_fresh_start_has_no_pages_and_no_demo_content()
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel(showWelcome: true);
        Assert.Empty(vm.Pages);
        Assert.False(vm.IsDemoContent);
        Assert.False(vm.HasPages);
    }
}
