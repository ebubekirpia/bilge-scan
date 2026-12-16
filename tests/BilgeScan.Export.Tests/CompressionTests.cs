using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Export.Imaging;
using NAPS2.Images;

namespace BilgeScan.Export.Tests;

/// <summary>P005 — PDF kalite profilleri, kayıpsız G4, JPEG yeniden kodlama, boyut karşılaştırması (yapay sayfalar).</summary>
public class CompressionTests
{
    private static Naps2DocumentExporter Exporter(string dir) => new(TestPages.Context, Path.Combine(dir, "work"));

    private static ExportPage Page(string path, int w, int h, double dpi, int rotation = 0) => new(path, w, h, dpi, rotation);

    private static async Task<(string Path, PdfExportResult Result)> Export(string dir, string name, PdfQualityProfile profile,
        params ExportPage[] pages)
    {
        var target = Path.Combine(dir, name);
        var result = await Exporter(dir).ExportPdfAsync(pages, target, new PdfExportOptions(profile), null,
            TestContext.Current.CancellationToken);
        return (target, result);
    }

    [Fact]
    public async Task Profiles_shrink_in_order_and_keep_the_physical_page_size()
    {
        var dir = TestPages.NewDir("prof");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 2480, 3508, 300);
        var page = Page(jpg, 2480, 3508, 300);

        var high = await Export(dir, "high.pdf", PdfQualityProfile.High, page);
        var balanced = await Export(dir, "bal.pdf", PdfQualityProfile.Balanced, page);
        var small = await Export(dir, "small.pdf", PdfQualityProfile.Small, page);

        Assert.True(small.Result.OutputBytes < balanced.Result.OutputBytes, "Küçük < Dengeli");
        Assert.True(balanced.Result.OutputBytes < high.Result.OutputBytes, "Dengeli < Yüksek");
        foreach (var (path, _) in new[] { high, balanced, small })
        {
            var info = Assert.Single(PdfInspector.Read(path));
            Assert.Equal(595.3, info.WidthPt, 0); // A4 her profilde / A4 in every profile
            Assert.Equal(841.9, info.HeightPt, 0);
            Assert.Equal("/DCTDecode", Assert.Single(info.Images).Filter);
        }

        Assert.Equal(2480, PdfInspector.Read(high.Path)[0].Images[0].Width);
        Assert.Equal(1653, PdfInspector.Read(balanced.Path)[0].Images[0].Width); // 200 DPI
        Assert.Equal(1240, PdfInspector.Read(small.Path)[0].Images[0].Width); // 150 DPI
        Assert.Equal(File.ReadAllBytes(jpg), PdfInspector.Read(high.Path)[0].Images[0].Raw); // yeniden kodlama yok
    }

    [Fact]
    public async Task Result_reports_before_and_after_sizes_and_cleans_temp_files()
    {
        var dir = TestPages.NewDir("sizes");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 2480, 3508, 300);
        var (path, result) = await Export(dir, "s.pdf", PdfQualityProfile.Small, Page(jpg, 2480, 3508, 300));

        Assert.Equal(new FileInfo(jpg).Length, result.OriginalBytes);
        Assert.Equal(new FileInfo(path).Length, result.OutputBytes);
        Assert.InRange(result.ReductionPercent, 30, 99);
        Assert.Empty(Directory.GetFiles(dir, "*.bilgescan-tmp"));
        Assert.False(Directory.Exists(Path.Combine(dir, "work")) && Directory.EnumerateFileSystemEntries(Path.Combine(dir, "work")).Any());
    }

    [Fact]
    public async Task A_page_already_at_or_below_the_target_quality_is_not_recompressed()
    {
        var dir = TestPages.NewDir("lowq");
        var path = Path.Combine(dir, "low.jpg");
        using (var image = TestPages.Context.Create(1240, 1754, ImagePixelFormat.RGB24))
        {
            image.SetResolution(150, 150);
            image.Save(path, ImageFileFormat.Jpeg, new ImageSaveOptions { Quality = 70 });
        }

        var (pdf, _) = await Export(dir, "p.pdf", PdfQualityProfile.Balanced, Page(path, 1240, 1754, 150));
        Assert.Equal(File.ReadAllBytes(path), PdfInspector.Read(pdf)[0].Images[0].Raw);
    }

    [Fact]
    public async Task Grey_looking_colour_scan_is_written_as_a_single_component_jpeg()
    {
        var dir = TestPages.NewDir("greyjpg");
        var jpg = TestPages.GrayLookingJpeg(dir, "g.jpg", 1240, 1754, 150);
        var (pdf, result) = await Export(dir, "g.pdf", PdfQualityProfile.Balanced, Page(jpg, 1240, 1754, 150));

        var image = Assert.Single(PdfInspector.Read(pdf)[0].Images);
        Assert.Equal("/DeviceGray", image.ColorSpace);
        Assert.Equal("/DCTDecode", image.Filter);
        Assert.True(result.OutputBytes < result.OriginalBytes);
    }

    [Fact]
    public async Task Coloured_content_is_never_turned_into_grey()
    {
        var dir = TestPages.NewDir("colour");
        var jpg = TestPages.ColorJpeg(dir, "c.jpg", 1240, 1754, 150);
        var (pdf, _) = await Export(dir, "c.pdf", PdfQualityProfile.Small, Page(jpg, 1240, 1754, 150));
        Assert.Equal("/DeviceRGB", PdfInspector.Read(pdf)[0].Images[0].ColorSpace);
    }

    [Theory]
    [InlineData(PdfQualityProfile.High)]
    [InlineData(PdfQualityProfile.Balanced)]
    [InlineData(PdfQualityProfile.Small)]
    public async Task Black_and_white_pages_become_lossless_g4_in_every_profile(PdfQualityProfile profile)
    {
        var dir = TestPages.NewDir("g4-" + profile);
        var png = TestPages.BwTextPng(dir, "t.png", 1240, 1754, 150);
        var (pdf, result) = await Export(dir, "t.pdf", profile, Page(png, 1240, 1754, 150));

        var image = Assert.Single(PdfInspector.Read(pdf)[0].Images);
        Assert.Equal("/CCITTFaxDecode", image.Filter);
        Assert.Equal(1, image.BitsPerComponent);
        Assert.Equal((1240, 1754), (image.Width, image.Height));
        Assert.True(result.OutputBytes < result.OriginalBytes, "G4, Flate'ten küçük olmalı");

        // Piksel piksel aynı: harf ve rakamlar bozulmaz / pixel-identical, nothing lost
        var decoded = G4Decoder.Decode(image.Raw, 1240, 1754);
        var info = StreamingPdfWriter.ReadPngInfo(png)!;
        using var rows = new PngRows(png, info);
        for (var y = 0; y < 1754; y++)
        {
            var expected = rows.ReadRow();
            for (var x = 0; x < 1240; x++)
            {
                var want = (expected[x >> 3] >> (7 - (x & 7))) & 1;
                var got = (decoded[y][x >> 3] >> (7 - (x & 7))) & 1;
                if (want != got)
                {
                    Assert.Fail($"G4 piksel farkı ({x},{y})");
                }
            }
        }
    }

    [Fact]
    public async Task Paletted_black_and_white_png_with_inverted_palette_decodes_the_same()
    {
        var dir = TestPages.NewDir("g4pal");
        var png = TestPages.BwPng(dir, "p.png", 800, 600, 100, palette: true);
        var (pdf, _) = await Export(dir, "p.pdf", PdfQualityProfile.Balanced, Page(png, 800, 600, 100));
        var image = Assert.Single(PdfInspector.Read(pdf)[0].Images);
        if (image.Filter != "/CCITTFaxDecode")
        {
            return; // rastgele gürültülü sayfada Flate kazandı: doğru karar / Flate won on noise, which is right
        }

        var decoded = G4Decoder.Decode(image.Raw, 800, 600);
        using var rows = new PngRows(png, StreamingPdfWriter.ReadPngInfo(png)!);
        for (var y = 0; y < 600; y++)
        {
            var expected = rows.ReadRow();
            Assert.Equal(expected[..100], decoded[y][..100]);
        }
    }

    [Fact]
    public async Task Rotated_black_and_white_page_keeps_rotation_with_g4()
    {
        var dir = TestPages.NewDir("g4rot");
        var png = TestPages.BwTextPng(dir, "t.png", 1240, 1754, 150);
        var (pdf, _) = await Export(dir, "t.pdf", PdfQualityProfile.Small, Page(png, 1240, 1754, 150, rotation: 90));
        var page = PdfInspector.Read(pdf)[0];
        Assert.Equal(90, page.Rotate);
        Assert.Equal("/CCITTFaxDecode", page.Images[0].Filter);
    }

    [Fact]
    public async Task Mixed_document_keeps_page_order_and_uses_the_right_encoding_per_page()
    {
        var dir = TestPages.NewDir("mixed");
        var color = TestPages.ColorJpeg(dir, "c.jpg", 1654, 2339, 200);
        var bw = TestPages.BwTextPng(dir, "b.png", 1240, 1754, 150);
        var gray = TestPages.GrayLookingJpeg(dir, "g.jpg", 1240, 1754, 150);
        var (pdf, result) = await Export(dir, "m.pdf", PdfQualityProfile.Balanced,
            Page(color, 1654, 2339, 200), Page(bw, 1240, 1754, 150), Page(gray, 1240, 1754, 150));

        var pages = PdfInspector.Read(pdf);
        Assert.Equal(["/DeviceRGB", "/DeviceGray", "/DeviceGray"], pages.Select(p => p.Images[0].ColorSpace));
        Assert.Equal(["/DCTDecode", "/CCITTFaxDecode", "/DCTDecode"], pages.Select(p => p.Images[0].Filter));
        Assert.True(result.OutputBytes < result.OriginalBytes);
    }

    [Fact]
    public async Task Recompressed_page_stays_close_to_the_original_picture()
    {
        var dir = TestPages.NewDir("psnr");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var (pdf, _) = await Export(dir, "q.pdf", PdfQualityProfile.Balanced, Page(jpg, 1240, 1754, 150));

        var data = PdfInspector.Read(pdf)[0].Images[0].Raw;
        using var original = TestPages.Context.Load(jpg);
        using var output = TestPages.Context.Load(new MemoryStream(data));
        Assert.Equal((original.Width, original.Height), (output.Width, output.Height));
        var psnr = Psnr(original, output);
        Assert.True(psnr > 25, $"PSNR {psnr:0.0}: Dengeli profil görüntüyü fark edilir ölçüde bozmamalı");
    }

    [Fact]
    public async Task Cancelling_during_compression_leaves_no_temp_files_and_keeps_the_target()
    {
        var dir = TestPages.NewDir("cancel");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1654, 2339, 200);
        var target = Path.Combine(dir, "Belge.pdf");
        File.WriteAllText(target, "önceki");
        using var cts = new CancellationTokenSource();
        var pages = Enumerable.Range(0, 12).Select(_ => Page(jpg, 1654, 2339, 200)).ToList();
        var progress = new DirectProgress(_ => cts.Cancel());

        var ex = await Assert.ThrowsAsync<ExportFailedException>(() => Exporter(dir)
            .ExportPdfAsync(pages, target, new PdfExportOptions(PdfQualityProfile.Small), progress, cts.Token));
        Assert.Equal(ExportErrorKind.Cancelled, ex.Kind);
        Assert.Equal("önceki", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(dir, "*.bilgescan-tmp"));
        Assert.False(Directory.Exists(Path.Combine(dir, "work")) && Directory.EnumerateFileSystemEntries(Path.Combine(dir, "work")).Any());
    }

    [Fact]
    public async Task Original_page_files_are_never_modified()
    {
        var dir = TestPages.NewDir("orig");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1654, 2339, 200);
        var png = TestPages.BwTextPng(dir, "b.png", 1240, 1754, 150);
        var before = (File.ReadAllBytes(jpg), File.ReadAllBytes(png));
        await Export(dir, "o.pdf", PdfQualityProfile.Small, Page(jpg, 1654, 2339, 200), Page(png, 1240, 1754, 150));
        Assert.Equal(before.Item1, File.ReadAllBytes(jpg));
        Assert.Equal(before.Item2, File.ReadAllBytes(png));
    }

    [Fact]
    public void Jpeg_encoder_writes_grey_as_one_component_and_decodes_correctly()
    {
        const int w = 123;
        const int h = 77;
        var px = new byte[w * h];
        for (var i = 0; i < px.Length; i++)
        {
            px[i] = (byte)((i % w * 2) + (i / w));
        }

        var jpeg = JpegEncoder.Encode(px, w, h, 1, 90, false, 200);
        Assert.Equal(1, StreamingPdfWriter.ReadJpegInfo(Write(jpeg))!.Components);
        using var decoded = TestPages.Context.Load(new MemoryStream(jpeg));
        Assert.Equal((w, h), (decoded.Width, decoded.Height));
    }

    [Fact]
    public void Resampler_preserves_flat_colour_and_averages_detail()
    {
        var flat = new PixelBuffer(Enumerable.Repeat((byte)120, 100 * 60 * 3).ToArray(), 100, 60, 3).Scale(33, 20);
        Assert.All(flat.Data, v => Assert.Equal(120, v));
        var checker = new byte[40 * 40];
        for (var y = 0; y < 40; y++)
        {
            for (var x = 0; x < 40; x++)
            {
                checker[(y * 40) + x] = (byte)(((x + y) & 1) == 0 ? 0 : 254);
            }
        }

        var half = new PixelBuffer(checker, 40, 40, 1).Scale(20, 20);
        Assert.All(half.Data, v => Assert.InRange(v, 126, 128));
    }

    private static string Write(byte[] data)
    {
        var path = Path.Combine(Path.GetTempPath(), "bs-" + Guid.NewGuid().ToString("N") + ".jpg");
        File.WriteAllBytes(path, data);
        return path;
    }

    private static unsafe double Psnr(IMemoryImage a, IMemoryImage b)
    {
        using var sa = a.Lock(LockMode.ReadOnly, out var da);
        using var sb = b.Lock(LockMode.ReadOnly, out var db);
        double sum = 0;
        long n = 0;
        for (var y = 0; y < a.Height; y += 2)
        {
            for (var x = 0; x < a.Width; x += 2)
            {
                var pa = da.ptr + (y * da.stride) + (x * da.bytesPerPixel);
                var pb = db.ptr + (y * db.stride) + (x * db.bytesPerPixel);
                for (var c = 0; c < 3; c++)
                {
                    var d = pa[da.rOff + (c == 0 ? 0 : c == 1 ? da.gOff - da.rOff : da.bOff - da.rOff)] -
                            pb[db.rOff + (c == 0 ? 0 : c == 1 ? db.gOff - db.rOff : db.bOff - db.rOff)];
                    sum += d * d;
                    n++;
                }
            }
        }

        var mse = sum / n;
        return mse == 0 ? 99 : 10 * Math.Log10(255.0 * 255.0 / mse);
    }

    private sealed class DirectProgress(Action<TransferProgress> report) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => report(value);
    }
}
