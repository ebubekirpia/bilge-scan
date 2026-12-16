using System.Diagnostics;
using System.Globalization;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.Export.Tests;

/// <summary>
/// P007A-R1 (OI-38) yalıtılmış bellek ölçümü: her senaryo ayrı süreçte (BILGESCAN_MEM_SCENARIO = enhance | import),
/// YAPAY belgelerle, yalnızca BILGESCAN_MEM_OUT ayarlıyken. Önceki ölçümlerin artığı (yönetilen yığın büyümesi) sonuca
/// karışmaz. Yalnızca sayılar yazılır.
/// </summary>
public class MemoryScenarioMeasureTests
{
    private sealed class Sampler : IDisposable
    {
        private readonly Process _process = Process.GetCurrentProcess();
        private readonly Thread _thread;
        private volatile bool _stop;
        private long _peak;
        public long Start { get; }

        public Sampler()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            _process.Refresh();
            Start = _peak = _process.WorkingSet64;
            _thread = new Thread(() =>
            {
                while (!_stop)
                {
                    _process.Refresh();
                    _peak = Math.Max(_peak, _process.WorkingSet64);
                    Thread.Sleep(25);
                }
            }) { IsBackground = true };
            _thread.Start();
        }

        public (long Peak, long End) Stop()
        {
            _stop = true;
            _thread.Join();
            _process.Refresh();
            return (_peak, _process.WorkingSet64);
        }

        public void Dispose() => _stop = true;
    }

    [Fact]
    public async Task Measure_isolated_scenario()
    {
        var outPath = Environment.GetEnvironmentVariable("BILGESCAN_MEM_OUT");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(outPath), "BILGESCAN_MEM_OUT ayarlı değil");
        var scenario = Environment.GetEnvironmentVariable("BILGESCAN_MEM_SCENARIO") ?? "enhance";
        var sizes = (Environment.GetEnvironmentVariable("BILGESCAN_PERF_SIZES") ?? "50,100,250")
            .Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        var ct = TestContext.Current.CancellationToken;
        var work = TestPages.NewDir("mem-" + scenario);
        var distinct = Enumerable.Range(1, 6).Select(i => TestPages.ColorJpeg(work, $"s{i}.jpg", 1654, 2339, 200, i)).ToList();
        var lines = new List<string>();
        foreach (var n in sizes)
        {
            // Hazırlık (ölçüme girmez): n sayfalık PDF
            var pages = Enumerable.Range(0, n).Select(i => new ExportPage(distinct[i % distinct.Count], 1654, 2339, 200, 0)).ToList();
            var pdf = Path.Combine(work, $"kaynak-{n}.pdf");
            await new Naps2DocumentExporter(TestPages.Context, Path.Combine(work, "hw" + n))
                .ExportPdfAsync(pages, pdf, new PdfExportOptions(PdfQualityProfile.High), null, ct);
            GC.Collect();

            var wall = Stopwatch.StartNew();
            using var sampler = new Sampler();
            var detail = string.Empty;
            switch (scenario)
            {
                case "import":
                {
                    var store = new SessionPageStore(Path.Combine(work, "oturum" + n));
                    var importer = new Naps2DocumentImporter(TestPages.Context, store);
                    var count = 0;
                    await foreach (var _ in importer.ImportAsync(pdf, null, ct))
                    {
                        count++;
                    }

                    detail = $"sayfa={count} pdf-MB={new FileInfo(pdf).Length / 1048576}";
                    store.Dispose();
                    break;
                }

                case "enhance600":
                {
                    // 600 DPI A4 renkli tek sayfa (4961×7016): sayfa başına tepe bellek (belge boyutundan bağımsız)
                    var big = TestPages.ColorJpeg(work, "b600.jpg", 4961, 7016, 600, seed: 3);
                    var store = new SessionPageStore(Path.Combine(work, "iyi600" + n));
                    var enhancer = new Naps2ImageEnhancer(TestPages.Context, store);
                    for (var i = 0; i < 3; i++)
                    {
                        await enhancer.EnhanceAsync(big, 600, new EnhanceOptions(Mode: EnhanceColorMode.Grayscale, Deskew: true), ct);
                    }

                    detail = "sayfa=3 (600 DPI A4)";
                    break;
                }

                default:
                {
                    var store = new SessionPageStore(Path.Combine(work, "iyi" + n));
                    var enhancer = new Naps2ImageEnhancer(TestPages.Context, store);
                    var count = Math.Min(n, 50);
                    for (var i = 0; i < count; i++)
                    {
                        await enhancer.EnhanceAsync(distinct[i % distinct.Count], 200,
                            new EnhanceOptions(Mode: EnhanceColorMode.Grayscale, Deskew: true), ct);
                    }

                    detail = $"sayfa={count}";
                    break;
                }
            }

            wall.Stop();
            var (peak, end) = sampler.Stop();
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"[{n}] senaryo={scenario} {detail} sure-ms={wall.ElapsedMilliseconds} baslangic-MB={sampler.Start / 1048576} tepe-MB={peak / 1048576} artis-MB={(peak - sampler.Start) / 1048576} bitis-MB={end / 1048576}"));
            File.WriteAllLines(outPath!, lines);
            GC.Collect();
        }

        File.AppendAllText(outPath!, "SONUC: TAMAM\n");
    }
}
