using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using BilgeScan.Core.Scanning;
using BilgeScan.Infrastructure.Naps2;
using BilgeScan.Infrastructure.Storage;
using NAPS2.Images;

namespace BilgeScan.ScanProbe;

/// <summary>
/// Kullanım / usage:
///   BilgeScan.ScanProbe --cikis &lt;klasör&gt;                       → cihaz algılama + görüntü motoru testleri
///   BilgeScan.ScanProbe --cikis &lt;klasör&gt; --tara wia &lt;cihazId&gt; [--dpi 300] [--renk Color] [--kaynak Flatbed]
///                       [--kagit A4] [--iptal-sonra-ms 1500]
/// Rapor: rapor.json + rapor.txt. Belge içeriği hiçbir yere gönderilmez; taranan sayfalar yalnızca çıktı klasörüne yazılır.
/// </summary>
internal static class Program
{
    private static readonly StringBuilder _log = new();
    private static readonly JsonSerializerOptions _json = new() { WriteIndented = true };

    private static async Task<int> Main(string[] args)
    {
        var output = Arg(args, "--cikis") ?? Path.Combine(Environment.CurrentDirectory, "scanprobe");
        Directory.CreateDirectory(output);
        var report = new Dictionary<string, object?>
        {
            ["zaman"] = DateTimeOffset.Now.ToString("s", CultureInfo.InvariantCulture),
            ["os"] = Environment.OSVersion.VersionString,
            ["surec64"] = Environment.Is64BitProcess,
            ["naps2"] = Naps2SdkInfo.PackageVersion,
        };
        var exit = 0;
        try
        {
            var context = ImageContextFactory.CreateForCurrentPlatform()
                          ?? throw new PlatformNotSupportedException("Bu platformda görüntü bağlamı yok");
            report["goruntuMotoru"] = TestImageEngine(context, output);

            using var store = new SessionPageStore(Path.Combine(output, "oturum"));
            using var service = new Naps2ScannerService(context, store, ScanDriverCatalog.CurrentPlatform);
            report["cihazlar"] = await DetectAsync(service).ConfigureAwait(false);

            var scanIndex = Array.IndexOf(args, "--tara");
            if (scanIndex >= 0 && scanIndex + 2 < args.Length)
            {
                var result = await ScanAsync(service, args, scanIndex, output).ConfigureAwait(false);
                report["tarama"] = result;
                if (result.TryGetValue("hata", out var err) && err is not null)
                {
                    exit = 3;
                }
            }
        }
        catch (Exception ex)
        {
            report["hata"] = ex.GetType().Name + ": " + ex.Message;
            Log("HATA " + ex);
            exit = 2;
        }

        report["kod"] = exit;
        var json = JsonSerializer.Serialize(report, _json);
        await File.WriteAllTextAsync(Path.Combine(output, "rapor.json"), json).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(output, "rapor.txt"), _log.ToString()).ConfigureAwait(false);
        Console.WriteLine(json);
        return exit;
    }

    /// <summary>OI-01: görüntü oluştur, PNG/JPEG yaz, geri oku (gerçek çalışma zamanı) / runtime engine check.</summary>
    private static Dictionary<string, object?> TestImageEngine(ImageContext context, string output)
    {
        var r = new Dictionary<string, object?> { ["tur"] = context.GetType().Name };
        var watch = Stopwatch.StartNew();
        using (var image = context.Create(2480, 3508, ImagePixelFormat.RGB24))
        {
            image.SetResolution(300, 300);
            var png = Path.Combine(output, "motor-testi.png");
            var jpg = Path.Combine(output, "motor-testi.jpg");
            image.Save(png, ImageFileFormat.Png, new ImageSaveOptions());
            image.Save(jpg, ImageFileFormat.Jpeg, new ImageSaveOptions { Quality = Naps2ScannerService.JpegQuality });
            using var back = context.Load(jpg);
            r["olusturKaydetOku"] = $"{back.Width}x{back.Height} @ {back.HorizontalResolution:0} DPI";
            r["pngBayt"] = new FileInfo(png).Length;
            r["jpgBayt"] = new FileInfo(jpg).Length;
        }

        r["sureMs"] = watch.ElapsedMilliseconds;
        Log($"Görüntü motoru {context.GetType().Name}: {r["olusturKaydetOku"]} ({watch.ElapsedMilliseconds} ms)");
        return r;
    }

    private static async Task<List<Dictionary<string, object?>>> DetectAsync(Naps2ScannerService service)
    {
        var list = new List<Dictionary<string, object?>>();
        foreach (var driver in service.SupportedDrivers)
        {
            var entry = new Dictionary<string, object?> { ["surucu"] = driver.ToString() };
            var watch = Stopwatch.StartNew();
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(driver == ScanDriverKind.Escl ? 15 : 60));
                var devices = await service.GetDevicesAsync(driver, cts.Token).ConfigureAwait(false);
                var items = new List<Dictionary<string, object?>>();
                foreach (var d in devices)
                {
                    var item = new Dictionary<string, object?> { ["ad"] = d.Name, ["id"] = d.Id, ["uri"] = d.ConnectionUri };
                    try
                    {
                        using var capsCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                        var caps = await service.GetCapabilitiesAsync(d, capsCts.Token).ConfigureAwait(false);
                        item["yetenekler"] = caps is null ? null : new Dictionary<string, object?>
                        {
                            ["kaynak"] = caps.PaperSources.Select(s => s.ToString()).ToList(),
                            ["dpi"] = caps.Dpis,
                            ["renk"] = caps.ColorModes.Select(c => c.ToString()).ToList(),
                            ["kagit"] = caps.PaperSizes.Select(p => p.ToString()).ToList(),
                            ["uretici"] = caps.Manufacturer,
                            ["model"] = caps.Model,
                        };
                    }
                    catch (Exception ex)
                    {
                        item["yetenekHatasi"] = Describe(ex);
                    }

                    items.Add(item);
                    Log($"{driver}: {d.Name} [{d.Id}]");
                }

                entry["cihazlar"] = items;
            }
            catch (Exception ex)
            {
                entry["hata"] = Describe(ex);
                Log($"{driver}: HATA {Describe(ex)}");
            }

            entry["sureMs"] = watch.ElapsedMilliseconds;
            list.Add(entry);
        }

        return list;
    }

    private static async Task<Dictionary<string, object?>> ScanAsync(
        Naps2ScannerService service, string[] args, int index, string output)
    {
        var driver = Enum.Parse<ScanDriverKind>(args[index + 1], ignoreCase: true);
        var settings = new ScanSettings
        {
            Driver = driver,
            DeviceId = args[index + 2],
            Dpi = int.Parse(Arg(args, "--dpi") ?? "300", CultureInfo.InvariantCulture),
            ColorMode = Enum.Parse<ColorModeKind>(Arg(args, "--renk") ?? "Color", ignoreCase: true),
            PaperSource = Enum.Parse<PaperSourceKind>(Arg(args, "--kaynak") ?? "Flatbed", ignoreCase: true),
            PaperSize = Enum.Parse<PaperSizeKind>(Arg(args, "--kagit") ?? "A4", ignoreCase: true),
        };
        var r = new Dictionary<string, object?> { ["ayarlar"] = settings.ToString() };
        using var cts = new CancellationTokenSource();
        if (Arg(args, "--iptal-sonra-ms") is { } ms)
        {
            cts.CancelAfter(int.Parse(ms, CultureInfo.InvariantCulture));
            r["iptalMs"] = ms;
        }

        var process = Process.GetCurrentProcess();
        var peak = 0L;
        using var sampler = new Timer(_ =>
        {
            process.Refresh();
            peak = Math.Max(peak, process.WorkingSet64);
        }, null, 0, 100);
        var progressEvents = 0;
        var progress = new Progress<ScanProgress>(_ => Interlocked.Increment(ref progressEvents));
        var pages = new List<Dictionary<string, object?>>();
        var watch = Stopwatch.StartNew();
        try
        {
            await foreach (var page in service.ScanAsync(settings, progress, cts.Token).ConfigureAwait(false))
            {
                var target = Path.Combine(output, $"bilgescan-sayfa-{pages.Count + 1}{Path.GetExtension(page.ImagePath)}");
                File.Copy(page.ImagePath, target, overwrite: true);
                pages.Add(new Dictionary<string, object?>
                {
                    ["dosya"] = Path.GetFileName(target),
                    ["boyut"] = $"{page.PixelWidth}x{page.PixelHeight}",
                    ["dpi"] = page.Dpi,
                    ["bayt"] = new FileInfo(target).Length,
                    ["ms"] = watch.ElapsedMilliseconds,
                });
                Log($"Sayfa {pages.Count}: {page.PixelWidth}x{page.PixelHeight} @ {page.Dpi} ({watch.ElapsedMilliseconds} ms)");
            }

            r["iptalEdildi"] = cts.IsCancellationRequested;
        }
        catch (Exception ex)
        {
            r["hata"] = Describe(ex);
            Log("Tarama hatası: " + Describe(ex));
        }

        r["sureMs"] = watch.ElapsedMilliseconds;
        r["sayfalar"] = pages;
        r["ilerlemeOlayi"] = progressEvents;
        process.Refresh();
        r["tepeBellekMB"] = Math.Round(Math.Max(peak, process.WorkingSet64) / 1048576.0, 1);
        return r;
    }

    private static string Describe(Exception ex) => ex is ScanFailedException sf
        ? $"{sf.Kind} ({sf.InnerException?.GetType().Name}: {sf.InnerException?.Message})"
        : $"{ex.GetType().Name}: {ex.Message}";

    private static string? Arg(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static void Log(string line) => _log.AppendLine(line);
}
