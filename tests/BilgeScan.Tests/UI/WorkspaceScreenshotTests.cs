using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.UI;

/// <summary>
/// Stüdyo Çalışma Alanı durumlarının görsel kontrolü (headless Skia). Gerçek Windows görüntüleri ayrıca
/// tools/windows/calisma-alani-dogrula.ps1 ile alınır. Demo sayfalar her zaman "DEMO VERİ" rozetiyle görünür.
/// Visual check of the workspace states (headless Skia); real Windows captures come from the PowerShell script.
/// </summary>
public class WorkspaceScreenshotTests
{
    private static readonly int[] _groups = [24, 36, 4];

    private static string OutputDir
    {
        get
        {
            var dir = Environment.GetEnvironmentVariable("BILGESCAN_SCREENSHOT_DIR");
            dir = string.IsNullOrWhiteSpace(dir) ? Path.Combine(AppContext.BaseDirectory, "screenshots") : dir;
            dir = Path.Combine(dir, "workspace");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    // D-041: aktif geliştirmede yalnızca Türkçe + açık tema; temel çözünürlükler korunur.
    // D-041: active development is Turkish + light theme only; the base resolutions are kept.
    [AvaloniaTheory]
    [InlineData("empty", 1440, 900)]
    [InlineData("multi", 1366, 768)]
    [InlineData("multi", 1440, 900)]
    [InlineData("multi", 1920, 1080)]
    [InlineData("select", 1440, 900)]
    [InlineData("grid", 1440, 900)]
    [InlineData("settings", 1366, 768)]
    [InlineData("shelfoff", 1440, 900)]
    [InlineData("home", 1440, 900)]
    [InlineData("confirm", 1440, 900)]
    [InlineData("discard", 1440, 900)]
    [InlineData("edit", 1440, 900)]
    public void Capture(string state, int width, int height)
    {
        const ThemePreference theme = ThemePreference.Light;
        const LanguagePreference language = LanguagePreference.Turkish;
        TestHelpers.ResetGlobals(language, theme);
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings
        {
            Language = language, Theme = theme, HasCompletedOnboarding = true,
        });
        if (state != "empty")
        {
            vm.LoadDemoPages(TestHelpers.CreateDemoPages(64), _groups);
        }

        var window = TestHelpers.ShowWindow(vm, width, height - 71);
        Apply(vm, window, state);
        TestHelpers.Pump();
        TestHelpers.Pump();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var name = $"{state}_{width}.png";
        frame!.Save(Path.Combine(OutputDir, name), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        window.Close();
        vm.Dispose();
        TestHelpers.ResetGlobals();
    }

    internal static void Apply(MainWindowViewModel vm, Window window, string state)
    {
        switch (state)
        {
            case "multi":
                vm.ActivatePage(vm.Pages[23], toggle: false, extend: false);
                break;
            case "select":
                vm.ActivatePage(vm.Pages[25], toggle: false, extend: false);
                vm.ActivatePage(vm.Pages[27], toggle: false, extend: true);
                break;
            case "grid":
                vm.ActivatePage(vm.Pages[23], toggle: false, extend: false);
                vm.ToggleGridCommand.Execute(null);
                break;
            case "settings":
                vm.ActivatePage(vm.Pages[23], toggle: false, extend: false);
                vm.ToggleScanSettingsCommand.Execute(null);
                break;
            case "shelfoff":
                vm.ToggleThumbnailPanelCommand.Execute(null);
                vm.FitWidthCommand.Execute(null);
                break;
            case "home":
                vm.GoHomeCommand.Execute(null);
                break;
            case "edit":
                // P003: döndürülmüş sayfa, seçim araçları ve sürükle-bırak hedefi
                vm.ActivatePage(vm.Pages[1], toggle: false, extend: false);
                vm.RotateRightCommand.Execute(null);
                vm.ActivatePage(vm.Pages[4], toggle: true, extend: false);
                vm.ActivatePage(vm.Pages[5], toggle: true, extend: false);
                vm.ShowDropTarget(vm.Pages[8], after: false);
                break;
            case "confirm":
                vm.GoHomeCommand.Execute(null);
                vm.NewScanCommand.Execute(null);
                break;
            case "discard":
                vm.GoHomeCommand.Execute(null);
                vm.NewScanCommand.Execute(null);
                vm.RequestDiscardCommand.Execute(null);
                break;
        }

        _ = window;
    }
}
