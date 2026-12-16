using System.Diagnostics;
using System.Globalization;
using System.Text;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.Export.Tests;

/// <summary>
/// P007A-R1 (OI-30) önce/sonra bellek ölçümü: YAPAY karışık belge (n-1 raster + 1 vektör sayfa), yalnızca
/// BILGESCAN_MIXED_OUT ayarlıyken. BILGESCAN_MIXED_MODE=naps2 eski yolu, =stream yeni yolu ölçer (ayrı süreçlerde koşulmalı).
/// Yalnızca sayılar yazılır. BILGESCAN_SAMPLE_DIR ayarlıysa küçük örnek çıktılar bağımsız okuyucularla bakılmak üzere bırakılır.
/// </summary>
public class MixedMemoryMeasureTests
{
    [Fact]
    public async Task Measure_mixed_document_export()
    {
        var outPath = Environment.GetEnvironmentVariable("BILGESCAN_MIXED_OUT");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(outPath), "BILGESCAN_MIXED_OUT ayarlı değil");
        var mode = Environment.GetEnvironmentVariable("BILGESCAN_MIXED_MODE") ?? "stream";
        var sizes = (Environment.GetEnvironmentVariable("BILGESCAN_PERF_SIZES") ?? "50,100,250")
            .Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        var work = TestPages.NewDir("mixed-measure");
        var distinct = Enumerable.Range(1, 6).Select(i => TestPages.ColorJpeg(work, $"s{i}.jpg", 1654, 2339, 200, i)).ToList();
        var vector = VectorStreamingTests.TextPdf(Path.Combine(work, "v.pdf"), "Sayfa");
        var sb = new StringBuilder();
        foreach (var n in sizes)
        {
            var pages = Enumerable.Range(0, n)
                .Select(i => new ExportPage(distinct[i % distinct.Count], 1654, 2339, 200, 0, null)).ToList();
            pages[0] = new ExportPage(distinct[0], 1654, 2339, 200, 0, vector);
            var exporter = new Naps2DocumentExporter(TestPages.Context, Path.Combine(work, "w" + n))
            {
                StreamVectorPages = mode != "naps2",
            };
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var process = Process.GetCurrentProcess();
            process.Refresh();
            var start = process.WorkingSet64;
            var peak = start;
            var stop = false;
            var sampler = new Thread(() =>
            {
                while (!stop)
                {
                    process.Refresh();
                    peak = Math.Max(peak, process.WorkingSet64);
                    Thread.Sleep(25);
                }
            }) { IsBackground = true };
            sampler.Start();
            var wall = Stopwatch.StartNew();
            var target = Path.Combine(work, $"karisik-{n}.pdf");
            var failed = string.Empty;
            long bytes = 0;
            try
            {
                var result = await exporter.ExportPdfAsync(pages, target, new PdfExportOptions(PdfQualityProfile.High), null,
                    TestContext.Current.CancellationToken);
                bytes = result.OutputBytes;
            }
            catch (ExportFailedException ex)
            {
                failed = " hata=" + ex.Kind;
            }

            wall.Stop();
            stop = true;
            sampler.Join();
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"[{n}] mod={mode} sure-ms={wall.ElapsedMilliseconds} baslangic-MB={start / 1048576} tepe-MB={peak / 1048576} artis-MB={(peak - start) / 1048576} pdf-MB={bytes / 1048576}{failed}"));
            File.WriteAllText(outPath!, sb.ToString());
            if (Environment.GetEnvironmentVariable("BILGESCAN_SAMPLE_DIR") is { Length: > 0 } sample && n <= 60 && failed.Length == 0)
            {
                Directory.CreateDirectory(sample);
                File.Copy(target, Path.Combine(sample, $"karisik-{mode}-{n}.pdf"), overwrite: true);
            }

            File.Delete(target);
        }

        File.AppendAllText(outPath!, "SONUC: TAMAM\n");
    }
}
