using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using BilgeScan.App.Views;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Welcome;

/// <summary>
/// Karşılama ve tanışma ekranlarının görüntüleri (gerçek Skia çizimi). Tarayıcı bilgisi gerçek durumdadır:
/// bu sürümde tarayıcı bağlantısı yoktur, sahte cihaz gösterilmez.
/// Welcome and onboarding screenshots (real Skia drawing). The scanner state is the real one: no
/// integration in this build, so no fake device is shown.
/// </summary>
public class WelcomeScreenshotTests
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
    [InlineData("10_karsilama_tr_acik", LanguagePreference.Turkish, ThemePreference.Light, 1440, 860, 9, "Ebubekir")]
    [InlineData("11_karsilama_tr_koyu", LanguagePreference.Turkish, ThemePreference.Dark, 1440, 860, 20, "Ebubekir")]
    [InlineData("12_karsilama_en_acik", LanguagePreference.English, ThemePreference.Light, 1440, 860, 14, null)]
    [InlineData("13_karsilama_en_koyu", LanguagePreference.English, ThemePreference.Dark, 1440, 860, 23, null)]
    [InlineData("14_karsilama_1366x768_tr_acik", LanguagePreference.Turkish, ThemePreference.Light, 1366, 697, 14, "Ebubekir")]
    [InlineData("15_karsilama_1920x1080_tr_koyu", LanguagePreference.Turkish, ThemePreference.Dark, 1920, 1017, 9, "Ebubekir")]
    // P009C-013: Golden Master içerik oranıyla (1672x905) birebir eşleşen pencere; tasarım tuvali tam ölçek
    // (s=1.0) uygulanır, böylece arka plan/panel/tarayıcı hizası kırpma veya letterbox olmadan referansla aynı
    // oranda doğrulanabilir / a window matching the Golden Master content aspect (1672x905) exactly; the design
    // canvas applies at full scale (s=1.0), so background/panel/scanner alignment can be checked at the same
    // aspect as the reference, without crop or letterbox.
    [InlineData("24_karsilama_master_aspect_tr_acik", LanguagePreference.Turkish, ThemePreference.Light, 1672, 905, 9, "Ebubekir")]
    public void Capture_welcome(string name, LanguagePreference language, ThemePreference theme, double width,
        double height, int hour, string? displayName)
    {
        TestHelpers.ResetGlobals(language, theme);
        var settings = new AppSettings
        {
            Language = language,
            Theme = theme,
            HasCompletedOnboarding = true,
            DisplayName = displayName,
        };
        var (vm, _) = TestHelpers.CreateViewModel(settings, showWelcome: true, clock: new FakeClock(hour));
        var window = TestHelpers.ShowWindow(vm, width, height);
        Save(window, name);
        window.Close();
        vm.Dispose();
        TestHelpers.ResetGlobals();
    }

    [AvaloniaTheory]
    [InlineData("16_tanisma_tr_acik", LanguagePreference.Turkish, ThemePreference.Light)]
    [InlineData("17_tanisma_en_koyu", LanguagePreference.English, ThemePreference.Dark)]
    public void Capture_onboarding(string name, LanguagePreference language, ThemePreference theme)
    {
        TestHelpers.ResetGlobals(language, theme);
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { Language = language, Theme = theme },
            showWelcome: true, clock: new FakeClock(10));
        var window = TestHelpers.ShowWindow(vm, 1440, 860);
        Save(window, name);
        window.Close();
        vm.Dispose();
        TestHelpers.ResetGlobals();
    }

    private static readonly ScanDeviceInfo _readyDevice = new(ScanDriverKind.Wia, "wia-1", "Örnek WIA tarayıcı");

    /// <summary>
    /// P009B-013: bilinen bir düz yataklı (flatbed) tarayıcının bildireceği türden yetenek kümesi — gerçek bir
    /// cihaz modeli uydurulmadan, "Tarayıcı özellikleri henüz doğrulanmadı" mesajının hazır ekran görüntülerinden
    /// en az birinde görünmemesi için. A capability set of the kind a known flatbed scanner would report — not a
    /// fabricated real device model — so at least one ready screenshot does not show the
    /// "capabilities not yet confirmed" note.
    /// </summary>
    private static readonly ScanDeviceCapabilities _knownFlatbedCapabilities = new(
        PaperSources: [PaperSourceKind.Flatbed],
        Dpis: [75, 150, 200, 300, 600],
        ColorModes: [ColorModeKind.Color, ColorModeKind.Grayscale, ColorModeKind.BlackAndWhite],
        PaperSizes: [PaperSizeKind.A4]);

    /// <summary>
    /// P009B-011: hazır bir gerçek (sahte servis) cihazla altı PDF aracının da etkin olduğu karşılama ekranı.
    /// Sahte belge hizmetleri verilmeden bu araçlar devre dışı kalırdı (bkz. WelcomeStudioTests); burada gerçek
    /// servis ve gerçek cihaz durumu kullanılır, görsel durum elle üretilmez.
    /// Welcome screen with a genuinely ready (fake-service) device and all six PDF tools enabled; without the
    /// fake document services these stay disabled, so this uses the real services/device state, no fabricated visuals.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("18_karsilama_tr_acik_cihaz_araclar", LanguagePreference.Turkish, ThemePreference.Light, 1440, 860)]
    [InlineData("19_karsilama_en_acik_cihaz_araclar", LanguagePreference.English, ThemePreference.Light, 1440, 860)]
    [InlineData("20_karsilama_tr_koyu_cihaz_araclar", LanguagePreference.Turkish, ThemePreference.Dark, 1440, 860)]
    // P009C-014: Golden Master içerik oranıyla (1672x905) birebir eşleşen, hazır cihazlı/araçlı ekran görüntüsü;
    // alt bileşim (tarayıcı/F2/PDF başlığı/karolar/altlık) referansla aynı oranda, gerçek etkin araçlarla
    // doğrulanabilir / a ready-device/tools screenshot at the exact Golden Master content aspect (1672x905), so
    // the lower composition (scanner/F2/PDF heading/tiles/footer) can be checked at the same aspect as the
    // reference, with the real enabled tools.
    [InlineData("25_karsilama_master_aspect_tr_acik_cihaz_araclar", LanguagePreference.Turkish, ThemePreference.Light, 1672, 905)]
    public async Task Capture_welcome_with_ready_device_and_six_enabled_pdf_tools(string name, LanguagePreference language,
        ThemePreference theme, double width, double height)
    {
        TestHelpers.ResetGlobals(language, theme);
        WelcomeView.MotionOverride = false; // kararlı ekran görüntüsü için hareket kapalı / motion off for a stable shot
        WelcomeView.ResetIntroForTests();
        try
        {
            var fake = new FakeScannerService(_readyDevice) { Capabilities = _knownFlatbedCapabilities };
            var documents = new FakeDocumentServices();
            var settings = new AppSettings
            {
                Language = language, Theme = theme, HasCompletedOnboarding = true, DisplayName = "Ebubekir",
            };
            var (vm, _) = TestHelpers.CreateViewModel(settings, showWelcome: true, clock: new FakeClock(9),
                scanner: fake, documents: documents.Services);
            var window = TestHelpers.ShowWindow(vm, width, height);
            try
            {
                await vm.RefreshDevicesAsync();
                TestHelpers.Pump();

                Assert.Equal(ScannerStatus.Ready, vm.Welcome.Scanner.Status);
                Assert.True(vm.Welcome.Scanner.HasDevice);
                Assert.Equal(_readyDevice.DisplayName, vm.Welcome.Scanner.DeviceName);
                Assert.Equal(_readyDevice.DisplayName, vm.Welcome.StatusTitle);
                Assert.True(vm.IsScanAvailable);
                Assert.False(vm.Welcome.DuplexSupported); // bilinen düz yataklı yetenekler: çift taraf yok / known flatbed caps: no duplex

                foreach (var toolName in new[]
                {
                    "MergeToolButton", "SplitToolButton", "CompressToolButton", "PagesToolButton", "ImagesToolButton",
                    "OcrToolButton",
                })
                {
                    Assert.True(TestHelpers.Find<Button>(window, toolName).IsEffectivelyEnabled,
                        $"{toolName} etkin olmalı / should be enabled");
                }

                Assert.True(vm.MergePdfsCommand.CanExecute(null));
                Assert.True(vm.SplitPdfFileCommand.CanExecute(null));
                Assert.True(vm.CompressPdfCommand.CanExecute(null));
                Assert.True(vm.OpenPagesToolCommand.CanExecute(null));
                Assert.True(vm.ImagesToPdfCommand.CanExecute(null));
                Assert.True(vm.OpenOcrToolCommand.CanExecute(null));

                Save(window, name);
            }
            finally
            {
                window.Close();
                vm.Dispose();
            }
        }
        finally
        {
            WelcomeView.MotionOverride = null;
            TestHelpers.ResetGlobals();
        }
    }

    /// <summary>
    /// P009B-011: gerçek (sahte servis) bir alım, ilk sayfa gelmeden önce kasıtlı olarak kapıda tutulur (amber
    /// durum ışığı, tek iptal düğmesi); ardından iptal edilince gerçek durum (ışık söner, sayfa yok) yakalanır.
    /// Görsel durum elle üretilmez — gerçek <see cref="FakeScannerService.BeforePage"/> kapısı kullanılır.
    /// A genuine (fake-service) acquisition is deliberately gated before the first page (amber status, one
    /// cancel button); then captured again after cancellation (beam off, no pages). No fabricated visual state.
    /// </summary>
    [AvaloniaFact]
    public async Task Capture_welcome_while_acquisition_is_gated_then_after_cancellation()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, ThemePreference.Light);
        WelcomeView.MotionOverride = false; // kararlı/statik ışık için hareket kapalı / static beam for a stable shot
        WelcomeView.ResetIntroForTests();
        try
        {
            var gate = new TaskCompletionSource();
            var fake = new FakeScannerService(_readyDevice) { BeforePage = (_, ct) => gate.Task.WaitAsync(ct) };
            var settings = new AppSettings
            {
                Language = LanguagePreference.Turkish, Theme = ThemePreference.Light, HasCompletedOnboarding = true,
                DisplayName = "Ebubekir",
            };
            var (vm, _) = TestHelpers.CreateViewModel(settings, showWelcome: true, clock: new FakeClock(9), scanner: fake);
            var window = TestHelpers.ShowWindow(vm, 1440, 860);
            try
            {
                await vm.RefreshDevicesAsync();
                Assert.Equal(ScannerStatus.Ready, vm.Welcome.Scanner.Status);

                vm.DeviceScanCommand.Execute(null);
                TestHelpers.Pump();
                Assert.True(vm.IsWelcomeVisible);
                Assert.True(vm.IsScanInProgress);
                Assert.Empty(vm.Pages); // gerçekten ilk sayfa gelmeden önce / genuinely before any page
                Assert.Equal(ScannerStatus.Scanning, vm.Welcome.Scanner.Status); // amber durum
                Assert.True(vm.Welcome.IsStatusScanning);
                Assert.True(vm.Welcome.IsScanAnimating);
                Assert.Equal("İptal", vm.DeviceScanLabel);
                var scanButton = TestHelpers.Find<Button>(window, "NewScanCard");
                Assert.True(scanButton.IsEffectivelyEnabled);
                Assert.True(vm.DeviceScanCommand.CanExecute(null)); // tek düğme, iptali de yapar / one button, also cancels
                Save(window, "21_karsilama_tr_acik_alim_kapida");

                vm.DeviceScanCommand.Execute(null); // aynı düğme: iptal / same button: cancel
                await WaitUntil(() => !vm.IsScanInProgress);

                Assert.True(vm.IsWelcomeVisible); // sıfır sayfa: karşılamadan çıkılmaz / zero pages: stays on welcome
                Assert.Empty(vm.Pages);
                Assert.False(vm.Welcome.IsScanAnimating);
                var glassClip = TestHelpers.Find<Border>(window, "ScannerGlassClip");
                Assert.False(glassClip.IsEffectivelyVisible); // ışık kapanmış / beam off
                var beam = TestHelpers.Find<Border>(window, "ScannerBeam");
                Assert.DoesNotContain("scanning", beam.Classes);
                Save(window, "22_karsilama_tr_acik_alim_iptal");
            }
            finally
            {
                window.Close();
                vm.Dispose();
            }
        }
        finally
        {
            WelcomeView.MotionOverride = null;
            TestHelpers.ResetGlobals();
        }
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
            TestHelpers.Pump();
        }

        Assert.True(condition(), "Koşul zamanında sağlanmadı / condition not met in time");
    }

    private static void Save(Avalonia.Controls.Window window, string name)
    {
        TestHelpers.Pump();
        TestHelpers.Pump();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var path = Path.Combine(OutputDir, name + ".png");
        frame!.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        Assert.True(new FileInfo(path).Length > 10_000, $"Ekran görüntüsü boş görünüyor / screenshot looks empty: {path}");
    }
}
