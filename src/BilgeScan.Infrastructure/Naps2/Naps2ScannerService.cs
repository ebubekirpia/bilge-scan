using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using BilgeScan.Core.Scanning;
using BilgeScan.Infrastructure.Storage;
using NAPS2.Images;
using NAPS2.Scan;

namespace BilgeScan.Infrastructure.Naps2;

/// <summary>
/// NAPS2.Sdk ile gerçek tarama (WIA, TWAIN, eSCL). Kurallar:
/// <list type="bullet">
/// <item>Sahte cihaz veya sahte sayfa üretilmez; yalnızca sürücünün döndürdüğü cihazlar listelenir.</item>
/// <item>Her sayfa tamamlanınca diske yazılır ve hemen döndürülür; tam görüntü bellekte tutulmaz.</item>
/// <item>İptal veya hata olursa o ana kadar dönen sayfalar dosya olarak kalır (çağıran korur).</item>
/// <item>TWAIN, 64-bit uygulamada 32-bit <c>NAPS2.Worker.exe</c> ile çalışır (yalnızca TWAIN kullanılınca başlatılır).</item>
/// <item>Belge içeriği hiçbir sunucuya gönderilmez; eSCL yalnızca yerel ağdaki tarayıcıyla konuşur.</item>
/// </list>
/// Real scanning through NAPS2.Sdk. No fake devices or pages; each page is written to disk as it arrives.
/// </summary>
public sealed class Naps2ScannerService : IScannerService, IDisposable
{
    /// <summary>JPEG kalitesi (renkli/gri sayfalar) / JPEG quality for colour and grey pages.</summary>
    public const int JpegQuality = 92;

    private readonly ScanningContext _context;
    private readonly SessionPageStore _store;
    private readonly ConcurrentDictionary<string, ScanDevice> _devices = new();
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private bool _workerReady;
    private bool _disposed;

    public Naps2ScannerService(ImageContext imageContext, SessionPageStore store, PlatformKind platform)
    {
        ArgumentNullException.ThrowIfNull(imageContext);
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _store.EnsureCreated();
        _context = new ScanningContext(imageContext) { TempFolderPath = store.TempDirectory };
        SupportedDrivers = ScanDriverCatalog.ForPlatform(platform);
    }

    public IReadOnlyList<ScanDriverKind> SupportedDrivers { get; }

    /// <summary>Son tarama süresi ve sayfa sayısı (tanılama/ölçüm için) / timing of the last scan.</summary>
    public TimeSpan LastScanDuration { get; private set; }

    public async Task<IReadOnlyList<ScanDeviceInfo>> GetDevicesAsync(ScanDriverKind driver, CancellationToken cancellationToken)
    {
        EnsureDriver(driver);
        try
        {
            var controller = new ScanController(_context);
            var options = new ScanOptions { Driver = Naps2ScanOptionsMapper.ToDriver(driver) };
            var result = new List<ScanDeviceInfo>();
            await foreach (var device in controller.GetDevices(options, cancellationToken).ConfigureAwait(false))
            {
                _devices[Key(driver, device.ID)] = device;
                result.Add(new ScanDeviceInfo(driver, device.ID, device.Name, device.ConnectionUri));
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            throw Naps2ErrorMapper.ToScanFailed(ex);
        }
    }

    public async Task<ScanDeviceCapabilities?> GetCapabilitiesAsync(ScanDeviceInfo device, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(device);
        EnsureDriver(device.Driver);
        try
        {
            var naps2Device = await ResolveDeviceAsync(device.Driver, device.Id, cancellationToken).ConfigureAwait(false);
            var caps = await new ScanController(_context).GetCaps(naps2Device, cancellationToken).ConfigureAwait(false);
            return Naps2CapabilitiesMapper.Map(caps);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            throw Naps2ErrorMapper.ToScanFailed(ex);
        }
    }

    public async IAsyncEnumerable<ScannedPage> ScanAsync(
        ScanSettings settings,
        IProgress<ScanProgress>? progress,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.DeviceId is null)
        {
            throw new ScanFailedException(ScanErrorKind.NoDevicesFound);
        }

        // Aynı anda tek tarama / one scan at a time
        if (!await _scanGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            throw new ScanFailedException(ScanErrorKind.DeviceBusy);
        }

        var watch = Stopwatch.StartNew();
        try
        {
            ScanOptions options;
            try
            {
                EnsureDriver(settings.Driver);
                options = Naps2ScanOptionsMapper.ToScanOptions(settings);
                options.Device = await ResolveDeviceAsync(settings.Driver, settings.DeviceId, cancellationToken)
                    .ConfigureAwait(false);
                options.Quality = JpegQuality;
                if (settings.UseCustomDpi || settings.PaperSize == PaperSizeKind.Custom)
                {
                    var caps = await new ScanController(_context).GetCaps(options.Device, cancellationToken).ConfigureAwait(false);
                    var sourceCaps = settings.PaperSource switch
                    {
                        PaperSourceKind.Flatbed => caps?.FlatbedCaps,
                        PaperSourceKind.Feeder => caps?.FeederCaps,
                        _ => caps?.DuplexCaps,
                    };
                    ValidateCustomSettings(settings, sourceCaps);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw Naps2ErrorMapper.ToScanFailed(ex);
            }

            var controller = new ScanController(_context) { PropagateErrors = true };
            if (progress is not null)
            {
                controller.PageStart += (_, e) => progress.Report(new ScanProgress(e.PageNumber, 0));
                controller.PageProgress += (_, e) => progress.Report(new ScanProgress(e.PageNumber, e.Progress));
            }

            var enumerator = controller.Scan(options, cancellationToken).GetAsyncEnumerator(cancellationToken);
            try
            {
                while (true)
                {
                    ProcessedImage image;
                    try
                    {
                        if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                        {
                            break;
                        }

                        image = enumerator.Current;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        yield break;
                    }
                    catch (Exception ex)
                    {
                        throw Naps2ErrorMapper.ToScanFailed(ex);
                    }

                    ScannedPage page;
                    using (image)
                    {
                        page = SavePage(image, settings);
                    }

                    yield return page;
                }
            }
            finally
            {
                await enumerator.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            LastScanDuration = watch.Elapsed;
            _scanGate.Release();
        }
    }

    /// <summary>
    /// Sayfanın disk biçimi: siyah-beyaz ve kayıpsız sayfalar PNG (S/B 1 bit), renkli ve gri sayfalar JPEG (kalite 92).
    /// Gerçek cihaz bulgusu (Brother DCP-1510, WIA): S/B sayfa kayıpsız işaretlenmeden 24 bit gelir; JPEG olarak
    /// 1,97 MB tutarken 1 bit PNG olarak yaklaşık 180 KB tutar ve hiç bozulma içermez.
    /// Page file format: B/W and lossless pages as PNG (B/W as 1 bit), colour/grey as JPEG (quality 92).
    /// </summary>
    internal static void ValidateCustomSettings(ScanSettings settings, PerSourceCaps? caps)
    {
        if (settings.UseCustomDpi && (settings.Dpi is < 50 or > 2400 ||
            caps?.DpiCaps?.Values is { Count: > 0 } values && !values.Contains(settings.Dpi)))
            throw new ScanFailedException(ScanErrorKind.UnsupportedSetting);

        if (settings.PaperSize == PaperSizeKind.Custom)
        {
            if (settings.CustomWidthMm is < 10 or > 1000 || settings.CustomHeightMm is < 10 or > 1000)
                throw new ScanFailedException(ScanErrorKind.UnsupportedSetting);
            var size = new PageSize(settings.CustomWidthMm / 25.4m, settings.CustomHeightMm / 25.4m, PageSizeUnit.Inch);
            if (caps?.PageSizeCaps is { ScanArea: not null } area && !area.Fits(size))
                throw new ScanFailedException(ScanErrorKind.UnsupportedSetting);
        }

        if (settings.UseCustomDpi || settings.PaperSize == PaperSizeKind.Custom)
        {
            var pageSize = Naps2ScanOptionsMapper.ToScanOptions(settings).PageSize!;
            if (pageSize.WidthInInches * pageSize.HeightInInches * settings.Dpi * settings.Dpi > 150_000_000)
                throw new ScanFailedException(ScanErrorKind.UnsupportedSetting);
        }
    }

    internal static (ImageFileFormat Format, string Extension, ImagePixelFormat PixelFormat) ChoosePageFormat(
        ColorModeKind colorMode, bool lossless) => colorMode == ColorModeKind.BlackAndWhite
        ? (ImageFileFormat.Png, "png", ImagePixelFormat.BW1)
        : lossless
            ? (ImageFileFormat.Png, "png", ImagePixelFormat.Unknown)
            : (ImageFileFormat.Jpeg, "jpg", ImagePixelFormat.Unknown);

    /// <summary>Sayfayı diske yazar / writes a page to the session store.</summary>
    private ScannedPage SavePage(ProcessedImage image, ScanSettings settings)
    {
        try
        {
            using var rendered = image.Render();
            var (format, extension, pixelFormat) = ChoosePageFormat(settings.ColorMode, image.Metadata.Lossless);
            using var converted = pixelFormat == ImagePixelFormat.Unknown ? null : rendered.CopyWithPixelFormat(pixelFormat);
            var toSave = converted ?? rendered;
            var path = _store.WriteAtomically(extension,
                temp => toSave.Save(temp, format, new ImageSaveOptions { Quality = JpegQuality, PixelFormatHint = pixelFormat }));
            var dpi = rendered.HorizontalResolution > 1 ? (int)Math.Round(rendered.HorizontalResolution) : settings.Dpi;
            return new ScannedPage(path, rendered.Width, rendered.Height, dpi);
        }
        catch (Exception ex)
        {
            throw new ScanFailedException(ScanErrorKind.StorageError, ex);
        }
    }

    private async Task<ScanDevice> ResolveDeviceAsync(ScanDriverKind driver, string id, CancellationToken cancellationToken)
    {
        if (_devices.TryGetValue(Key(driver, id), out var cached))
        {
            return cached;
        }

        var devices = await GetDevicesAsync(driver, cancellationToken).ConfigureAwait(false);
        if (devices.Count == 0)
        {
            throw new ScanFailedException(ScanErrorKind.NoDevicesFound);
        }

        return _devices.TryGetValue(Key(driver, id), out var found)
            ? found
            : throw new ScanFailedException(ScanErrorKind.DeviceOffline);
    }

    private void EnsureDriver(ScanDriverKind driver)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!SupportedDrivers.Contains(driver))
        {
            throw new ScanFailedException(ScanErrorKind.DriverError);
        }

        if (driver == ScanDriverKind.Twain && !_workerReady && OperatingSystem.IsWindows())
        {
            // 64-bit süreçte TWAIN, 32-bit worker ile çalışır (NAPS2.Sdk.Worker.Win32, LGPL)
            _context.SetUpWin32Worker();
            _workerReady = true;
        }
    }

    private static string Key(ScanDriverKind driver, string id) => $"{driver}|{id}";

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _context.Dispose();
        _scanGate.Dispose();
    }
}
