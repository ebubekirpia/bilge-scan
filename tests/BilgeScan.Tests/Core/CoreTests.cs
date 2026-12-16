using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Core.Viewing;

namespace BilgeScan.Tests.Core;

public class ScanDriverCatalogTests
{
    [Fact]
    public void Windows_offers_WIA_TWAIN_and_eSCL_with_WIA_default()
    {
        Assert.Equal([ScanDriverKind.Wia, ScanDriverKind.Twain, ScanDriverKind.Escl],
            ScanDriverCatalog.ForPlatform(PlatformKind.Windows));
        Assert.Equal(ScanDriverKind.Wia, ScanDriverCatalog.DefaultDriverFor(PlatformKind.Windows));
    }

    [Fact]
    public void MacOS_does_not_offer_Windows_only_drivers()
    {
        var mac = ScanDriverCatalog.ForPlatform(PlatformKind.MacOS);
        Assert.DoesNotContain(ScanDriverKind.Wia, mac);
        Assert.DoesNotContain(ScanDriverKind.Twain, mac);
        Assert.Equal(ScanDriverKind.Apple, ScanDriverCatalog.DefaultDriverFor(PlatformKind.MacOS));
    }

    [Fact]
    public void Every_platform_supports_network_scanners()
    {
        foreach (var platform in Enum.GetValues<PlatformKind>())
        {
            Assert.Contains(ScanDriverKind.Escl, ScanDriverCatalog.ForPlatform(platform));
        }
    }
}

public class ScanSettingsTests
{
    [Theory]
    [InlineData(300, 300)]
    [InlineData(310, 300)]
    [InlineData(0, 100)]
    [InlineData(5000, 1200)]
    [InlineData(-50, 100)]
    public void Normalize_snaps_dpi_to_supported_value(int input, int expected)
    {
        var settings = new ScanSettings { Dpi = input }.Normalize(PlatformKind.Windows);
        Assert.Equal(expected, settings.Dpi);
    }

    [Fact]
    public void Normalize_replaces_driver_not_available_on_platform_and_clears_device()
    {
        var fromWindows = new ScanSettings { Driver = ScanDriverKind.Twain, DeviceId = "twain-1" };

        var onMac = fromWindows.Normalize(PlatformKind.MacOS);

        Assert.Equal(ScanDriverKind.Apple, onMac.Driver);
        Assert.Null(onMac.DeviceId);
    }

    [Fact]
    public void Normalize_keeps_device_when_driver_is_valid()
    {
        var settings = new ScanSettings { Driver = ScanDriverKind.Escl, DeviceId = "escl-1" };
        Assert.Equal("escl-1", settings.Normalize(PlatformKind.Windows).DeviceId);
    }

    [Fact]
    public void Normalize_repairs_undefined_enum_values()
    {
        var broken = new ScanSettings
        {
            PaperSource = (PaperSourceKind)99,
            ColorMode = (ColorModeKind)99,
            PaperSize = (PaperSizeKind)99,
        };

        var fixedSettings = broken.Normalize(PlatformKind.Windows);

        Assert.Equal(PaperSourceKind.Flatbed, fixedSettings.PaperSource);
        Assert.Equal(ColorModeKind.Color, fixedSettings.ColorMode);
        Assert.Equal(PaperSizeKind.A4, fixedSettings.PaperSize);
    }
}

public class AppSettingsTests
{
    [Theory]
    [InlineData(10, AppSettings.MinPanelWidth)]
    [InlineData(5000, AppSettings.MaxPanelWidth)]
    [InlineData(250, 250)]
    [InlineData(double.NaN, AppSettings.DefaultThumbnailPanelWidth)]
    [InlineData(double.PositiveInfinity, AppSettings.DefaultThumbnailPanelWidth)]
    public void Normalize_clamps_panel_width(double input, double expected)
    {
        var settings = new AppSettings { ThumbnailPanelWidth = input }.Normalize(PlatformKind.Windows);
        Assert.Equal(expected, settings.ThumbnailPanelWidth);
    }

    [Fact]
    public void Defaults_follow_system_theme_and_language_with_both_panels_visible()
    {
        var settings = AppSettings.Default.Normalize(PlatformKind.Windows);
        Assert.Equal(ThemePreference.System, settings.Theme);
        Assert.Equal(LanguagePreference.System, settings.Language);
        Assert.True(settings.IsThumbnailPanelVisible);
        Assert.True(settings.IsScanPanelVisible);
        Assert.NotNull(settings.LastScanSettings);
        Assert.Equal(ScanDriverKind.Wia, settings.LastScanSettings!.Driver);
    }
}

public class ZoomCalculatorTests
{
    [Fact]
    public void FitPage_uses_the_limiting_dimension()
    {
        // A4 300 DPI: 2480 x 3508. Görünür alan 1000 x 800 (kenar boşluğu çıkarılır).
        var scale = ZoomCalculator.FitPage(2480, 3508, 1000, 800);
        var expected = (800 - (2 * ZoomCalculator.PageMargin)) / 3508;
        Assert.Equal(expected, scale, 6);
    }

    [Fact]
    public void FitWidth_fills_viewport_width()
    {
        var scale = ZoomCalculator.FitWidth(2000, 1048);
        Assert.Equal(0.5, scale, 6);
    }

    [Theory]
    [InlineData(0, 100, 100, 100)]
    [InlineData(100, 100, 0, 0)]
    [InlineData(double.NaN, 100, 100, 100)]
    public void Fit_returns_100_percent_for_invalid_input(double w, double h, double vw, double vh)
    {
        Assert.Equal(1.0, ZoomCalculator.FitPage(w, h, vw, vh));
    }

    [Fact]
    public void ZoomIn_and_ZoomOut_step_through_presets_and_clamp()
    {
        Assert.Equal(1.25, ZoomCalculator.ZoomIn(1.0));
        Assert.Equal(0.75, ZoomCalculator.ZoomOut(1.0));
        Assert.Equal(0.5, ZoomCalculator.ZoomIn(0.4));
        Assert.Equal(ZoomCalculator.MaxScale, ZoomCalculator.ZoomIn(ZoomCalculator.MaxScale));
        Assert.Equal(ZoomCalculator.MinScale, ZoomCalculator.ZoomOut(ZoomCalculator.MinScale));
    }
}
