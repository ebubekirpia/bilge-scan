using System.Diagnostics;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.Export.Tests;

/// <summary>
/// PDF üretim ölçümü: 1/10/50/100/250 sayfa; süre, tepe bellek (çalışma kümesi), çıktı boyutu. Kaynak: A4 300 DPI
/// renkli JPEG (kalite 92) ve A4 300 DPI 1 bit PNG dönüşümlü; 250 sayfalık ölçümde her 4 sayfadan biri döndürülmüş.
/// Sonuçlar %TEMP%\bilgescan-p004-performans.txt dosyasına yazılır.
/// PDF generation measurements; results are written to a temp file.
/// </summary>
public class PerformanceTests
{
    private static readonly Lazy<(string Color, string Bw, string Dir)> _sources = new(() =>
    {
        var dir = TestPages.NewDir("perf");
        return (TestPages.ColorJpeg(dir, "renkli.jpg", 2480, 3508, 300), TestPages.BwPng(dir, "sb.png", 2480, 3508, 300), dir);
    });

    [Theory]
    [InlineData(1, false)]
    [InlineData(10, false)]
    [InlineData(50, false)]
    [InlineData(100, false)]
    [InlineData(250, false)]
    [InlineData(250, true)]
    public async Task Pdf_generation_time_memory_and_size(int count, bool withRotation)
    {
        // Temiz bellek ölçümü için tek durum ayrı süreçte çalıştırılabilir / run one case per process for clean memory
        var only = Environment.GetEnvironmentVariable("BILGESCAN_PERF_CASE");
        if (only is not null && only != FormattableString.Invariant($"{count},{withRotation}"))
        {
            return;
        }

        var (color, bw, dir) = _sources.Value;
        var pages = Enumerable.Range(0, count).Select(i => new ExportPage(i % 2 == 0 ? color : bw, 2480, 3508, 300,
            withRotation && i % 4 == 1 ? 90 : 0)).ToList();
        var target = Path.Combine(dir, $"olcum-{count}-{withRotation}.pdf");
        var exporter = new Naps2DocumentExporter(TestPages.Context, Path.Combine(dir, "work"));

        GC.Collect();
        GC.WaitForPendingFinalizers();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var baseline = process.WorkingSet64;
        var peak = baseline;
        var sampler = new Timer(_ =>
        {
            process.Refresh();
            peak = Math.Max(peak, process.WorkingSet64);
        }, null, 0, 20);
        var watch = Stopwatch.StartNew();
        await exporter.ExportPdfAsync(pages, target, null, TestContext.Current.CancellationToken);
        watch.Stop();
        process.Refresh();
        peak = Math.Max(peak, process.WorkingSet64);
        await sampler.DisposeAsync(); // doğrulama okuması ölçüme girmez / the check below is not measured
        var measuredPeak = peak;

        var size = new FileInfo(target).Length;
        var engine = Naps2DocumentExporter.CanStream(pages) ? "akışlı" : "NAPS2";
        Assert.Equal(count, PdfInspector.Read(target).Count);
        var line = FormattableString.Invariant(
            $"{Environment.OSVersion.Platform} {TestPages.Context.GetType().Name} {engine} | {count} sayfa{(withRotation ? " (her 4'ten 1'i döndürülmüş)" : string.Empty)}: {watch.ElapsedMilliseconds} ms, tepe bellek {measuredPeak / 1048576.0:F0} MB (başlangıç {baseline / 1048576.0:F0} MB), çıktı {size / 1048576.0:F1} MB, kaynak renkli JPEG {new FileInfo(color).Length / 1024} KB + 1 bit PNG {new FileInfo(bw).Length / 1024} KB");
        File.AppendAllText(Path.Combine(Path.GetTempPath(), "bilgescan-p004-performans.txt"), line + Environment.NewLine);
        File.Delete(target);
    }
}
