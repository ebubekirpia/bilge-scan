using System.Security.Cryptography;
using System.Text;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.Export.Tests;

/// <summary>R2 (OI-41): korunamayan PDF özelliklerinin saptanması ve görünür açıklamaların (form değeri, web bağlantısı) korunması.</summary>
public class PdfFeatureTests
{
    /// <summary>Elle yazılmış, klasik xref'li, yapay PDF / hand-written synthetic classic-xref PDF.</summary>
    internal static string Build(string dir, string name, bool signature = false, bool forms = true, bool outlines = true,
        bool gotoLink = true)
    {
        var objects = new List<string>
        {
            $"<< /Type /Catalog /Pages 2 0 R{(forms ? " /AcroForm << /Fields [5 0 R" + (signature ? " 9 0 R" : "") + "] >>" : "")}{(outlines ? " /Outlines 8 0 R" : "")} >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> /Contents 4 0 R /Annots [5 0 R 6 0 R" + (gotoLink ? " 7 0 R" : "") + "] >>",
            "STREAM:BT /F1 18 Tf 20 250 Td (Sayfa metni) Tj ET",
            "<< /Type /Annot /Subtype /Widget /FT /Tx /T (ad) /V (Ali) /Rect [20 150 200 180] /F 4 /AP << /N 10 0 R >> >>",
            "<< /Type /Annot /Subtype /Link /Rect [20 100 200 130] /Border [0 0 0] /A << /S /URI /URI (https://example.com) >> >>",
            "<< /Type /Annot /Subtype /Link /Rect [20 60 200 90] /Border [0 0 0] /A << /S /GoTo /D [3 0 R /Fit] >> >>",
            "<< /Type /Outlines /First 11 0 R /Last 11 0 R /Count 1 >>",
            "<< /FT /Sig /T (imza) /Rect [0 0 0 0] /Type /Annot /Subtype /Widget >>",
            "STREAM2:/Tx BMC BT /Helv 14 Tf 2 8 Td (Ali) Tj ET EMC",
            "<< /Title (Bir) /Parent 8 0 R /Dest [3 0 R /Fit] >>",
        };
        var sb = new MemoryStream();
        void W(string text) => sb.Write(Encoding.Latin1.GetBytes(text));
        W("%PDF-1.4\n");
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(sb.Position);
            var o = objects[i];
            if (o.StartsWith("STREAM", StringComparison.Ordinal))
            {
                var colon = o.IndexOf(':', StringComparison.Ordinal);
                var body = o[(colon + 1)..];
                var dict = o.StartsWith("STREAM2", StringComparison.Ordinal)
                    ? $"<< /Type /XObject /Subtype /Form /BBox [0 0 180 30] /Resources << /Font << /Helv << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> /Length {body.Length} >>"
                    : $"<< /Length {body.Length} >>";
                W($"{i + 1} 0 obj\n{dict}\nstream\n{body}\nendstream\nendobj\n");
            }
            else
            {
                W($"{i + 1} 0 obj\n{o}\nendobj\n");
            }
        }

        var xref = sb.Position;
        W($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            W($"{offset:D10} 00000 n \n");
        }

        W($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, sb.ToArray());
        return path;
    }

    [Fact]
    public void Scan_reports_forms_bookmarks_and_internal_links()
    {
        var dir = TestPages.NewDir("feat-scan");
        var lost = PdfFeatureScanner.Scan(Build(dir, "a.pdf"));
        Assert.Equal(PdfFeatureLoss.Forms | PdfFeatureLoss.Bookmarks | PdfFeatureLoss.InternalLinks, lost);
    }

    [Fact]
    public void Scan_reports_a_digital_signature_field()
    {
        var dir = TestPages.NewDir("feat-sig");
        Assert.True(PdfFeatureScanner.Scan(Build(dir, "s.pdf", signature: true)).HasFlag(PdfFeatureLoss.Signature));
    }

    [Fact]
    public void Scan_reports_nothing_for_a_plain_document()
    {
        var dir = TestPages.NewDir("feat-plain");
        var path = Build(dir, "p.pdf", forms: false, outlines: false, gotoLink: false);
        Assert.Equal(PdfFeatureLoss.None, PdfFeatureScanner.Scan(path));
    }

    [Fact]
    public void Scan_never_reports_nothing_for_sources_it_could_not_inspect()
    {
        var dir = TestPages.NewDir("feat-unknown");
        Assert.Equal(PdfFeatureLoss.Unknown, PdfFeatureScanner.Scan(Path.Combine(dir, "yok.pdf")));
        var junk = Path.Combine(dir, "j.pdf");
        File.WriteAllBytes(junk, new byte[200]);
        Assert.Equal(PdfFeatureLoss.Unknown, PdfFeatureScanner.Scan(junk));
        var big = Path.Combine(dir, "big.pdf");
        using (var stream = File.Create(big))
        {
            stream.Write("%PDF-1.4\n/Outlines"u8);
            stream.SetLength(PdfFeatureScanner.DeepScanLimit + 1);
        }

        Assert.Equal(PdfFeatureLoss.Bookmarks | PdfFeatureLoss.Unknown, PdfFeatureScanner.Scan(big));
    }

    [Fact]
    public void Raw_marker_scan_finds_features_even_across_chunk_boundaries()
    {
        var dir = TestPages.NewDir("feat-raw");
        var path = Path.Combine(dir, "big.pdf");
        using (var stream = File.Create(path))
        {
            stream.Write("%PDF-1.4\n"u8);
            stream.Write(new byte[(1 << 20) - 14]); // "/AcroForm" 1 MiB sınırını aşar / straddles the chunk edge
            stream.Write("/AcroForm"u8);
            stream.Write(new byte[(1 << 20)]);
            stream.Write("/Outlines /JavaScript"u8);
        }

        Assert.Equal(PdfFeatureLoss.Forms | PdfFeatureLoss.Bookmarks | PdfFeatureLoss.ActiveContent,
            PdfFeatureScanner.ScanMarkers(path));
    }

    [Fact]
    public async Task Import_keeps_visible_annotations_and_drops_dangling_links_in_both_writers_and_leaves_the_source_alone()
    {
        var dir = TestPages.NewDir("feat-import");
        var source = Build(dir, "form.pdf");
        var before = SHA256.HashData(File.ReadAllBytes(source));
        var store = new SessionPageStore(Path.Combine(dir, "sessions"));
        var importer = new Naps2DocumentImporter(TestPages.Context, store);
        var pages = new List<ImportedPage>();
        await foreach (var p in importer.ImportAsync(source, null, CancellationToken.None))
        {
            pages.Add(p);
        }

        var page = Assert.Single(pages);
        Assert.Equal(PdfFeatureLoss.Forms | PdfFeatureLoss.Bookmarks | PdfFeatureLoss.InternalLinks, page.Lost);
        Assert.NotNull(page.VectorPdfPath);
        var export = new List<ExportPage> { new(page.ImagePath, page.PixelWidth, page.PixelHeight, page.Dpi, 0, page.VectorPdfPath) };
        foreach (var stream in new[] { true, false })
        {
            var exporter = new Naps2DocumentExporter(TestPages.Context, Path.Combine(dir, stream ? "ws" : "wn")) { StreamVectorPages = stream };
            var target = Path.Combine(dir, stream ? "stream.pdf" : "naps2.pdf");
            await exporter.ExportPdfAsync(export, target, new PdfExportOptions(PdfProfiles.Default, null), null, CancellationToken.None);
            var text = Encoding.Latin1.GetString(File.ReadAllBytes(target));
            Assert.Contains("https://example.com", text, StringComparison.Ordinal); // web bağlantısı korunur
            Assert.Contains("Stamp", text, StringComparison.Ordinal);               // form alanı görünümü durağan olarak korunur
            Assert.DoesNotContain("/Widget", text, StringComparison.Ordinal);
            Assert.DoesNotContain("GoTo", text, StringComparison.Ordinal);          // hedefsiz bağlantı taşınmaz
            Assert.DoesNotContain("/AcroForm", text, StringComparison.Ordinal);
        }

        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(source))); // özgün dosyaya dokunulmaz
    }
}
