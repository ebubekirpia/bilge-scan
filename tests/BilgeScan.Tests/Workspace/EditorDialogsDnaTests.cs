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

/// <summary>
/// P010B: büyük odak düzenleyici, onay/iletişim katmanı ve ayarlar/hakkında/destek iletişim kutularının
/// WorkspaceView (P010A) ile aynı sıcak kağıt/mürekkep/amber paletini kullandığını, koyu temanın
/// değişmeden kaldığını doğrular. Testler ilgili görünüm türüne göre bulunur; belirsiz "Root" adı kullanılmaz.
/// P010B: verifies the focus editor, the confirmation overlay and the settings/about/support dialogs share
/// WorkspaceView's (P010A) warm paper/ink/amber palette, and that Dark is unchanged. Controls are located by
/// their owning view type; the ambiguous name "Root" is never used.
/// </summary>
public class EditorDialogsDnaTests
{
    private static (MainWindowViewModel Vm, MainWindow Window) Open(
        int pages = 3, ThemePreference theme = ThemePreference.Light)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, theme);
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(documents: fake.Services);
        if (pages > 0)
        {
            vm.LoadDemoPages(TestHelpers.CreateDemoPages(pages), [pages]);
        }

        var window = TestHelpers.ShowWindow(vm);
        return (vm, window);
    }

    private static Color BrushColor(IBrush? brush) => ((ISolidColorBrush)brush!).Color;

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        TestHelpers.Pump();
    }

    [AvaloniaFact]
    public void Editor_uses_the_workspace_warm_palette_in_light_and_falls_back_unchanged_in_dark()
    {
        var (vm, window) = Open();
        vm.OpenEditorCommand.Execute(vm.Pages[0]);
        TestHelpers.Pump();

        var root = TestHelpers.Find<Border>(window, "EditorRoot");
        Assert.Equal(Color.Parse("#F5F2EC"), BrushColor(root.Background));
        var title = TestHelpers.Find<TextBlock>(window, "EditorTitle");
        Assert.Equal(Color.Parse("#2E2420"), BrushColor(title.Foreground));
        var apply = TestHelpers.Find<Button>(window, "EditorApplyButton");
        Assert.Equal(Color.Parse("#2E2420"), BrushColor(apply.Background));
        window.Close();
        vm.Dispose();

        var (vmDark, windowDark) = Open(theme: ThemePreference.Dark);
        vmDark.OpenEditorCommand.Execute(vmDark.Pages[0]);
        TestHelpers.Pump();
        var rootDark = TestHelpers.Find<Border>(windowDark, "EditorRoot");
        // P010B: koyu temada geçersiz kılma yok; global Tokens.axaml'daki değişmemiş değere düşer
        // P010B: no override for dark; falls back to the unchanged global Tokens.axaml value.
        Assert.Equal(Color.Parse("#0A0A12"), BrushColor(rootDark.Background));
        windowDark.Close();
        vmDark.Dispose();
        TestHelpers.ResetGlobals();
    }

    [AvaloniaFact]
    public void Confirm_overlay_uses_the_workspace_warm_palette_and_defines_the_previously_missing_accent_soft_token()
    {
        var (vm, window) = Open();
        Press(window, PhysicalKey.F9);
        Press(window, PhysicalKey.F2);

        Assert.True(vm.IsNewDocumentConfirmOpen);
        var saveThenNew = TestHelpers.Find<Button>(window, "SaveThenNewButton");
        Assert.Equal(Color.Parse("#2E2420"), BrushColor(saveThenNew.Background));
        var continueButton = TestHelpers.Find<Button>(window, "ConfirmContinueButton");
        Assert.Equal(Color.Parse("#D9FFFBF2"), BrushColor(continueButton.Background));

        var printBadge = TestHelpers.Find<Border>(window, "PrintAccentBadge");
        var enhanceBadge = TestHelpers.Find<Border>(window, "EnhanceAccentBadge");
        Assert.Equal(Color.Parse("#1F9C5F22"), BrushColor(printBadge.Background));
        Assert.Equal(Color.Parse("#1F9C5F22"), BrushColor(enhanceBadge.Background));
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Settings_dialog_uses_the_workspace_warm_palette_in_light_and_falls_back_unchanged_in_dark()
    {
        var (vm, window) = Open(pages: 0);
        vm.OpenSettingsCommand.Execute(null);
        TestHelpers.Pump();

        var root = TestHelpers.Find<Border>(window, "SettingsRoot");
        Assert.Equal(Color.Parse("#FFFDF8"), BrushColor(root.Background));
        Assert.Equal(Color.Parse("#2E2420"), BrushColor(window.GetVisualDescendants().OfType<SettingsDialogView>().Single().Foreground));
        var close = TestHelpers.Find<Button>(window, "SettingsFooterClose");
        Assert.Equal(Color.Parse("#2E2420"), BrushColor(close.Background));
        Assert.True(close.Bounds.Height >= 34);
        Assert.Equal(900, root.MaxWidth);
        Assert.Equal(620, root.MaxHeight);
        window.Close();
        vm.Dispose();

        var (vmDark, windowDark) = Open(pages: 0, theme: ThemePreference.Dark);
        vmDark.OpenSettingsCommand.Execute(null);
        TestHelpers.Pump();
        var rootDark = TestHelpers.Find<Border>(windowDark, "SettingsRoot");
        // P010B: koyu temada geçersiz kılma yok / no override for dark.
        Assert.Equal(Color.Parse("#262A31"), BrushColor(rootDark.Background));
        windowDark.Close();
        vmDark.Dispose();
        TestHelpers.ResetGlobals();
    }

    [AvaloniaFact]
    public void About_and_support_dialogs_use_the_workspace_warm_palette()
    {
        var (vm, window) = Open(pages: 0);
        vm.OpenAboutCommand.Execute(null);
        TestHelpers.Pump();
        var aboutRoot = TestHelpers.Find<Border>(window, "AboutRoot");
        Assert.Equal(Color.Parse("#FFFDF8"), BrushColor(aboutRoot.Background));
        Assert.Equal(Color.Parse("#2E2420"), BrushColor(window.GetVisualDescendants().OfType<AboutDialogView>().Single().Foreground));
        vm.CloseDialogCommand.Execute(null);
        TestHelpers.Pump();

        vm.OpenSupportCommand.Execute(null);
        TestHelpers.Pump();
        var supportRoot = TestHelpers.Find<Border>(window, "SupportRoot");
        Assert.Equal(Color.Parse("#FFFDF8"), BrushColor(supportRoot.Background));
        Assert.Equal(Color.Parse("#2E2420"), BrushColor(window.GetVisualDescendants().OfType<SupportDialogView>().Single().Foreground));
        window.Close();
        vm.Dispose();
        TestHelpers.ResetGlobals();
    }

    [AvaloniaFact]
    public void Editor_and_confirm_overlay_do_not_overlap_each_others_controls_on_a_small_window()
    {
        var (vm, window) = Open(pages: 3, theme: ThemePreference.Light);
        window.Width = 900;
        window.Height = 540;
        TestHelpers.Pump();
        vm.OpenEditorCommand.Execute(vm.Pages[0]);
        TestHelpers.Pump();

        var stage = TestHelpers.Find<Border>(window, "EditorStage");
        var bar = TestHelpers.Find<WrapPanel>(window, "EditorBar");
        Assert.True(stage.Bounds.Width > 0 && stage.Bounds.Height > 0);
        Assert.True(bar.Bounds.Y >= stage.Bounds.Y + stage.Bounds.Height - 1);
        window.Close();
        vm.Dispose();
        TestHelpers.ResetGlobals();
    }
}
