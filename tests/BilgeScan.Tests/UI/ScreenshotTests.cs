using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.UI;

/// <summary>
/// Arayüz ekran görüntülerini gerçek Skia çizimiyle üretir (docs/screenshots için).
/// Demo sayfalı görüntülerde arayüz "DEMO VERİ" rozetini gösterir; gerçek tarama değildir.
/// Renders UI screenshots with real Skia drawing. Screens with demo pages show the "DEMO DATA" badge.
/// Çıktı klasörü / output: BILGESCAN_SCREENSHOT_DIR ortam değişkeni veya test çıktısı altında "screenshots".
/// </summary>
public class ScreenshotTests
{
    private static string OutputDir
    {
        get
        {
            var dir = Environment.GetEnvironmentVariable("BILGESCAN_SCREENSHOT_DIR");
            dir = string.IsNullOrWhiteSpace(dir) ? Path.Combine(AppContext.BaseDirectory, "screenshots") : dir;
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    [AvaloniaTheory]
    [InlineData("01_bos_tr_acik", LanguagePreference.Turkish, ThemePreference.Light, false, null)]
    [InlineData("02_bos_tr_koyu", LanguagePreference.Turkish, ThemePreference.Dark, false, null)]
    [InlineData("03_demo_tr_acik", LanguagePreference.Turkish, ThemePreference.Light, true, null)]
    [InlineData("04_demo_en_koyu", LanguagePreference.English, ThemePreference.Dark, true, null)]
    [InlineData("05_ayarlar_tr_acik", LanguagePreference.Turkish, ThemePreference.Light, false, "settings")]
    [InlineData("06_hakkinda_en_acik", LanguagePreference.English, ThemePreference.Light, false, "about")]
    [InlineData("07_destek_tr_koyu", LanguagePreference.Turkish, ThemePreference.Dark, false, "support")]
    public void Capture(string name, LanguagePreference language, ThemePreference theme, bool demo, string? dialog)
    {
        TestHelpers.ResetGlobals(language, theme);
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { Language = language, Theme = theme });
        if (demo)
        {
            vm.LoadDemoPages(TestHelpers.CreateDemoPages(4));
        }

        var window = TestHelpers.ShowWindow(vm, 1440, 860);
        OpenDialog(vm, dialog);
        Save(window, name);
        window.Close();
        vm.Dispose();
        TestHelpers.ResetGlobals();
    }

    [AvaloniaFact]
    public void Capture_1366x768_and_hidden_panels()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, ThemePreference.Light);
        var (vm, _) = TestHelpers.CreateViewModel();
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(3));

        var window = TestHelpers.ShowWindow(vm, 1366, 697);
        Save(window, "08_demo_1366x768_tr_acik");

        vm.ToggleThumbnailPanelCommand.Execute(null);
        vm.FitWidthCommand.Execute(null);
        TestHelpers.Pump();
        Save(window, "09_paneller_gizli_tr_acik");

        window.Close();
        vm.Dispose();
    }

    private static void OpenDialog(MainWindowViewModel vm, string? dialog)
    {
        switch (dialog)
        {
            case "settings":
                vm.OpenSettingsCommand.Execute(null);
                break;
            case "about":
                vm.OpenAboutCommand.Execute(null);
                break;
            case "support":
                vm.OpenSupportCommand.Execute(null);
                break;
        }
    }

    private static void Save(Avalonia.Controls.Window window, string name)
    {
        TestHelpers.Pump();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var path = Path.Combine(OutputDir, name + ".png");
        frame!.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Assert.True(new FileInfo(path).Length > 10_000, $"Ekran görüntüsü boş görünüyor / screenshot looks empty: {path}");
    }
}
