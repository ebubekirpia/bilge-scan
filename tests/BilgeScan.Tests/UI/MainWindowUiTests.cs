using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using BilgeScan.App.Localization;
using BilgeScan.App.Views;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.UI;

/// <summary>
/// Gerçek pencere ile görünmez (headless) arayüz testleri.
/// Headless UI tests against the real main window.
/// </summary>
public class MainWindowUiTests
{
    // P001R1: araç çubuğu / sol panel / sağ panel / durum çubuğu düzeni Stüdyo Çalışma Alanı ile değişti
    // (üst çubuk, önizleme, belge rafı, tarama çubuğu, hızlı işlem çubuğu). Testler aynı amaçla yeni bölgeleri doğrular.
    // P001R1: the old layout was replaced by the studio workspace; tests check the new regions with the same intent.
    [AvaloniaFact]
    public void Main_window_opens_with_all_regions()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel();
        var window = TestHelpers.ShowWindow(vm);

        Assert.True(window.IsVisible);
        var workspace = window.GetVisualDescendants().OfType<WorkspaceView>().Single();
        Assert.True(workspace.IsEffectivelyVisible);
        foreach (var name in new[] { "TopBar", "PreviewArea", "Shelf", "ScanDock", "EmptyState", "ShelfEmpty" })
        {
            Assert.True(TestHelpers.Find<Control>(workspace, name).IsEffectivelyVisible, name);
        }

        // Sayfa yokken hızlı işlem çubuğu ve gezinme hapı gizlidir / no pages: quick bar and nav pill hidden
        Assert.False(TestHelpers.Find<Control>(workspace, "QuickBar").IsEffectivelyVisible);
        Assert.False(TestHelpers.Find<Control>(workspace, "NavPill").IsEffectivelyVisible);

        var texts = TestHelpers.VisibleTexts(window).ToList();
        Assert.Contains("Tarayıcı bulunamadı", texts); // tarayıcı hizmeti yok / no scanner service in this test
        Assert.Contains("Raf boş", texts);
        Assert.Contains("Belge rafı", texts);
        Assert.Contains("Tara", texts);
        Assert.Contains("Adsız belge", texts);
        Assert.Contains("henüz sayfa yok", texts);
        window.Close();
    }

    [AvaloniaFact]
    public void Language_switch_updates_xaml_texts_live()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel();
        var window = TestHelpers.ShowWindow(vm);
        Assert.Contains("Tarayıcı bulunamadı", TestHelpers.VisibleTexts(window));

        Localizer.Instance.Apply(LanguagePreference.English);
        TestHelpers.Pump();

        var english = TestHelpers.VisibleTexts(window).ToList();
        Assert.Contains("No scanner found", english);
        Assert.Contains("Shelf", english);
        Assert.Contains("Scan", english); // tarama düğmesi / scan button
        Assert.Contains("Untitled document", english);
        Assert.DoesNotContain("Tarayıcı bulunamadı", english);
        Assert.Equal("Bilge Scan", window.Title);

        Localizer.Instance.Apply(LanguagePreference.Turkish);
        TestHelpers.Pump();
        Assert.Contains("Tarayıcı bulunamadı", TestHelpers.VisibleTexts(window));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(ThemePreference.Light, "#FFF3F5F8")]
    [InlineData(ThemePreference.Dark, "#FF17191E")]
    public void Theme_switch_applies_theme_tokens(ThemePreference theme, string expectedBackground)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, ThemePreference.Light);
        var (vm, saved) = TestHelpers.CreateViewModel();
        var window = TestHelpers.ShowWindow(vm);

        vm.SelectedThemeOption = vm.ThemeOptions.Single(o => (ThemePreference)o.Value == theme);
        TestHelpers.Pump();

        var expectedVariant = theme == ThemePreference.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        Assert.Equal(expectedVariant, window.ActualThemeVariant);
        var background = Assert.IsType<SolidColorBrush>(window.Background, exactMatch: false);
        Assert.Equal(Color.Parse(expectedBackground), background.Color);
        Assert.Equal(theme, saved[^1].Theme);
        window.Close();
        TestHelpers.ResetGlobals();
    }

    [AvaloniaFact]
    public void System_theme_option_follows_the_platform()
    {
        TestHelpers.ResetGlobals(theme: ThemePreference.Dark);
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { Theme = ThemePreference.Dark });
        vm.SelectedThemeOption = vm.ThemeOptions.Single(o => (ThemePreference)o.Value == ThemePreference.System);
        Assert.Equal(ThemeVariant.Default, Application.Current!.RequestedThemeVariant);
        TestHelpers.ResetGlobals();
    }

    [AvaloniaFact]
    public void Hiding_the_shelf_collapses_its_column_and_gives_space_to_preview()
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel();
        var window = TestHelpers.ShowWindow(vm);
        var preview = TestHelpers.Find<Control>(window, "PreviewArea");
        var widthBefore = preview.Bounds.Width;

        vm.ToggleThumbnailPanelCommand.Execute(null);
        TestHelpers.Pump();

        var grid = TestHelpers.Find<Grid>(window, "MainGrid");
        Assert.Equal(0, grid.ColumnDefinitions[2].ActualWidth);
        Assert.False(TestHelpers.Find<Control>(window, "Shelf").IsVisible);
        Assert.True(preview.Bounds.Width > widthBefore + 250);

        vm.ToggleThumbnailPanelCommand.Execute(null);
        TestHelpers.Pump();
        var shelfWidth = grid.ColumnDefinitions[2].ActualWidth;
        var share = shelfWidth / (grid.ColumnDefinitions[0].ActualWidth + shelfWidth);
        Assert.Equal(vm.ThumbnailPanelRatio, share, 2); // varsayılan %60 / %40
        Assert.Equal(0.6, share, 2);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(LanguagePreference.Turkish)]
    [InlineData(LanguagePreference.English)]
    public void Layout_fits_1366x768_without_clipping(LanguagePreference language)
    {
        TestHelpers.ResetGlobals(language);
        var (vm, _) = TestHelpers.CreateViewModel();
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(3));

        // 1366×768 ekranda büyütülmüş pencerenin istemci alanı (görev çubuğu ve başlık çubuğu hariç)
        // Client area of a maximised window on a 1366×768 screen (minus taskbar and title bar)
        var window = TestHelpers.ShowWindow(vm, 1366, 697);
        var workspace = window.GetVisualDescendants().OfType<WorkspaceView>().Single();
        Assert.Contains("compact", workspace.Classes);

        // Alt bant (tarama çubuğu + hızlı işlem çubuğu) pencereye sığar / the bottom band fits
        var band = TestHelpers.Find<WrapPanel>(window, "BottomBand");
        Assert.True(band.DesiredSize.Width <= window.Bounds.Width,
            $"Alt bant sığmıyor / bottom band clipped: {band.DesiredSize.Width} > {window.Bounds.Width}");
        foreach (var name in new[] { "ScanButton", "SavePdfButton", "PrintButton", "DocumentToolsButton", "ImageToolsButton", "OcrToolsButton", "PdfToolsButton", "WorkspaceImportButton", "ShelfToggleButton" })
        {
            var button = TestHelpers.Find<Button>(window, name);
            var topLeft = button.TranslatePoint(default, window)!.Value;
            Assert.True(topLeft.X >= 0 && topLeft.X + button.Bounds.Width <= window.Bounds.Width
                                      && topLeft.Y + button.Bounds.Height <= window.Bounds.Height, name);
        }

        foreach (var text in band.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible))
        {
            Assert.True(text.TextLayout.TextLines.Count == 1, $"Etiket tek satır olmalı: {text.Text}");
        }

        // Çubuklar belgeyi örtmez: önizleme, üst çubuk ile alt bant arasındadır
        // Bars never cover the document: the preview sits between the top bar and the bottom band
        var preview = TestHelpers.Find<Control>(window, "PreviewArea");
        var previewBottom = preview.TranslatePoint(new Point(0, preview.Bounds.Height), window)!.Value.Y;
        var bandTop = band.TranslatePoint(default, window)!.Value.Y;
        Assert.True(previewBottom <= bandTop + 0.5, $"{previewBottom} > {bandTop}");
        Assert.True(preview.Bounds.Width >= 500, $"Önizleme alanı çok dar: {preview.Bounds.Width}"); // P007B: varsayılan %60 raf / %40 önizleme
        window.Close();
        vm.Dispose();
        TestHelpers.ResetGlobals();
    }

    [AvaloniaFact]
    public void Disabled_workspace_buttons_show_tooltips()
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel();
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(2));
        var window = TestHelpers.ShowWindow(vm);

        foreach (var name in new[] { "ScanButton", "SavePdfButton", "SaveImageButton", "PrintButton", "ScannerPill" })
        {
            var button = name == "SaveImageButton" ? (Control)TestHelpers.Find<SplitButton>(window, name) : TestHelpers.Find<Button>(window, name);
            Assert.False(button.IsEffectivelyEnabled, name);
            Assert.True(ToolTip.GetShowOnDisabled(button), name);
            var expected = name is "ScanButton" or "ScannerPill" ? "Bu sistemde tarama kullanılamıyor" : "aşamasında gelecek";
            Assert.Contains(expected, ToolTip.GetTip(button) as string ?? string.Empty, StringComparison.Ordinal);
        }

        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Support_dialog_shows_message_without_any_payment_link()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel();
        var window = TestHelpers.ShowWindow(vm);

        vm.OpenSupportCommand.Execute(null);
        TestHelpers.Pump();

        var dialog = window.GetVisualDescendants().OfType<SupportDialogView>().Single();
        var texts = TestHelpers.VisibleTexts(dialog).ToList();
        Assert.Contains(texts, t => t.StartsWith("Bilge Scan tamamen ücretsiz, reklamsız", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, t => t.Contains("http", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(dialog.GetVisualDescendants().OfType<HyperlinkButton>());
        window.Close();
    }

    [AvaloniaFact]
    public void Demo_content_is_labelled_in_the_preview()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel();
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(2));
        var window = TestHelpers.ShowWindow(vm);

        Assert.Contains("DEMO VERİ — gerçek tarama değil", TestHelpers.VisibleTexts(window));
        window.Close();
        vm.Dispose();
    }
}
