using System.Diagnostics;
using System.Globalization;
using System.Text;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Ocr;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.Export.Tests;

/// <summary>
/// P006 performans ve kaynak ölçümü: YAPAY belgelerle (50/100/250 sayfa), yalnızca BILGESCAN_PERF_OUT ayarlıyken çalışır.
/// Yalnızca sayılar yazılır. Çalışma kümesi tepe değeri 50 ms aralıkla örneklenir (süreç genelinde; testler tek süreçte
/// sırayla koşar). Çıktı: bellek (MB), CPU (işlemci süresi/duvar süresi), geçici dosya artığı.
/// Synthetic-document measurement (50/100/250 pages); numbers only.
/// </summary>
public class PerformanceMeasureTests
{
    private sealed class Meter : IDisposable
    {
        private readonly Process _process = Process.GetCurrentProcess();
        private readonly Stopwatch _wall = Stopwatch.StartNew();
        private readonly TimeSpan _cpu0;
        private readonly Thread _thread;
        private volatile bool _stop;
        private long _peak;
        private readonly long _start;

        public Meter()
        {
            _process.Refresh();
            _cpu0 = _process.TotalProcessorTime;
            _start = _process.WorkingSet64;
            _peak = _start;
            _thread = new Thread(() =>
            {
                while (!_stop)
                {
                    _process.Refresh();
                    _peak = Math.Max(_peak, _process.WorkingSet64);
                    Thread.Sleep(50);
                }
            }) { IsBackground = true };
            _thread.Start();
        }

        public string Stop()
        {
            _stop = true;
            _thread.Join();
            _process.Refresh();
            _peak = Math.Max(_peak, _process.WorkingSet64);
            var cpu = (_process.TotalProcessorTime - _cpu0).TotalMilliseconds;
            var wall = _wall.Elapsed.TotalMilliseconds;
            return string.Create(CultureInfo.InvariantCulture,
                $"sure-ms={wall:F0} cpu-ms={cpu:F0} cpu-cekirdek={(wall > 0 ? cpu / wall : 0):F2} tepe-MB={_peak / 1048576} artis-MB={(_peak - _start) / 1048576}");
        }

        public void Dispose() => _stop = true;
    }

    private static int FilesLeft(string dir) => Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Count() : 0;

    [Fact]
    public async Task Measure_synthetic_documents_of_50_100_and_250_pages()
    {
        var outPath = Environment.GetEnvironmentVariable("BILGESCAN_PERF_OUT");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(outPath), "BILGESCAN_PERF_OUT ayarlı değil");
        var sizes = (Environment.GetEnvironmentVariable("BILGESCAN_PERF_SIZES") ?? "50,100,250")
            .Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        var ct = TestContext.Current.CancellationToken;
        var work = TestPages.NewDir("perf");
        var sb = new StringBuilder();
        void Line(string text)
        {
            sb.AppendLine(text);
            File.WriteAllText(outPath!, sb.ToString());
        }

        // 6 farklı gerçekçi boyutlu sayfa (1654×2339, 200 DPI) döngüyle tekrarlanır
        var distinct = Enumerable.Range(1, 6).Select(i => TestPages.ColorJpeg(work, $"s{i}.jpg", 1654, 2339, 200, i)).ToList();
        Line(string.Create(CultureInfo.InvariantCulture, $"sayfa-dosya-KB={distinct.Average(f => new FileInfo(f).Length) / 1024:F0} cekirdek={Environment.ProcessorCount}"));
        var recognizer = TesseractLocator.TryCreate(TestPages.Context, Path.Combine(work, "ocr"));

        foreach (var n in sizes)
        {
            var pages = Enumerable.Range(0, n)
                .Select(i => new ExportPage(distinct[i % distinct.Count], 1654, 2339, 200, 0, null)).ToList();
            var tmp = Path.Combine(work, "w" + n);
            var exporter = new Naps2DocumentExporter(TestPages.Context, tmp, recognizer);

            // A: Dengeli kayıt (akışlı + yeniden örnekleme)
            var balanced = Path.Combine(work, $"dengeli-{n}.pdf");
            using (var m = new Meter())
            {
                var r = await exporter.ExportPdfAsync(pages, balanced, new PdfExportOptions(PdfQualityProfile.Balanced), null, ct);
                Line($"[{n}] pdf-dengeli {m.Stop()} pdf-MB={r.OutputBytes / 1048576} gecici-dosya={FilesLeft(tmp)}");
            }

            // B: Yüksek kalite (kaynak aynen, saf akış)
            using (var m = new Meter())
            {
                var r = await exporter.ExportPdfAsync(pages, Path.Combine(work, $"yuksek-{n}.pdf"), new PdfExportOptions(PdfQualityProfile.High), null, ct);
                Line($"[{n}] pdf-yuksek {m.Stop()} pdf-MB={r.OutputBytes / 1048576} gecici-dosya={FilesLeft(tmp)}");
            }

            // C: PDF içe aktarma (sayfa başına önizleme + vektör sayfa dosyası)
            var store = new SessionPageStore(Path.Combine(work, "oturum" + n));
            var importer = new Naps2DocumentImporter(TestPages.Context, store);
            var imported = new List<ImportedPage>();
            using (var m = new Meter())
            {
                await foreach (var page in importer.ImportAsync(balanced, null, ct))
                {
                    imported.Add(page);
                }

                Line($"[{n}] pdf-ice-aktar {m.Stop()} sayfa={imported.Count} oturum-MB={DirSize(store.SessionDirectory) / 1048576}");
            }

            // D: İçe aktarılmış (vektör) sayfalı belgeyi PDF'e yaz — OI-30
            var vectorPages = imported.Select(p => new ExportPage(p.ImagePath, p.PixelWidth, p.PixelHeight, p.Dpi, 0, p.VectorPdfPath)).ToList();
            using (var m = new Meter())
            {
                var r = await exporter.ExportPdfAsync(vectorPages, Path.Combine(work, $"vektor-{n}.pdf"), new PdfExportOptions(PdfQualityProfile.High), null, ct);
                Line($"[{n}] vektor-sayfali-pdf {m.Stop()} pdf-MB={r.OutputBytes / 1048576} gecici-dosya={FilesLeft(tmp)}");
            }

            // D2: Gerçek metin/vektör PDF (elle yazılmış, sayfa başına ~40 satır metin + çizgiler) içe aktarma ve yazma — OI-30
            var vectorSource = Path.Combine(work, $"metin-{n}.pdf");
            WriteTextPdf(vectorSource, n);
            var vstore = new SessionPageStore(Path.Combine(work, "voturum" + n));
            var vimporter = new Naps2DocumentImporter(TestPages.Context, vstore);
            var vimported = new List<ImportedPage>();
            using (var m = new Meter())
            {
                await foreach (var page in vimporter.ImportAsync(vectorSource, null, ct))
                {
                    vimported.Add(page);
                }

                Line($"[{n}] metin-pdf-ice-aktar {m.Stop()} sayfa={vimported.Count} vektor-sayfa={vimported.Count(p => p.VectorPdfPath is not null)} oturum-MB={DirSize(vstore.SessionDirectory) / 1048576}");
            }

            var realVector = vimported.Select(p => new ExportPage(p.ImagePath, p.PixelWidth, p.PixelHeight, p.Dpi, 0, p.VectorPdfPath)).ToList();
            using (var m = new Meter())
            {
                var r = await exporter.ExportPdfAsync(realVector, Path.Combine(work, $"metin-cikti-{n}.pdf"), new PdfExportOptions(PdfQualityProfile.High), null, ct);
                Line($"[{n}] metin-pdf-yaz {m.Stop()} pdf-KB={r.OutputBytes / 1024} gecici-dosya={FilesLeft(tmp)}");
            }

            // D3: karışık belge: 1 vektör sayfa + (n-1) raster sayfa (tek vektör sayfa tüm yolu NAPS2'ye çevirir mi?)
            var mixed = new List<ExportPage>(pages);
            mixed[0] = realVector[0];
            using (var m = new Meter())
            {
                var r = await exporter.ExportPdfAsync(mixed, Path.Combine(work, $"karisik-{n}.pdf"), new PdfExportOptions(PdfQualityProfile.High), null, ct);
                Line($"[{n}] karisik-1-vektor+{n - 1}-raster {m.Stop()} pdf-MB={r.OutputBytes / 1048576} gecici-dosya={FilesLeft(tmp)}");
            }

            vstore.Dispose();

            // E: Dışa aktarma sırasında iptal: durma süresi ve artık
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(300);
                var sw = Stopwatch.StartNew();
                var cancelled = false;
                try
                {
                    await exporter.ExportPdfAsync(pages, Path.Combine(work, $"iptal-{n}.pdf"), new PdfExportOptions(PdfQualityProfile.Balanced), null, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                }
                catch (ExportFailedException e) when (e.Kind == ExportErrorKind.Cancelled)
                {
                    cancelled = true;
                }

                var before = GC.GetTotalMemory(forceFullCollection: true);
                Line($"[{n}] iptal durma-ms={sw.ElapsedMilliseconds} iptal-edildi={cancelled} hedef-var={File.Exists(Path.Combine(work, $"iptal-{n}.pdf"))} gecici-dosya={FilesLeft(tmp)} yigin-MB={before / 1048576}");
            }

            // F: Görüntü iyileştirme (gri + eğrilik) — en çok 50 sayfa
            var enhancer = new Naps2ImageEnhancer(TestPages.Context, new SessionPageStore(Path.Combine(work, "iyi" + n)));
            var enhanceCount = Math.Min(n, 50);
            using (var m = new Meter())
            {
                for (var i = 0; i < enhanceCount; i++)
                {
                    await enhancer.EnhanceAsync(distinct[i % distinct.Count], 200, new EnhanceOptions(Mode: EnhanceColorMode.Grayscale, Deskew: true), ct);
                }

                Line($"[{n}] iyilestirme({enhanceCount} sayfa) {m.Stop()}");
            }

            // G: OCR — en çok 50 sayfa (doğrusal ölçeklenir)
            if (recognizer?.Availability.Supports(OcrLanguage.TurkishEnglish) == true)
            {
                var ocrPages = pages.Take(Math.Min(n, 50)).ToList();
                using var m = new Meter();
                var r = await exporter.ExportPdfAsync(ocrPages, Path.Combine(work, $"ocr-{n}.pdf"),
                    new PdfExportOptions(PdfQualityProfile.Balanced, new OcrOptions(OcrLanguage.TurkishEnglish)), null, ct);
                Line($"[{n}] ocr({ocrPages.Count} sayfa) {m.Stop()} ocr-sayfa={r.OcrPages} basarisiz={r.OcrFailedPages} gecici-dosya={FilesLeft(tmp)}");
            }
            else
            {
                Line($"[{n}] ocr ATLANDI: bileşen yok");
            }

            store.Dispose();
            GC.Collect();
        }

        Line("SONUC: TAMAM");
    }

    /// <summary>Gerçek metin ve çizgi içeren, bağımsız (Helvetica, gömülü yazı tipi yok) çok sayfalı küçük bir PDF.</summary>
    private static void WriteTextPdf(string path, int pageCount)
    {
        var objects = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>", "" };
        var kids = new StringBuilder();
        for (var i = 0; i < pageCount; i++)
        {
            var pageId = 3 + (i * 2);
            kids.Append(CultureInfo.InvariantCulture, $"{pageId} 0 R ");
            var content = new StringBuilder("BT /F1 10 Tf 40 800 Td 12 TL\n");
            for (var line = 0; line < 60; line++)
            {
                content.Append(CultureInfo.InvariantCulture, $"(Sayfa {i + 1} satir {line + 1}: ornek metin ornek metin ornek metin) Tj T*\n");
            }

            content.Append("ET\n40 40 515 2 re f\n");
            objects.Add(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> /Contents {pageId + 1} 0 R >>"));
            objects.Add(string.Create(CultureInfo.InvariantCulture, $"<< /Length {content.Length} >>\nstream\n{content}endstream"));
        }

        objects[1] = string.Create(CultureInfo.InvariantCulture, $"<< /Type /Pages /Kids [{kids}] /Count {pageCount} >>");
        using var stream = File.Create(path);
        using var writer = new StreamWriter(stream, Encoding.Latin1);
        writer.NewLine = "\n";
        writer.Write("%PDF-1.4\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            writer.Flush();
            offsets.Add(stream.Position);
            writer.Write(string.Create(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n"));
        }

        writer.Flush();
        var xref = stream.Position;
        writer.Write(string.Create(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n"));
        foreach (var offset in offsets)
        {
            writer.Write(string.Create(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n"));
        }

        writer.Write(string.Create(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
    }

    private static long DirSize(string dir) =>
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
}
