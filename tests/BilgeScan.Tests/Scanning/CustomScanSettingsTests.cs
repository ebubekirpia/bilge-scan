using System.Text.Json;
using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Infrastructure.Naps2;
using BilgeScan.Tests.Support;
using NAPS2.Images;
using NAPS2.Scan;

namespace BilgeScan.Tests.Scanning;

public class CustomScanSettingsTests
{
    private static ScanSettings Custom() => new()
    {
        PaperSize = PaperSizeKind.Custom,
        CustomWidthMm = 86,
        CustomHeightMm = 54,
        UseCustomDpi = true,
        Dpi = 250,
        Brightness = 25,
        Contrast = -15,
    };

    [Fact]
    public void Custom_settings_survive_serialization_and_map_to_real_sdk_options()
    {
        var settings = Custom();
        var loaded = JsonSerializer.Deserialize<ScanSettings>(JsonSerializer.Serialize(settings))!.Normalize(PlatformKind.Windows);
        Assert.Equal(settings, loaded);
        var options = Naps2ScanOptionsMapper.ToScanOptions(loaded);
        Assert.Equal(250, options.Dpi);
        Assert.InRange(options.PageSize!.WidthInMm, 85.99m, 86.01m);
        Assert.InRange(options.PageSize.HeightInMm, 53.99m, 54.01m);
        Assert.Equal(250, options.Brightness);
        Assert.Equal(-150, options.Contrast);
        Assert.True(options.BrightnessContrastAfterScan);
        Assert.False(Naps2ScanOptionsMapper.ToScanOptions(loaded with { SoftwareTone = false }).BrightnessContrastAfterScan);
        Assert.False(Naps2ScanOptionsMapper.ToScanOptions(new ScanSettings()).BrightnessContrastAfterScan);
        Assert.Equal(0, Naps2ScanOptionsMapper.ToScanOptions(new ScanSettings()).Brightness);
        Assert.Equal(300, QuickProfiles.Apply(settings, QuickProfileKind.Document).Dpi);
        Assert.False(QuickProfiles.Apply(settings, QuickProfileKind.Document).UseCustomDpi);
    }

    [Fact]
    public void Custom_dpi_and_size_are_checked_against_selected_source_caps()
    {
        var caps = new PerSourceCaps
        {
            DpiCaps = new DpiCaps { Values = [150, 250, 300] },
            PageSizeCaps = new PageSizeCaps { ScanArea = PageSize.A4 },
        };
        Naps2ScannerService.ValidateCustomSettings(Custom(), caps);
        Assert.Equal(ScanErrorKind.UnsupportedSetting, Assert.Throws<ScanFailedException>(() =>
            Naps2ScannerService.ValidateCustomSettings(Custom() with { Dpi = 333 }, caps)).Kind);
        Assert.Equal(ScanErrorKind.UnsupportedSetting, Assert.Throws<ScanFailedException>(() =>
            Naps2ScannerService.ValidateCustomSettings(Custom() with { CustomWidthMm = 900 }, caps)).Kind);
        Assert.Equal(ScanErrorKind.UnsupportedSetting, Assert.Throws<ScanFailedException>(() =>
            Naps2ScannerService.ValidateCustomSettings(Custom() with { PaperSize = PaperSizeKind.A4, Dpi = 2400 }, null)).Kind);
        Naps2ScannerService.ValidateCustomSettings(Custom(), null);
    }

    [AvaloniaFact]
    public async Task Profile_values_reach_scanner_and_last_settings_without_rounding_to_presets()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeScannerService(new ScanDeviceInfo(ScanDriverKind.Wia, "dev", "Scanner"))
        {
            PagesPerScan = 1,
            Capabilities = new ScanDeviceCapabilities([PaperSourceKind.Flatbed], [150, 250, 300],
                [ColorModeKind.Color], [PaperSizeKind.A4]),
        };
        var (vm, saved) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            scanner: fake);
        using (vm)
        {
            await vm.RefreshDevicesAsync();
            vm.ScanPanel.Apply(Custom());
            Assert.True(vm.ScanPanel.IsCustomDpi);
            Assert.True(vm.ScanPanel.IsCustomPaper);
            Assert.Equal(250, vm.ScanPanel.CurrentSettings.Dpi);
            Assert.Equal(86m, vm.ScanPanel.CustomWidthMm);
            Assert.Equal(25, vm.ScanPanel.ScanBrightness);
            Assert.Equal(-15, vm.ScanPanel.ScanContrast);
            Assert.Equal(250, saved[^1].LastScanSettings!.Dpi);
            await vm.StartScanAsync();
            var actual = Assert.Single(fake.ScannedWith);
            Assert.Equal(250, actual.Dpi);
            Assert.True(actual.UseCustomDpi);
            Assert.Equal(PaperSizeKind.Custom, actual.PaperSize);
            Assert.Equal(54m, actual.CustomHeightMm);
            Assert.Equal(25, actual.Brightness);
            Assert.Equal(-15, actual.Contrast);
        }
    }
}
