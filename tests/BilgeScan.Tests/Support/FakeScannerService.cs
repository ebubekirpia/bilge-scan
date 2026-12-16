using System.Runtime.CompilerServices;
using BilgeScan.Core.Scanning;

namespace BilgeScan.Tests.Support;

/// <summary>
/// YALNIZCA TESTLER İÇİN SİMÜLASYON tarayıcı: arayüz akışını (canlı sayfa ekleme, iptal, hata, tek tarama)
/// fiziksel cihaz olmadan doğrular. Uygulamada asla kullanılmaz; raporlarda "simülasyon testi" olarak ayrılır.
/// TEST-ONLY simulated scanner used to verify the UI flow without hardware. Never used by the app.
/// </summary>
internal sealed class FakeScannerService : IScannerService
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bilgescan-fake-scan", Guid.NewGuid().ToString("N"));
    private int _active;

    public FakeScannerService(params ScanDeviceInfo[] devices)
    {
        Directory.CreateDirectory(_dir);
        foreach (var d in devices)
        {
            DevicesByDriver.TryAdd(d.Driver, []);
            DevicesByDriver[d.Driver].Add(d);
        }
    }

    public IReadOnlyList<ScanDriverKind> SupportedDrivers { get; } =
        [ScanDriverKind.Wia, ScanDriverKind.Twain, ScanDriverKind.Escl];

    public Dictionary<ScanDriverKind, List<ScanDeviceInfo>> DevicesByDriver { get; } = [];

    public HashSet<ScanDriverKind> FailingDrivers { get; } = [];

    public ScanDeviceCapabilities? Capabilities { get; set; }

    public int PagesPerScan { get; set; } = 3;

    /// <summary>Bu kadar sayfadan sonra hata fırlat / throw after this many pages.</summary>
    public (int AfterPages, ScanErrorKind Kind)? Failure { get; set; }

    /// <summary>Her sayfadan önce beklenir (zamanlama kontrolü) / awaited before every page.</summary>
    public Func<int, CancellationToken, Task>? BeforePage { get; set; }

    public bool ReportProgress { get; set; }

    public int ScanCalls { get; private set; }

    public int MaxConcurrentScans { get; private set; }

    public List<ScanSettings> ScannedWith { get; } = [];

    public IReadOnlyList<string> SourceImages { get; set; } = TestHelpers.CreateDemoPages(3);

    /// <summary>Taranan sayfaların yazıldığı klasör (P018A testleri için yol önceden hesaplanabilsin diye) / the folder scanned pages are written to.</summary>
    public string Dir => _dir;

    public Task<IReadOnlyList<ScanDeviceInfo>> GetDevicesAsync(ScanDriverKind driver, CancellationToken cancellationToken)
    {
        if (FailingDrivers.Contains(driver))
        {
            throw new ScanFailedException(ScanErrorKind.DriverError);
        }

        IReadOnlyList<ScanDeviceInfo> list = DevicesByDriver.TryGetValue(driver, out var l) ? l.ToList() : [];
        return Task.FromResult(list);
    }

    public Task<ScanDeviceCapabilities?> GetCapabilitiesAsync(ScanDeviceInfo device, CancellationToken cancellationToken) =>
        Task.FromResult(Capabilities);

    public async IAsyncEnumerable<ScannedPage> ScanAsync(
        ScanSettings settings, IProgress<ScanProgress>? progress, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ScanCalls++;
        ScannedWith.Add(settings);
        MaxConcurrentScans = Math.Max(MaxConcurrentScans, Interlocked.Increment(ref _active));
        try
        {
            for (var i = 1; i <= PagesPerScan; i++)
            {
                if (Failure is { } f && i > f.AfterPages)
                {
                    throw new ScanFailedException(f.Kind);
                }

                progress?.Report(new ScanProgress(i, ReportProgress ? 0.5 : 0));
                if (BeforePage is not null)
                {
                    await BeforePage(i, cancellationToken).ConfigureAwait(true);
                }
                else
                {
                    await Task.Yield();
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    yield break;
                }

                var source = SourceImages[(i - 1) % SourceImages.Count];
                var target = Path.Combine(_dir, $"scan-{ScanCalls}-{i}.png");
                File.Copy(source, target, overwrite: true);
                yield return new ScannedPage(target, 1240, 1754, settings.Dpi);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }
}
