using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.Export.Tests;

/// <summary>PDF dışa aktarma: sayfa sayısı, ölçü, sıra, döndürme, kodlama ve güvenli yazma.</summary>
public class PdfExportTests
{
    private static Naps2DocumentExporter Exporter(string dir) => new(TestPages.Context, Path.Combine(dir, "work"));

    private static ExportPage Page(string path, int w, int h, double dpi, int rotation = 0) => new(path, w, h, dpi, rotation);

    [Fact]
    public async Task Single_jpeg_page_is_embedded_unchanged_with_the_right_physical_size()
    {
        var dir = TestPages.NewDir("pdf1");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 2480, 3508, 300);
        var target = Path.Combine(dir, "Belge.pdf");

        await Exporter(dir).ExportPdfAsync([Page(jpg, 2480, 3508, 300)], target, null, TestContext.Current.CancellationToken);

        var pages = PdfInspector.Read(target);
        var page = Assert.Single(pages);
        Assert.Equal(595.3, page.WidthPt, 0); // A4 = 210 mm
        Assert.Equal(841.9, page.HeightPt, 0);
        Assert.Equal(0, page.Rotate);
        var image = Assert.Single(page.Images);
        Assert.Equal("/DCTDecode", image.Filter);
        Assert.Equal(File.ReadAllBytes(jpg), image.Raw); // yeniden kodlama yok / not re-encoded
        Assert.Empty(Directory.GetFiles(dir, "*.bilgescan-tmp"));
        Assert.False(Directory.Exists(Path.Combine(dir, "work")) && Directory.EnumerateFileSystemEntries(Path.Combine(dir, "work")).Any());
    }

    [Fact]
    public async Task Mixed_sizes_dpi_colour_modes_order_and_rotation_are_kept()
    {
        var dir = TestPages.NewDir("pdfmix");
        var a4 = TestPages.ColorJpeg(dir, "a4.jpg", 2480, 3508, 300, seed: 1);
        var bw = TestPages.BwPng(dir, "bw.png", 2480, 3508, 300);
        var a5 = TestPages.ColorJpeg(dir, "a5.jpg", 1654, 1165, 200, seed: 2); // A5 yatay / landscape
        var letter = TestPages.GrayPng(dir, "letter.png", 1275, 1650, 150);
        var rotated = TestPages.ColorJpeg(dir, "rot.jpg", 1240, 1754, 150, seed: 3);
        var target = Path.Combine(dir, "Karışık.pdf");

        await Exporter(dir).ExportPdfAsync(
        [
            Page(a4, 2480, 3508, 300), Page(bw, 2480, 3508, 300), Page(a5, 1654, 1165, 200),
            Page(letter, 1275, 1650, 150), Page(rotated, 1240, 1754, 150, rotation: 90),
        ], target, null, TestContext.Current.CancellationToken);

        var pages = PdfInspector.Read(target);
        Assert.Equal(5, pages.Count);
        Assert.Equal((595, 842), Size(pages[0]));
        Assert.Equal((595, 842), Size(pages[1]));
        Assert.Equal((595, 419), Size(pages[2])); // A5 yatay / A5 landscape
        Assert.Equal((612, 792), Size(pages[3])); // Letter
        Assert.Equal((595, 842), Size(pages[4])); // A4 @150, /Rotate ile yatay görünür
        Assert.Equal([0, 0, 0, 0, 90], pages.Select(p => p.Rotate));

        // Sıra görüntü boyutlarından doğrulanır / order verified by image sizes
        Assert.Equal([2480, 2480, 1654, 1275, 1240], pages.Select(p => p.Images.Single().Width));
        // S/B 1 bit kalır / B&W stays 1-bit
        Assert.Equal(1, pages[1].Images.Single().BitsPerComponent);
        // Döndürülmüş JPEG yeniden kodlanmaz / rotated JPEG is not re-encoded
        Assert.Equal(File.ReadAllBytes(rotated), pages[4].Images.Single().Raw);
        Assert.Equal(File.ReadAllBytes(a5), pages[2].Images.Single().Raw);
    }

    private static (int, int) Size(PdfPageInfo page) => ((int)Math.Round(page.WidthPt), (int)Math.Round(page.HeightPt));

    [Fact]
    public async Task Palette_one_bit_png_from_gdi_stays_one_bit_and_streams()
    {
        var dir = TestPages.NewDir("pdfpal");
        var bw = TestPages.BwPng(dir, "pal.png", 2480, 3508, 300, palette: true);
        var page = new ExportPage(bw, 2480, 3508, 300, 0);
        Assert.True(Naps2DocumentExporter.CanStream([page]));
        var target = Path.Combine(dir, "sb.pdf");
        await Exporter(dir).ExportPdfAsync([page], target, null, TestContext.Current.CancellationToken);
        var image = Assert.Single(Assert.Single(PdfInspector.Read(target)).Images);
        Assert.Equal(1, image.BitsPerComponent);
        Assert.Equal("/FlateDecode", image.Filter);
        Assert.True(new FileInfo(target).Length < new FileInfo(bw).Length + 4096); // PNG verisi aynen / IDAT as-is
    }

    [Fact]
    public void Vector_pages_and_unsupported_images_fall_back_to_naps2()
    {
        var dir = TestPages.NewDir("pdfcan");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 100, 100, 72);
        Assert.True(Naps2DocumentExporter.CanStream([new ExportPage(jpg, 100, 100, 72, 0)]));
        Assert.False(Naps2DocumentExporter.CanStream([new ExportPage(jpg, 100, 100, 72, 0, VectorPdfPath: "x.pdf")]));
        var text = Path.Combine(dir, "x.png");
        File.WriteAllText(text, "png değil");
        Assert.False(Naps2DocumentExporter.CanStream([new ExportPage(text, 1, 1, 72, 0)]));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public async Task Every_rotation_is_written_as_pdf_rotate(int rotation)
    {
        var dir = TestPages.NewDir("pdfrot");
        var bw = TestPages.BwPng(dir, "bw.png", 1240, 1754, 150);
        var target = Path.Combine(dir, "r.pdf");
        await Exporter(dir).ExportPdfAsync([Page(bw, 1240, 1754, 150, rotation)], target, null,
            TestContext.Current.CancellationToken);
        var page = Assert.Single(PdfInspector.Read(target));
        Assert.Equal(rotation, page.Rotate);
        Assert.Equal(1, page.Images.Single().BitsPerComponent);
    }

    [Fact]
    public async Task Failed_export_never_touches_an_existing_target_and_leaves_no_temp_files()
    {
        var dir = TestPages.NewDir("pdffail");
        var target = Path.Combine(dir, "Mevcut.pdf");
        File.WriteAllText(target, "eski içerik / old content");
        var broken = Path.Combine(dir, "bozuk.jpg");
        File.WriteAllBytes(broken, [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5]);

        var ex = await Assert.ThrowsAsync<ExportFailedException>(() =>
            Exporter(dir).ExportPdfAsync([Page(broken, 100, 100, 72)], target, null, TestContext.Current.CancellationToken));
        Assert.NotEqual(ExportErrorKind.Cancelled, ex.Kind);
        Assert.Equal("eski içerik / old content", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(dir, "*.bilgescan-tmp"));

        // Eksik kaynak / missing source
        var missing = await Assert.ThrowsAsync<ExportFailedException>(() =>
            Exporter(dir).ExportPdfAsync([Page(Path.Combine(dir, "yok.jpg"), 1, 1, 72)], target, null,
                TestContext.Current.CancellationToken));
        Assert.Equal(ExportErrorKind.SourceMissing, missing.Kind);
        Assert.Equal("eski içerik / old content", File.ReadAllText(target));
    }

    [Fact]
    public async Task Cancelled_export_reports_cancel_and_keeps_the_target()
    {
        var dir = TestPages.NewDir("pdfcancel");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var target = Path.Combine(dir, "Belge.pdf");
        File.WriteAllText(target, "önceki");
        using var cts = new CancellationTokenSource();
        var progress = new Progress<TransferProgress>(_ => cts.Cancel());
        var pages = Enumerable.Range(0, 20).Select(_ => Page(jpg, 1240, 1754, 150)).ToList();

        var ex = await Assert.ThrowsAsync<ExportFailedException>(() =>
            Exporter(dir).ExportPdfAsync(pages, target, new SyncProgress(_ => cts.Cancel()), cts.Token));
        Assert.Equal(ExportErrorKind.Cancelled, ex.Kind);
        Assert.Equal("önceki", File.ReadAllText(target));
        Assert.Empty(Directory.GetFiles(dir, "*.bilgescan-tmp"));
        _ = progress;
    }

    [Fact]
    public async Task Existing_target_is_replaced_only_after_a_verified_write()
    {
        var dir = TestPages.NewDir("pdfreplace");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var target = Path.Combine(dir, "Çağrı Öğüş İşlem ğüşıöç.pdf"); // Türkçe/Unicode ad / Turkish name
        File.WriteAllText(target, "eski");
        await Exporter(dir).ExportPdfAsync([Page(jpg, 1240, 1754, 150), Page(jpg, 1240, 1754, 150)], target, null,
            TestContext.Current.CancellationToken);
        Assert.Equal(2, PdfInspector.Read(target).Count);
    }

    [Fact]
    public void Disk_full_access_and_lock_errors_map_to_clear_kinds()
    {
        Assert.Equal(ExportErrorKind.DiskFull, SafeFileWriter.Map(new IOException("x", unchecked((int)0x80070070))).Kind);
        Assert.Equal(ExportErrorKind.FileInUse, SafeFileWriter.Map(new IOException("x", unchecked((int)0x80070020))).Kind);
        Assert.Equal(ExportErrorKind.AccessDenied, SafeFileWriter.Map(new UnauthorizedAccessException()).Kind);
        Assert.Equal(ExportErrorKind.PathNotFound, SafeFileWriter.Map(new DirectoryNotFoundException()).Kind);
        Assert.Equal(ExportErrorKind.Cancelled, SafeFileWriter.Map(new OperationCanceledException()).Kind);
    }

    [Fact]
    public async Task Read_only_target_folder_or_file_reports_access_denied_on_windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Yalnızca Windows: dosya izinleri (bulutta kök kullanıcı)");
        var dir = TestPages.NewDir("pdfro");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var target = Path.Combine(dir, "Salt-okunur.pdf");
        File.WriteAllText(target, "korunmalı");
        File.SetAttributes(target, FileAttributes.ReadOnly);
        try
        {
            var ex = await Assert.ThrowsAsync<ExportFailedException>(() =>
                Exporter(dir).ExportPdfAsync([Page(jpg, 1240, 1754, 150)], target, null,
                    TestContext.Current.CancellationToken));
            Assert.Equal(ExportErrorKind.AccessDenied, ex.Kind);
            Assert.Equal("korunmalı", File.ReadAllText(target));
            Assert.Empty(Directory.GetFiles(dir, "*.bilgescan-tmp"));
        }
        finally
        {
            File.SetAttributes(target, FileAttributes.Normal);
        }
    }

    /// <summary>İlerlemeyi eşzamanlı bildirir / synchronous progress.</summary>
    internal sealed class SyncProgress(Action<TransferProgress> report) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => report(value);
    }
}
