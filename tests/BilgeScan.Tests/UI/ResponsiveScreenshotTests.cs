using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using Avalonia.VisualTree;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.UI;

/// <summary>P007B duyarlı düzen: Windows ölçekleri 100/125/150/200% için mantıksal pencere boyutları (1920x1080 ekranda).</summary>
public class ResponsiveScreenshotTests
{
    public static IEnumerable<object[]> Sizes() =>
    [
        [1920, 1000, "100"], [1536, 800, "125"], [1280, 680, "150"], [960, 520, "200"], [800, 480, "min"],
    ];

    private static void Save(Avalonia.Controls.Window window, string name)
    {
        TestHelpers.Pump();
        TestHelpers.Pump();
        using var frame = window.CaptureRenderedFrame();
        var dir = Environment.GetEnvironmentVariable("BILGESCAN_SCREENSHOT_DIR");
        dir = string.IsNullOrWhiteSpace(dir) ? Path.Combine(AppContext.BaseDirectory, "screenshots") : dir;
        Directory.CreateDirectory(dir);
        frame!.Save(Path.Combine(dir, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Sizes))]
    public async Task Capture_every_screen(int width, int height, string scale)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, ThemePreference.Light);
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true, DisplayName = "Ebubekir" },
            showWelcome: true, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        var window = TestHelpers.ShowWindow(vm, width, height);
        Save(window, $"r_welcome_{scale}");

        vm.LoadDemoPages(TestHelpers.CreateDemoPages(6), [3, 3]);
        vm.IsWelcomeVisible = false;
        TestHelpers.Pump();
        Save(window, $"r_workspace_{scale}");

        vm.OpenEditorCommand.Execute(vm.Pages[0]);
        await Task.Delay(300);
        Save(window, $"r_editor_{scale}");
        vm.CancelEditorCommand.Execute(null);
        vm.OpenSettingsCommand.Execute(null);
        TestHelpers.Pump();
        Save(window, $"r_settings_{scale}");
        vm.EscapeCommand.Execute(null);
        window.Close();
        vm.Dispose();
    }

    private static void AssertInside(Window window, string[] names)
    {
        foreach (var name in names)
        {
            var control = window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name);
            Assert.True(control is not null, $"{name} bulunamadı / not found");
            Assert.True(control.IsEffectivelyVisible, $"{name} görünmüyor / not visible");
            var topLeft = control.TranslatePoint(new Point(0, 0), window)!.Value;
            var bottomRight = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), window)!.Value;
            Assert.True(topLeft.X >= -0.5 && topLeft.Y >= -0.5 && bottomRight.X <= window.Bounds.Width + 0.5
                        && bottomRight.Y <= window.Bounds.Height + 0.5,
                $"{name} pencere dışına taşıyor / overflows: {topLeft}..{bottomRight} in {window.Bounds.Size}");
        }
    }

    /// <summary>Hiçbir işlev pencere küçülünce kaybolmaz: temel denetimler her ölçekte pencere içindedir.</summary>
    [AvaloniaTheory]
    [MemberData(nameof(Sizes))]
    public async Task Every_function_stays_reachable_when_the_window_shrinks(int width, int height, string scale)
    {
        _ = scale;
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, ThemePreference.Light);
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true },
            showWelcome: true, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        var window = TestHelpers.ShowWindow(vm, width, height);
        AssertInside(window, ["NewScanCard", "ImportCard", "MergeToolButton", "SplitToolButton", "CompressToolButton",
            "ImagesToolButton", "SettingsButton", "SupportButton", "RefreshButton", "PiaLogoButton"]);

        vm.LoadDemoPages(TestHelpers.CreateDemoPages(6), [3, 3]);
        vm.IsWelcomeVisible = false;
        vm.SelectedPages.Add(vm.Pages[0]);
        TestHelpers.Pump();
        AssertInside(window, ["ScanButton", "ScannerPill", "ScanAutomationButton", "SavePdfButton", "SaveImageButton", "EmailButton", "PrintButton",
            "DocumentToolsButton", "ImageToolsButton", "OcrToolsButton", "PdfToolsButton", "WorkspaceImportButton", "ScopeButton", "ProfileButton", "FitPageButton", "FitWidthButton", "SelectLastGroupButton",
            "ClearShelfButton", "EditPageButton", "WorkspaceSettingsButton"]);

        vm.OpenEditorCommand.Execute(vm.Pages[0]);
        await Task.Delay(100);
        TestHelpers.Pump();
        AssertInside(window, ["EditorApplyButton", "EditorCancelButton", "EditorUndoButton", "EditorRedoButton",
            "EditorRotateLeftButton", "EditorRotateRightButton", "EditorZoomInButton", "EditorZoomOutButton",
            "EditorCompareButton", "EditorAutoButton"]);
        vm.CancelEditorCommand.Execute(null);
        window.Close();
        vm.Dispose();
    }

    /// <summary>P017A: Ayarlar kategori gezinmesi ve içerik alanı en küçük pencerede de (800x480) taşmaz, her
    /// kategoriye geçilebilir ve her iki temada da aynı denetimler yerinde kalır.
    /// Settings category navigation and content stay inside the window even at the smallest size (800x480),
    /// every category is reachable, and the same controls stay in place in both themes.</summary>
    [AvaloniaTheory]
    [InlineData(ThemePreference.Light)]
    [InlineData(ThemePreference.Dark)]
    public void Settings_category_navigation_stays_inside_the_window_at_minimum_size(ThemePreference theme)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, theme);
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true, Theme = theme });
        var window = TestHelpers.ShowWindow(vm, 800, 480);

        vm.OpenSettingsCommand.Execute(null);
        TestHelpers.Pump();
        AssertInside(window, ["SettingsCategoryNav", "SettingsCategoryContent", "SettingsFooterClose"]);

        foreach (var option in vm.SettingsCategoryOptions)
        {
            vm.SelectedSettingsCategoryOption = option;
            TestHelpers.Pump();
            AssertInside(window, ["SettingsCategoryNav", "SettingsCategoryContent", "SettingsFooterClose"]);
        }

        vm.EscapeCommand.Execute(null);
        window.Close();
        vm.Dispose();
        TestHelpers.ResetGlobals();
    }
}
