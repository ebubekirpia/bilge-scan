using System.Globalization;
using System.Text;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Storage;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.Advanced;
using PdfSharpCore.Pdf.IO;

namespace BilgeScan.Export.Tests;

/// <summary>
/// P007A-R1 (OI-30): vektör/metin sayfa içeren belge artık NAPS2'nin belleği şişiren yoluna gitmez; vektör sayfalar akışlı
/// yazıcıya nesne nesne, baytı baytına kopyalanır. Metin, yön, ölçü, sıra, görünür açıklamalar ve raster sayfaların
/// yeniden kodlanmaması doğrulanır.
/// </summary>
public class VectorStreamingTests
{
    private static Naps2DocumentExporter Exporter(string dir) => new(TestPages.Context, Path.Combine(dir, "work"));

    /// <summary>Elle yazılmış, gerçek metin + açıklama içeren tek sayfalık PDF (PdfSharp'tan bağımsız).</summary>
    internal static string TextPdf(string path, string label, int sourceRotate = 0, bool lengthIndirect = false)
    {
        var content = $"BT /F1 14 Tf 60 780 Td ({label}) Tj ET\n60 700 400 2 re f\n";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842]{(sourceRotate != 0 ? $" /Rotate {sourceRotate}" : string.Empty)} " +
            "/Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R /Annots [6 0 R 7 0 R 8 0 R] /StructParents 0 >>",
            lengthIndirect
                ? $"<< /Length 9 0 R >>\nstream\n{content}endstream"
                : $"<< /Length {content.Length} >>\nstream\n{content}endstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Type /Annot /Subtype /Link /Rect [60 770 200 800] /P 3 0 R /A << /S /URI /URI (https://example.invalid/baglanti) >> >>",
            "<< /Type /Annot /Subtype /Link /Rect [60 740 200 760] /P 3 0 R /Dest [3 0 R /Fit] >>",
            "<< /Type /Annot /Subtype /Highlight /Rect [60 770 200 800] /QuadPoints [60 800 200 800 60 770 200 770] /C [1 1 0] /P 3 0 R /Popup 10 0 R >>",
        };
        if (lengthIndirect)
        {
            objects.Add(content.Length.ToString(CultureInfo.InvariantCulture));
        }

        using var stream = File.Create(path);
        using var writer = new StreamWriter(stream, Encoding.Latin1) { NewLine = "\n" };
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

        writer.Write(string.Create(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
        return path;
    }

    private static ExportPage Vector(string preview, string pdf, int rotation = 0) =>
        new(preview, 1240, 1754, 150, rotation, pdf);

    private static string ContentOf(PdfPage page)
    {
        var sb = new StringBuilder();
        foreach (var element in page.Contents.Elements)
        {
            if ((element as PdfReference)?.Value is PdfDictionary d && d.Stream is { } stream)
            {
                sb.Append(Encoding.Latin1.GetString(stream.UnfilteredValue)).Append('\n');
            }
        }

        return sb.ToString();
    }

    [Fact]
    public async Task Mixed_document_streams_vector_pages_without_changing_text_geometry_order_or_raster_bytes()
    {
        var dir = TestPages.NewDir("vecmix");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 2480, 3508, 300, seed: 1);
        var bw = TestPages.BwPng(dir, "bw.png", 2480, 3508, 300);
        var preview = TestPages.ColorJpeg(dir, "onizleme.jpg", 1240, 1754, 150, seed: 4);
        var v1 = TextPdf(Path.Combine(dir, "v1.pdf"), "Birinci vektor sayfa");
        var v2 = TextPdf(Path.Combine(dir, "v2.pdf"), "Ikinci vektor sayfa", sourceRotate: 90, lengthIndirect: true);
        // Importer'ın yaptığı gibi PdfSharp ile çıkarılmış tek sayfa / a page extracted by PdfSharp as the importer does
        var big = Path.Combine(dir, "buyuk.pdf");
        using (var doc = new PdfDocument())
        {
            doc.AddPage();
            doc.AddPage();
            doc.Save(big);
        }

        var v3 = Path.Combine(dir, "v3.pdf");
        Assert.True(PdfPageGeometry.TryExtractPage(big, 1, v3));
        var target = Path.Combine(dir, "Karışık.pdf");
        var pages = new List<ExportPage>
        {
            new(jpg, 2480, 3508, 300, 0), Vector(preview, v1), new(bw, 2480, 3508, 300, 0),
            Vector(preview, v2, rotation: 90), Vector(preview, v3, rotation: 270), new(jpg, 2480, 3508, 300, 180),
        };

        Assert.True(Naps2DocumentExporter.CanStreamMixed(pages));
        await Exporter(dir).ExportPdfAsync(pages, target, null, TestContext.Current.CancellationToken);

        if (Environment.GetEnvironmentVariable("BILGESCAN_SAMPLE_DIR") is { Length: > 0 } sample)
        {
            // Bağımsız okuyucularla (qpdf, poppler, PyMuPDF) karşılaştırma için eski ve yeni yolun çıktısı (yapay sayfalar)
            Directory.CreateDirectory(sample);
            File.Copy(target, Path.Combine(sample, "vecmix-stream.pdf"), overwrite: true);
            var old = new Naps2DocumentExporter(TestPages.Context, Path.Combine(dir, "work-eski")) { StreamVectorPages = false };
            await old.ExportPdfAsync(pages, Path.Combine(sample, "vecmix-naps2.pdf"), null, TestContext.Current.CancellationToken);
        }

        Assert.Equal(6, PdfInspector.Read(target).Count);
        var info = PdfInspector.Read(target);
        Assert.Equal([0, 0, 0, 180, 270, 180], info.Select(p => p.Rotate)); // vektör: kaynak + kullanıcı
        Assert.Equal((595, 842), ((int)Math.Round(info[1].WidthPt), (int)Math.Round(info[1].HeightPt)));
        Assert.Equal((595, 842), ((int)Math.Round(info[3].WidthPt), (int)Math.Round(info[3].HeightPt))); // kutu kaynakla aynı
        // Raster sayfalar yeniden kodlanmaz / raster pages are not re-encoded
        Assert.Equal(File.ReadAllBytes(jpg), info[0].Images.Single().Raw);
        Assert.Equal(1, info[2].Images.Single().BitsPerComponent);
        Assert.Equal(File.ReadAllBytes(jpg), info[5].Images.Single().Raw);

        using var output = PdfReader.Open(target, PdfDocumentOpenMode.Import);
        Assert.Contains("(Birinci vektor sayfa) Tj", ContentOf(output.Pages[1]), StringComparison.Ordinal);
        Assert.Contains("60 700 400 2 re f", ContentOf(output.Pages[1]), StringComparison.Ordinal);
        Assert.Contains("(Ikinci vektor sayfa) Tj", ContentOf(output.Pages[3]), StringComparison.Ordinal); // /Length dolaylı kaynak

        // Akışlı yazıcı kullanıldı (NAPS2 yolu değil) ve görünür açıklamalar korundu; hedefsiz bağlantı atıldı
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(target));
        Assert.Contains("/Producer (Bilge Scan)", text, StringComparison.Ordinal);
        Assert.Contains("https://example.invalid/baglanti", text, StringComparison.Ordinal);
        Assert.Contains("/Highlight", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/Dest", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/Popup", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/StructParents", text, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(dir, "*.bilgescan-tmp"));
    }

    [Fact]
    public async Task Output_of_a_mixed_document_can_be_imported_again_with_every_page()
    {
        var dir = TestPages.NewDir("vecrt");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150, seed: 1);
        var preview = TestPages.ColorJpeg(dir, "onizleme.jpg", 1240, 1754, 150, seed: 4);
        var v = TextPdf(Path.Combine(dir, "v.pdf"), "Sayfa");
        var target = Path.Combine(dir, "Karışık.pdf");
        await Exporter(dir).ExportPdfAsync([new(jpg, 1240, 1754, 150, 0), Vector(preview, v), new(jpg, 1240, 1754, 150, 90)],
            target, null, TestContext.Current.CancellationToken);

        var store = new SessionPageStore(Path.Combine(dir, "sessions"));
        store.EnsureCreated();
        var imported = new List<ImportedPage>();
        await foreach (var page in new Naps2DocumentImporter(TestPages.Context, store).ImportAsync(target, null,
                           TestContext.Current.CancellationToken))
        {
            imported.Add(page);
        }

        Assert.Equal(3, imported.Count);
        Assert.NotNull(imported[1].VectorPdfPath);
        store.Dispose();
    }

    [Fact]
    public void Only_readable_vector_sources_are_streamed()
    {
        var dir = TestPages.NewDir("veccan");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 200, 300, 150);
        var good = TextPdf(Path.Combine(dir, "iyi.pdf"), "A");
        Assert.True(Naps2DocumentExporter.CanStreamMixed([new ExportPage(jpg, 200, 300, 150, 0), Vector(jpg, good)]));

        Assert.False(Naps2DocumentExporter.CanStreamMixed([Vector(jpg, Path.Combine(dir, "yok.pdf"))]));
        var broken = Path.Combine(dir, "bozuk.pdf");
        File.WriteAllBytes(broken, File.ReadAllBytes(good)[..400]);
        Assert.False(Naps2DocumentExporter.CanStreamMixed([Vector(jpg, broken)]));
        Assert.False(Naps2DocumentExporter.CanStreamMixed([Vector(jpg, Encrypted(dir, good))]));
        File.WriteAllText(Path.Combine(dir, "x.pdf"), "pdf değil");
        Assert.False(Naps2DocumentExporter.CanStreamMixed([Vector(jpg, Path.Combine(dir, "x.pdf"))]));
    }

    /// <summary>Şifreli işaretli kopya: akışlı yol desteklemez, NAPS2 yoluna geçilir / encrypted marker: unsupported.</summary>
    internal static string Encrypted(string dir, string source)
    {
        var path = Path.Combine(dir, "sifreli.pdf");
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(source)).Replace("trailer\n<<", "trailer\n<< /Encrypt << >>", StringComparison.Ordinal);
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(text));
        return path;
    }

    [Fact]
    public async Task Verification_catches_a_wrong_rotation_in_a_streamed_document()
    {
        var dir = TestPages.NewDir("vecver");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var v = TextPdf(Path.Combine(dir, "v.pdf"), "Sayfa", sourceRotate: 90);
        var target = Path.Combine(dir, "x.pdf");
        var pages = new List<ExportPage> { new(jpg, 1240, 1754, 150, 90), Vector(jpg, v, rotation: 90) };
        await Exporter(dir).ExportPdfAsync(pages, target, null, TestContext.Current.CancellationToken);

        StreamingPdfWriter.VerifyDocument(target, pages); // doğru liste geçer
        var wrong = new List<ExportPage> { pages[0], Vector(jpg, v, rotation: 0) };
        var ex = Assert.Throws<ExportFailedException>(() => StreamingPdfWriter.VerifyDocument(target, wrong));
        Assert.Equal(ExportErrorKind.InvalidOutput, ex.Kind);
        Assert.Throws<ExportFailedException>(() => StreamingPdfWriter.VerifyDocument(target, [pages[0]]));
    }

    [Fact]
    public async Task Cancelling_a_mixed_export_keeps_the_old_target_and_leaves_no_temp_files()
    {
        var dir = TestPages.NewDir("vec-iptal");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var v = TextPdf(Path.Combine(dir, "v.pdf"), "Sayfa");
        var target = Path.Combine(dir, "x.pdf");
        File.WriteAllText(target, "önceki");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<Exception>(() => Exporter(dir).ExportPdfAsync(
            [new(jpg, 1240, 1754, 150, 0), Vector(jpg, v)], target, null, cts.Token));

        Assert.Equal("önceki", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(dir, "*.bilgescan-tmp"));
    }
}
