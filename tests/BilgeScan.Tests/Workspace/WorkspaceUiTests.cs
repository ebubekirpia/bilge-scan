using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using BilgeScan.App.Localization;
using BilgeScan.App.ViewModels;
using BilgeScan.App.Views;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Workspace;

/// <summary>Stüdyo Çalışma Alanı'nın gerçek pencerede testleri / studio workspace tests in a real window.</summary>
public class WorkspaceUiTests
{
    private static readonly int[] _groups = [24, 36, 4];

    private static (MainWindowViewModel Vm, MainWindow Window, List<AppSettings> Saved) Open(
        int pages = 64, double width = 1440, double height = 860, ThemePreference theme = ThemePreference.Light)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, theme);
        var (vm, saved) = TestHelpers.CreateViewModel();
        if (pages > 0)
        {
            vm.LoadDemoPages(TestHelpers.CreateDemoPages(pages), pages == 64 ? _groups : [pages]);
        }

        var window = TestHelpers.ShowWindow(vm, width, height);
        return (vm, window, saved);
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        TestHelpers.Pump();
    }

    private static Button Cell(Window window, int number) =>
        TestHelpers.Find<ItemsControl>(window, "ShelfList").GetVisualDescendants().OfType<Button>()
            .Single(b => b.Classes.Contains("thumbCell") && b.DataContext is ShelfCell c && c.Page.Number == number);

    [AvaloniaFact]
    public void F9_and_the_owl_return_home_and_continue_brings_the_document_back()
    {
        var (vm, window, _) = Open();
        vm.ActivatePage(vm.Pages[23], toggle: false, extend: false);
        TestHelpers.Pump();

        Press(window, PhysicalKey.F9);
        Assert.True(vm.IsWelcomeVisible);
        var row = TestHelpers.Find<Border>(window, "ContinueRow");
        Assert.True(row.IsEffectivelyVisible);
        Assert.Contains("Adsız belge · 64 sayfa · kaydedilmedi", TestHelpers.VisibleTexts(window));

        TestHelpers.Click(TestHelpers.Find<Button>(window, "ContinueButton"));
        Assert.False(vm.IsWelcomeVisible);
        Assert.Equal(24, vm.CurrentPage!.Number);
        Assert.Equal(64, vm.Pages.Count);

        TestHelpers.Click(TestHelpers.Find<Button>(window, "BrandButton"));
        Assert.True(vm.IsWelcomeVisible);
        Assert.Equal(64, vm.Pages.Count);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Welcome_shows_no_continue_row_without_a_document()
    {
        var (vm, window, _) = Open(pages: 0);
        Press(window, PhysicalKey.F9);
        Assert.True(vm.IsWelcomeVisible);
        Assert.False(TestHelpers.Find<Border>(window, "ContinueRow").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void F2_on_welcome_with_unsaved_pages_shows_the_question_and_discard_needs_two_clicks()
    {
        var (vm, window, _) = Open(pages: 3);
        Press(window, PhysicalKey.F9);
        Press(window, PhysicalKey.F2);

        Assert.True(vm.IsNewDocumentConfirmOpen);
        Assert.True(TestHelpers.Find<Border>(window, "NewDocumentCard").IsEffectivelyVisible);
        Assert.False(TestHelpers.Find<Button>(window, "SaveThenNewButton").IsEffectivelyEnabled);
        Assert.Contains("Kaydedilmemiş belge var", TestHelpers.VisibleTexts(window));

        // F-tuşları soru açıkken çalışmaz / F-keys do nothing while the question is open
        Press(window, PhysicalKey.F2);
        Press(window, PhysicalKey.F7);
        Assert.True(vm.IsNewDocumentConfirmOpen);
        Assert.Equal(3, vm.Pages.Count);

        TestHelpers.Click(TestHelpers.Find<Button>(window, "DiscardButton"));
        Assert.True(TestHelpers.Find<Border>(window, "DiscardCard").IsEffectivelyVisible);
        Assert.Equal(3, vm.Pages.Count);

        Press(window, PhysicalKey.Escape); // ikinci adımdan geri / back from step two
        Assert.True(vm.IsNewDocumentConfirmOpen);
        Assert.Equal(3, vm.Pages.Count);

        TestHelpers.Click(TestHelpers.Find<Button>(window, "DiscardButton"));
        TestHelpers.Click(TestHelpers.Find<Button>(window, "DiscardConfirmButton"));
        Assert.Empty(vm.Pages);
        Assert.False(vm.IsWelcomeVisible);
        Assert.True(TestHelpers.Find<Control>(window, "EmptyState").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void F7_toggles_the_shelf_and_the_choice_is_saved()
    {
        var (vm, window, saved) = Open(pages: 3);
        var shelf = TestHelpers.Find<Control>(window, "Shelf");
        Assert.True(shelf.IsEffectivelyVisible);

        Press(window, PhysicalKey.F7);
        Assert.False(shelf.IsVisible);
        Assert.False(saved[^1].IsThumbnailPanelVisible);

        TestHelpers.Click(TestHelpers.Find<Button>(window, "ShelfToggleButton"));
        Assert.True(shelf.IsVisible);
        Assert.True(saved[^1].IsThumbnailPanelVisible);

        TestHelpers.Click(TestHelpers.Find<Button>(window, "ShelfCloseButton"));
        Assert.False(shelf.IsVisible);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void F6_opens_the_scan_settings_card_and_Esc_closes_layers_in_order()
    {
        var (vm, window, _) = Open();
        var card = TestHelpers.Find<Border>(window, "ScanSettingsCard");
        vm.ActivatePage(vm.Pages[1], toggle: true, extend: false);
        TestHelpers.Pump();

        Press(window, PhysicalKey.F6);
        Assert.True(card.IsEffectivelyVisible);
        Assert.Contains("Tarama ayarları", TestHelpers.VisibleTexts(card));
        Press(window, PhysicalKey.F6);
        Assert.False(card.IsVisible);

        Press(window, PhysicalKey.F6);
        TestHelpers.Click(TestHelpers.Find<Button>(window, "GridButton"));
        Assert.True(vm.IsGridVisible);

        Press(window, PhysicalKey.Escape);
        Assert.False(vm.IsScanSettingsOpen);
        Assert.True(vm.IsGridVisible);
        Press(window, PhysicalKey.Escape);
        Assert.False(vm.IsGridVisible);
        Assert.True(vm.HasSelection);
        Press(window, PhysicalKey.Escape);
        Assert.False(vm.HasSelection);
        Assert.Equal(64, vm.Pages.Count); // Esc hiçbir zaman sayfa silmez / Esc never deletes
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void F8_and_F2_do_nothing_in_the_workspace_until_their_engines_exist()
    {
        var (vm, window, _) = Open(pages: 3);
        Press(window, PhysicalKey.F8);
        Press(window, PhysicalKey.F2);
        Assert.True(vm.IsDocumentDirty);
        Assert.Equal(3, vm.Pages.Count);
        Assert.False(vm.IsWelcomeVisible);
        Assert.False(vm.IsAnyDialogOpen);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void PageDown_and_PageUp_move_between_pages()
    {
        var (vm, window, _) = Open(pages: 3);
        Press(window, PhysicalKey.PageDown);
        Assert.Equal(2, vm.CurrentPage!.Number);
        Press(window, PhysicalKey.PageDown);
        Press(window, PhysicalKey.PageDown);
        Assert.Equal(3, vm.CurrentPage!.Number);
        Press(window, PhysicalKey.PageUp);
        Assert.Equal(2, vm.CurrentPage!.Number);
        Assert.Equal("2", TestHelpers.Find<TextBlock>(window, "PageNumberText").Text);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Mouse_click_ctrl_and_shift_select_thumbnails_and_show_the_selection_tools()
    {
        var (vm, window, _) = Open();
        var bar = TestHelpers.Find<Border>(window, "SelectionBar");
        Assert.False(bar.IsEffectivelyVisible);

        TestHelpers.Click(Cell(window, 2));
        Assert.Equal(2, vm.CurrentPage!.Number);
        Assert.Empty(vm.SelectedPages);

        TestHelpers.Click(Cell(window, 4), RawInputModifiers.Control);
        TestHelpers.Click(Cell(window, 6), RawInputModifiers.Shift);
        Assert.Equal([4, 5, 6], vm.SelectedPages.Select(p => p.Number).Order());
        Assert.True(bar.IsEffectivelyVisible);
        Assert.Equal("3 sayfa seçili", TestHelpers.Find<TextBlock>(window, "SelectionCountText").Text);
        Assert.Contains("chosen", Cell(window, 5).Classes);

        // P003: döndürme ve silme gerçek; "Ayrı belge" ve "Ayraç" P004'e kadar devre dışı
        // P003: rotate and delete are real; split-off and separator stay disabled until P004
        foreach (var name in new[] { "RotateLeftButton", "RotateRightButton", "DeleteButton" })
        {
            Assert.True(TestHelpers.Find<Button>(window, name).IsEffectivelyEnabled, name);
        }

        var tools = bar.GetVisualDescendants().OfType<Button>()
            .Where(b => b.Classes.Contains("ws") && !b.Classes.Contains("small") && b.Name is null).ToList();
        Assert.Equal(2, tools.Count);
        Assert.All(tools, b => Assert.False(b.IsEffectivelyEnabled));
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Shelf_list_is_virtualised()
    {
        var (vm, window, _) = Open(height: 700);
        var list = TestHelpers.Find<ItemsControl>(window, "ShelfList");
        var panel = list.ItemsPanelRoot!;
        Assert.True(panel is VirtualizingStackPanel, panel.GetType().FullName);
        var scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        var realized = list.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("thumbCell"));
        Assert.True(realized < vm.Pages.Count, $"realized={realized} rows={panel.Children.Count} viewport={scroll.Viewport} extent={scroll.Extent} listH={list.Bounds.Height}");
        Assert.InRange(realized, 1, vm.Pages.Count - 1);
        Assert.Equal(64, vm.Pages.Count);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void The_shelf_is_one_continuous_list_without_group_headers()
    {
        var (vm, window, _) = Open(pages: 6);
        var list = TestHelpers.Find<ItemsControl>(window, "ShelfList");
        Assert.DoesNotContain(list.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("groupHeader"));
        Assert.Equal(6, list.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("thumbCell")));
        Assert.Equal(Enumerable.Range(1, 6), vm.Pages.Select(p => p.Number));
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Quick_bar_shows_counts_unsaved_state_and_default_scope()
    {
        var (vm, window, _) = Open();
        Assert.True(TestHelpers.Find<Border>(window, "QuickBar").IsEffectivelyVisible);
        Assert.Equal("64 sayfa", TestHelpers.Find<TextBlock>(window, "QuickTitleText").Text);
        Assert.Equal("Kaydedilmedi", TestHelpers.Find<TextBlock>(window, "QuickStateText").Text);
        Assert.Equal("Tümü", TestHelpers.Find<TextBlock>(window, "ScopeText").Text);
        Assert.Equal("64 sayfa · kaydedilmedi", TestHelpers.Find<TextBlock>(window, "DocumentSubtitleText").Text);
        Assert.True(TestHelpers.Find<Button>(window, "ScopeButton").IsEffectivelyEnabled);
        Assert.False(TestHelpers.Find<Button>(window, "SavePdfButton").IsEffectivelyEnabled);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Every_icon_button_has_a_tooltip_and_an_accessible_name()
    {
        var (vm, window, _) = Open();
        vm.ActivatePage(vm.Pages[1], toggle: true, extend: false);
        vm.ToggleScanSettingsCommand.Execute(null);
        TestHelpers.Pump();
        var workspace = window.GetVisualDescendants().OfType<WorkspaceView>().Single();

        var iconButtons = workspace.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.GetType() == typeof(Button) && b.TemplatedParent is null
                        && !b.Classes.Contains("thumbCell")
                        && !b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible))
            .ToList();
        Assert.NotEmpty(iconButtons);
        Assert.All(iconButtons, b =>
        {
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(b)), b.Name);
            Assert.False(string.IsNullOrWhiteSpace(ToolTip.GetTip(b) as string), b.Name);
        });
        Assert.All(workspace.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("thumbCell")),
            b => Assert.StartsWith("Sayfa ", AutomationProperties.GetName(b), StringComparison.Ordinal));
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Language_and_theme_switch_update_the_workspace_live()
    {
        var (vm, window, _) = Open(pages: 4);
        var root = window.GetVisualDescendants().OfType<WorkspaceView>().Single().FindControl<Panel>("Root")!;
        var light = ((ISolidColorBrush)root.Background!).Color;

        Localizer.Instance.Apply(LanguagePreference.English);
        TestHelpers.Pump();
        var texts = TestHelpers.VisibleTexts(window).ToList();
        Assert.Contains("Shelf", texts);
        Assert.Contains("4 pages", texts);
        Assert.Contains("Save as PDF", texts);
        Assert.Contains("Scan pages", texts);
        Assert.Contains("Add files", texts);
        Assert.Contains("Smart: Off", texts);
        Assert.Contains("Autosave: Off", texts);
        Assert.Contains("DEMO DATA — not a real scan", texts);
        Assert.DoesNotContain("Belge rafı", texts);

        vm.SelectedThemeOption = vm.ThemeOptions.Single(o => (ThemePreference)o.Value == ThemePreference.Dark);
        TestHelpers.Pump();
        Assert.NotEqual(light, ((ISolidColorBrush)root.Background!).Color);

        window.Close();
        vm.Dispose();
        TestHelpers.ResetGlobals();
    }

    [AvaloniaFact]
    public void Resizing_the_shelf_is_limited_and_saved()
    {
        var (vm, window, saved) = Open(pages: 3);
        var grid = TestHelpers.Find<Grid>(window, "MainGrid");
        var column = grid.ColumnDefinitions[2];
        Assert.Equal(AppSettings.MinPanelWidth, column.MinWidth);
        Assert.True(double.IsPositiveInfinity(column.MaxWidth)); // P007B: oran tabanlı, üst sınır pencere payıyla

        var preview = grid.ColumnDefinitions[0];
        column.Width = new GridLength(0.7, GridUnitType.Star);
        preview.Width = new GridLength(0.3, GridUnitType.Star);
        TestHelpers.Pump();
        window.Close(); // kapanırken son oran kaydedilir / the ratio is saved on close
        Assert.Equal(0.7, saved[^1].ThumbnailPanelRatio, 2);
        vm.Dispose();
    }

    // P010A-R1: exercise the actual pointer hit-test and drag, not direct column assignment.
    [AvaloniaTheory]
    [InlineData(1440)]
    [InlineData(960)]
    public void Shelf_splitter_mouse_drag_changes_width_in_both_directions_and_persists(double width)
    {
        var (vm, window, saved) = Open(pages: 3, width: width);
        try
        {
            var grid = TestHelpers.Find<Grid>(window, "MainGrid");
            var splitter = TestHelpers.Find<GridSplitter>(window, "ShelfSplitter");
            double ShelfWidth() => grid.ColumnDefinitions[2].ActualWidth;
            void Drag(double dx)
            {
                var from = Avalonia.VisualExtensions.TranslatePoint(splitter, new Avalonia.Point(splitter.Bounds.Width / 2, splitter.Bounds.Height / 2), window)!.Value;
                window.MouseMove(from);
                TestHelpers.Pump();
                window.MouseDown(from, MouseButton.Left);
                TestHelpers.Pump();
                window.MouseMove(new Avalonia.Point(from.X + dx / 2, from.Y), RawInputModifiers.LeftMouseButton);
                TestHelpers.Pump();
                var to = new Avalonia.Point(from.X + dx, from.Y);
                window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                TestHelpers.Pump();
                window.MouseUp(to, MouseButton.Left);
                TestHelpers.Pump();
            }

            var initial = ShelfWidth();
            Drag(80);
            var smaller = ShelfWidth();
            Assert.True(smaller < initial - 40, $"Shelf must shrink on rightward drag: {initial} -> {smaller}");
            Assert.Equal(smaller / (grid.ColumnDefinitions[0].ActualWidth + smaller), vm.ThumbnailPanelRatio, 2);
            Drag(-120);
            var larger = ShelfWidth();
            Assert.True(larger > smaller + 40, $"Shelf must grow on leftward drag: {smaller} -> {larger}");
            var ratio = vm.ThumbnailPanelRatio;
            Assert.Equal(larger / (grid.ColumnDefinitions[0].ActualWidth + larger), ratio, 2);
            Assert.Equal(ratio, saved[^1].ThumbnailPanelRatio, 2);
            vm.ToggleThumbnailPanelCommand.Execute(null);
            TestHelpers.Pump();
            Assert.False(splitter.IsEffectivelyVisible);
            vm.ToggleThumbnailPanelCommand.Execute(null);
            TestHelpers.Pump();
            Assert.True(splitter.IsEffectivelyVisible);
            Assert.Equal(ratio, ShelfWidth() / (grid.ColumnDefinitions[0].ActualWidth + ShelfWidth()), 2);
        }
        finally
        {
            window.Close();
            vm.Dispose();
        }
    }

    // ---------------------------------------------------------------- P010A: sıcak DNA / warm DNA

    [AvaloniaFact]
    public void Brand_uses_the_welcome_owl_cutout_and_Fraunces_wordmark()
    {
        var (vm, window, _) = Open(pages: 0);
        var owl = TestHelpers.Find<Image>(window, "BrandOwlImage");
        Assert.NotNull(owl.Source);
        var wordmark = TestHelpers.Find<TextBlock>(window, "BrandWordmarkText");
        var face = new Typeface(wordmark.FontFamily, FontStyle.Normal, FontWeight.Bold).GlyphTypeface;
        Assert.Contains("Fraunces", face.FamilyName, StringComparison.Ordinal);
        Assert.Equal("Bilge Scan", wordmark.Text);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Light_theme_uses_the_workspace_only_warm_palette_and_dark_falls_back_unchanged()
    {
        var (vm, window, _) = Open(pages: 0, theme: ThemePreference.Light);
        var root = window.GetVisualDescendants().OfType<WorkspaceView>().Single().FindControl<Panel>("Root")!;
        Assert.Equal(Color.Parse("#F5F2EC"), ((ISolidColorBrush)root.Background!).Color);
        var scan = TestHelpers.Find<Button>(window, "ScanButton");
        Assert.Equal(Color.Parse("#946022"), ((ISolidColorBrush)scan.Background!).Color);
        window.Close();
        vm.Dispose();

        var (vmDark, windowDark, _) = Open(pages: 0, theme: ThemePreference.Dark);
        var rootDark = windowDark.GetVisualDescendants().OfType<WorkspaceView>().Single().FindControl<Panel>("Root")!;
        // P010A: koyu temada geçersiz kılma yok; global Tokens.axaml'daki değişmemiş değere düşer
        // P010A: no override for dark; falls back to the unchanged global Tokens.axaml value.
        Assert.Equal(Color.Parse("#0A0A12"), ((ISolidColorBrush)rootDark.Background!).Color);
        windowDark.Close();
        vmDark.Dispose();
        TestHelpers.ResetGlobals();
    }

    [AvaloniaTheory]
    [InlineData(1440, false, false)]
    [InlineData(1300, true, false)]
    [InlineData(1000, true, true)]
    public void Compact_and_narrow_classes_apply_at_the_documented_width_thresholds(double width, bool compact, bool narrow)
    {
        var (vm, window, _) = Open(pages: 3, width: width);
        var root = window.GetVisualDescendants().OfType<WorkspaceView>().Single().FindControl<Panel>("Root")!;
        var workspace = window.GetVisualDescendants().OfType<WorkspaceView>().Single();
        Assert.Equal(compact, workspace.Classes.Contains("compact"));
        Assert.Equal(narrow, workspace.Classes.Contains("narrow"));
        window.Close();
        vm.Dispose();
    }
}
