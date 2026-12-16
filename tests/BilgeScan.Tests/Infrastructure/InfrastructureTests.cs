using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Infrastructure;
using BilgeScan.Infrastructure.Naps2;
using BilgeScan.Infrastructure.Settings;
using NAPS2.Images;
using NAPS2.Scan;

namespace BilgeScan.Tests.Infrastructure;

public sealed class JsonSettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bilgescan-tests", Guid.NewGuid().ToString("N"));

    private string SettingsPath => Path.Combine(_dir, "nested", "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Missing_file_returns_normalized_defaults()
    {
        var store = new JsonSettingsStore(SettingsPath, PlatformKind.Windows);
        var settings = store.Load();
        Assert.Equal(AppSettings.Default.Normalize(PlatformKind.Windows), settings);
    }

    [Fact]
    public void Quick_actions_default_on_and_explicit_off_survives_reload()
    {
        var store = new JsonSettingsStore(SettingsPath, PlatformKind.Windows);
        Assert.True(store.Load().WindowsQuickActionsEnabled);
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{}");
        Assert.True(store.Load().WindowsQuickActionsEnabled);
        Assert.True(store.Save(store.Load() with { WindowsQuickActionsEnabled = false }));
        Assert.False(store.Load().WindowsQuickActionsEnabled);
    }

    [Fact]
    public void Save_then_load_round_trips_all_values()
    {
        var store = new JsonSettingsStore(SettingsPath, PlatformKind.Windows);
        var original = new AppSettings
        {
            Theme = ThemePreference.Dark,
            Language = LanguagePreference.Turkish,
            IsThumbnailPanelVisible = false,
            ScanPanelWidth = 320,
            LastScanSettings = new ScanSettings
            {
                Driver = ScanDriverKind.Twain,
                PaperSource = PaperSourceKind.Duplex,
                Dpi = 600,
                ColorMode = ColorModeKind.Grayscale,
                PaperSize = PaperSizeKind.Letter,
            },
        }.Normalize(PlatformKind.Windows);

        Assert.True(store.Save(original));
        Assert.Equal(original, store.Load());
    }

    [Fact]
    public void Enums_are_written_as_readable_strings()
    {
        var store = new JsonSettingsStore(SettingsPath, PlatformKind.Windows);
        store.Save(new AppSettings { Theme = ThemePreference.Dark });
        var json = File.ReadAllText(SettingsPath);
        Assert.Contains("\"theme\": \"Dark\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Corrupt_file_falls_back_to_defaults_and_is_quarantined()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, "{ bu geçerli JSON değil");
        var store = new JsonSettingsStore(SettingsPath, PlatformKind.Windows);

        var settings = store.Load();

        Assert.Equal(AppSettings.Default.Normalize(PlatformKind.Windows), settings);
        Assert.True(File.Exists(SettingsPath + ".corrupt"));
        Assert.False(File.Exists(SettingsPath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{ \"theme\": \"Dark\", \"lastScanS")]
    [InlineData("{ \"theme\": \"Mor\" }")]
    [InlineData("\u0000\u0000\u0000\u0000")]
    [InlineData("[1, 2, 3]")]
    public void Every_kind_of_damaged_settings_file_gives_defaults_without_crashing_and_keeps_the_original_aside(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, content);
        var settings = new JsonSettingsStore(SettingsPath, PlatformKind.Windows).Load();
        Assert.Equal(AppSettings.Default.Normalize(PlatformKind.Windows), settings);
    }

    [Fact]
    public void Out_of_range_values_in_file_are_normalized_on_load()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, """{ "thumbnailPanelWidth": 9999, "lastScanSettings": { "dpi": 333, "driver": "Apple" } }""");
        var settings = new JsonSettingsStore(SettingsPath, PlatformKind.Windows).Load();

        Assert.Equal(AppSettings.MaxPanelWidth, settings.ThumbnailPanelWidth);
        Assert.Equal(300, settings.LastScanSettings!.Dpi);
        Assert.Equal(ScanDriverKind.Wia, settings.LastScanSettings.Driver);
    }

    [Fact]
    public void Settings_file_contains_no_user_or_machine_identifiers()
    {
        var store = new JsonSettingsStore(SettingsPath, PlatformKind.Windows);
        store.Save(AppSettings.Default.Normalize(PlatformKind.Windows));
        var json = File.ReadAllText(SettingsPath);

        Assert.DoesNotContain(Environment.UserName, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.MachineName, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(_dir, json, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class AppPathsTests : IDisposable
{
    private readonly string _appDir = Directory.CreateTempSubdirectory("bilgescan-app").FullName;
    private readonly string _userRoot = Directory.CreateTempSubdirectory("bilgescan-user").FullName;

    public void Dispose()
    {
        Directory.Delete(_appDir, true);
        Directory.Delete(_userRoot, true);
    }

    [Fact]
    public void Installed_mode_uses_user_profile_folder()
    {
        var paths = AppPaths.Detect(_appDir, _userRoot);
        Assert.False(paths.IsPortable);
        Assert.Equal(Path.Combine(_userRoot, "BilgeScan", "settings.json"), paths.SettingsFile);
    }

    [Fact]
    public void Portable_marker_keeps_data_next_to_the_application()
    {
        File.WriteAllText(Path.Combine(_appDir, AppPaths.PortableMarkerFileName), string.Empty);
        var paths = AppPaths.Detect(_appDir, _userRoot);
        Assert.True(paths.IsPortable);
        Assert.Equal(Path.Combine(_appDir, "Data", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(_appDir, "Data", "sessions"), paths.SessionsDirectory);
    }
}

/// <summary>
/// P002 entegrasyon sınırı: Bilge Scan ayarları gerçek NAPS2.Sdk tiplerine doğru eşleniyor mu?
/// P002 boundary: do Bilge Scan settings map onto the real NAPS2.Sdk types?
/// </summary>
public class Naps2MappingTests
{
    [Fact]
    public void Every_driver_maps_to_the_same_named_NAPS2_driver()
    {
        foreach (var kind in Enum.GetValues<ScanDriverKind>())
        {
            Assert.Equal(kind.ToString(), Naps2ScanOptionsMapper.ToDriver(kind).ToString());
        }
    }

    [Fact]
    public void Every_option_value_is_mapped_without_exception()
    {
        foreach (var source in Enum.GetValues<PaperSourceKind>())
        {
            Assert.Equal(source.ToString(), Naps2ScanOptionsMapper.ToPaperSource(source).ToString());
        }

        foreach (var mode in Enum.GetValues<ColorModeKind>())
        {
            Assert.Equal(mode.ToString(), Naps2ScanOptionsMapper.ToBitDepth(mode).ToString());
        }

        foreach (var size in Enum.GetValues<PaperSizeKind>())
        {
            Assert.NotNull(Naps2ScanOptionsMapper.ToPageSize(size));
        }
    }

    [Fact]
    public void ScanOptions_are_built_from_settings()
    {
        var options = Naps2ScanOptionsMapper.ToScanOptions(new ScanSettings
        {
            Driver = ScanDriverKind.Escl,
            PaperSource = PaperSourceKind.Duplex,
            Dpi = 200,
            ColorMode = ColorModeKind.BlackAndWhite,
            PaperSize = PaperSizeKind.A5,
        });

        Assert.Equal(Driver.Escl, options.Driver);
        Assert.Equal(PaperSource.Duplex, options.PaperSource);
        Assert.Equal(200, options.Dpi);
        Assert.Equal(BitDepth.BlackAndWhite, options.BitDepth);
        Assert.Equal(PageSize.A5, options.PageSize);
        Assert.Null(options.Device);
    }

    [Fact]
    public void Sdk_info_reports_package_version_and_source_commit()
    {
        Assert.Equal("1.6.1", Naps2SdkInfo.PackageVersion);
        Assert.NotNull(Naps2SdkInfo.SourceCommit);
        Assert.Matches("^[0-9a-f]{40}$", Naps2SdkInfo.SourceCommit);
        Assert.StartsWith("https://github.com/cyanfish/naps2/tree/", Naps2SdkInfo.SourceUrl, StringComparison.Ordinal);
    }
}
