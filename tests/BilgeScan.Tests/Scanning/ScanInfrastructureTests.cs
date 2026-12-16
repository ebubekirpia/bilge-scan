using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Scanning;
using BilgeScan.Infrastructure.Naps2;
using BilgeScan.Infrastructure.Storage;
using NAPS2.Images;
using NAPS2.Scan;
using NAPS2.Scan.Exceptions;

namespace BilgeScan.Tests.Scanning;

/// <summary>
/// Tarama altyapısı: hata eşleme, yetenek eşleme, oturum sayfa deposu ve (yalnızca Windows'ta) gerçek görüntü
/// motoru ile NAPS2 çalışma zamanı testleri (OI-01). Linux'ta Windows'a özgü testler "atlandı" görünür.
/// Scan infrastructure tests; Windows-only runtime tests are skipped elsewhere.
/// </summary>
public class ScanInfrastructureTests
{
    public static TheoryData<Exception, ScanErrorKind> Errors => new()
    {
        { new DeviceFeederEmptyException(), ScanErrorKind.FeederEmpty },
        { new DevicePaperJamException(), ScanErrorKind.PaperJam },
        { new DeviceCoverOpenException(), ScanErrorKind.CoverOpen },
        { new DeviceBusyException(), ScanErrorKind.DeviceBusy },
        { new DeviceWarmingUpException(), ScanErrorKind.DeviceBusy },
        { new DeviceOfflineException(), ScanErrorKind.DeviceOffline },
        { new DeviceNotFoundException(), ScanErrorKind.DeviceOffline },
        { new DeviceException("x"), ScanErrorKind.DriverError },
        { new OperationCanceledException(), ScanErrorKind.Cancelled },
        { new IOException("disk"), ScanErrorKind.StorageError },
        { new UnauthorizedAccessException(), ScanErrorKind.StorageError },
        { new NotSupportedException(), ScanErrorKind.UnsupportedSetting },
        { new InvalidOperationException(), ScanErrorKind.Unknown },
        { new ScanFailedException(ScanErrorKind.NoDevicesFound), ScanErrorKind.NoDevicesFound },
    };

    [Theory]
    [MemberData(nameof(Errors))]
    public void Naps2_errors_map_to_user_facing_kinds(Exception exception, ScanErrorKind expected)
    {
        Assert.Equal(expected, Naps2ErrorMapper.Map(exception));
        var failed = Naps2ErrorMapper.ToScanFailed(exception);
        Assert.Equal(expected, failed.Kind);
        Assert.DoesNotContain(Path.DirectorySeparatorChar.ToString(), failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Capabilities_list_only_what_the_device_reports()
    {
        var caps = new ScanCaps
        {
            PaperSourceCaps = new PaperSourceCaps { SupportsFlatbed = true, SupportsFeeder = true, SupportsDuplex = false },
            FlatbedCaps = new PerSourceCaps
            {
                DpiCaps = new DpiCaps { Values = [75, 150, 300, 600] },
                BitDepthCaps = new BitDepthCaps { SupportsColor = true, SupportsGrayscale = true, SupportsBlackAndWhite = false },
                PageSizeCaps = new PageSizeCaps { ScanArea = PageSize.Letter },
            },
            MetadataCaps = new MetadataCaps { Manufacturer = "Örnek", Model = "M1" },
        };

        var mapped = Naps2CapabilitiesMapper.Map(caps)!;

        Assert.Equal([PaperSourceKind.Flatbed, PaperSourceKind.Feeder], mapped.PaperSources);
        Assert.Equal([75, 150, 300, 600], mapped.Dpis); // retain device-reported non-preset DPI values
        Assert.Equal([ColorModeKind.Color, ColorModeKind.Grayscale], mapped.ColorModes);
        Assert.Contains(PaperSizeKind.Letter, mapped.PaperSizes);
        Assert.DoesNotContain(PaperSizeKind.A3, mapped.PaperSizes);
        Assert.Equal("Örnek", mapped.Manufacturer);
        Assert.Null(Naps2CapabilitiesMapper.Map(null));
    }

    [Fact]
    public void Coerce_moves_settings_to_the_nearest_supported_values()
    {
        var caps = new ScanDeviceCapabilities([PaperSourceKind.Feeder], [200, 400], [ColorModeKind.Grayscale], [PaperSizeKind.Letter]);
        var coerced = caps.Coerce(new ScanSettings { PaperSource = PaperSourceKind.Flatbed, Dpi = 300 });
        Assert.Equal(PaperSourceKind.Feeder, coerced.PaperSource);
        Assert.Equal(200, coerced.Dpi);
        Assert.Equal(ColorModeKind.Grayscale, coerced.ColorMode);
        Assert.Equal(PaperSizeKind.Letter, coerced.PaperSize);
    }

    [Fact]
    public void Session_store_writes_atomically_and_removes_partial_files()
    {
        var root = Path.Combine(Path.GetTempPath(), "bilgescan-store-" + Guid.NewGuid().ToString("N"));
        using (var store = new SessionPageStore(root))
        {
            var path = store.WriteAtomically("jpg", temp => File.WriteAllBytes(temp, [1, 2, 3]));
            Assert.True(File.Exists(path));
            Assert.StartsWith(store.SessionDirectory, path, StringComparison.Ordinal);
            Assert.EndsWith("sayfa-00001.jpg", path, StringComparison.Ordinal);

            Assert.Throws<IOException>(() => store.WriteAtomically("jpg", temp =>
            {
                File.WriteAllBytes(temp, [1]);
                throw new IOException("disk dolu");
            }));
            Assert.DoesNotContain(Directory.GetFiles(store.SessionDirectory), f => f.EndsWith(".yaziliyor", StringComparison.Ordinal));
            Assert.Single(Directory.GetFiles(store.SessionDirectory), f => Path.GetFileName(f) != SessionPageStore.LockName); // kilit dosyası sayfa değildir

            SessionPageStore.TryDelete(path);
            Assert.False(File.Exists(path));
        }

        Assert.Empty(Directory.GetDirectories(root)); // normal kapanış oturumu siler / normal exit removes the session
    }

    [Fact]
    public void Old_orphaned_sessions_are_cleaned_but_recent_ones_kept_for_recovery()
    {
        var root = Path.Combine(Path.GetTempPath(), "bilgescan-store-" + Guid.NewGuid().ToString("N"));
        var old = Directory.CreateDirectory(Path.Combine(root, "20250101-000000-aaaaaa")).FullName;
        var recent = Directory.CreateDirectory(Path.Combine(root, "20261206-000000-bbbbbb")).FullName;
        Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30));
        using var store = new SessionPageStore(root);

        Assert.Equal(1, store.CleanupOrphans());
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(recent));
    }

    [Theory]
    [InlineData(ColorModeKind.Color, false, ImageFileFormat.Jpeg, "jpg")]
    [InlineData(ColorModeKind.Grayscale, false, ImageFileFormat.Jpeg, "jpg")]
    [InlineData(ColorModeKind.Color, true, ImageFileFormat.Png, "png")]
    [InlineData(ColorModeKind.BlackAndWhite, false, ImageFileFormat.Png, "png")] // gerçek cihaz bulgusu / real device
    [InlineData(ColorModeKind.BlackAndWhite, true, ImageFileFormat.Png, "png")]
    public void Black_and_white_pages_are_stored_as_lossless_one_bit_png(
        ColorModeKind mode, bool lossless, ImageFileFormat format, string extension)
    {
        var chosen = Naps2ScannerService.ChoosePageFormat(mode, lossless);
        Assert.Equal(format, chosen.Format);
        Assert.Equal(extension, chosen.Extension);
        Assert.Equal(mode == ColorModeKind.BlackAndWhite ? ImagePixelFormat.BW1 : ImagePixelFormat.Unknown,
            chosen.PixelFormat);
    }

    // ------------------------------------------------------------ Yalnızca Windows (gerçek çalışma zamanı) / Windows-only runtime

    [AvaloniaFact]
    public void Windows_image_engine_round_trips_and_avalonia_can_preview_its_files()
    {
        Assert.SkipUnless(ImageContextFactory.IsSupported, "Yalnızca Windows: GDI+ görüntü bağlamı (OI-01)");
        var context = ImageContextFactory.CreateForCurrentPlatform()!;
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-gdi-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        using var image = context.Create(2480, 3508, ImagePixelFormat.RGB24);
        image.SetResolution(300, 300);
        var jpg = Path.Combine(dir, "a.jpg");
        var png = Path.Combine(dir, "a.png");
        image.Save(jpg, ImageFileFormat.Jpeg, new ImageSaveOptions { Quality = Naps2ScannerService.JpegQuality });
        image.Save(png, ImageFileFormat.Png, new ImageSaveOptions());

        using var back = context.Load(jpg);
        Assert.Equal(2480, back.Width);

        // Önizleme ve küçük resim, NAPS2 motorundan bağımsız olarak Avalonia (Skia 3.x) ile okunur
        using var stream = File.OpenRead(jpg);
        using var thumb = Bitmap.DecodeToWidth(stream, PageItemViewModel.ThumbnailDecodeWidth);
        Assert.Equal(PageItemViewModel.ThumbnailDecodeWidth, thumb.PixelSize.Width);
        using var full = new Bitmap(png);
        Assert.Equal(3508, full.PixelSize.Height);

        // S/B: 24 bit siyah-beyaz sayfa 1 bit PNG'ye dönüşür ve Avalonia ile okunur / B/W page → 1-bit PNG
        using var bw = image.CopyWithPixelFormat(ImagePixelFormat.BW1);
        var bwPng = Path.Combine(dir, "sb.png");
        bw.Save(bwPng, ImageFileFormat.Png, new ImageSaveOptions { PixelFormatHint = ImagePixelFormat.BW1 });
        using (var bwBack = context.Load(bwPng))
        {
            Assert.Equal(ImagePixelFormat.BW1, bwBack.PixelFormat);
        }

        using var bwFull = new Bitmap(bwPng);
        Assert.Equal(2480, bwFull.PixelSize.Width);
    }

    [Fact]
    public async Task Windows_naps2_service_lists_wia_devices_without_failing()
    {
        Assert.SkipUnless(ImageContextFactory.IsSupported, "Yalnızca Windows: WIA");
        var root = Path.Combine(Path.GetTempPath(), "bilgescan-wia-" + Guid.NewGuid().ToString("N"));
        using var store = new SessionPageStore(root);
        using var service = new Naps2ScannerService(ImageContextFactory.CreateForCurrentPlatform()!, store, PlatformKind.Windows);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));

        // Cihaz bağlı olmayabilir: liste boş olabilir ama hata olmamalı / list may be empty but must not throw
        var devices = await service.GetDevicesAsync(ScanDriverKind.Wia, cts.Token);
        Assert.All(devices, d => Assert.Equal(ScanDriverKind.Wia, d.Driver));
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "NAPS2.Worker.exe")) || !Environment.Is64BitProcess,
            "TWAIN için 32-bit worker çıktıda olmalı / the 32-bit TWAIN worker must ship with the app");
    }
}
