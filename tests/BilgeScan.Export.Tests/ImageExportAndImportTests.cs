using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Storage;
using NAPS2.Images;

namespace BilgeScan.Export.Tests;

/// <summary>Resim olarak kaydetme (JPEG/PNG/TIFF) ve içe aktarma (PDF/JPEG/PNG/TIFF).</summary>
public class ImageExportAndImportTests
{
    private static Naps2DocumentExporter Exporter(string dir) => new(TestPages.Context, Path.Combine(dir, "work"));

    private static (Naps2DocumentImporter Importer, SessionPageStore Store) Importer(string dir)
    {
        var store = new SessionPageStore(Path.Combine(dir, "sessions"));
        store.EnsureCreated();
        return (new Naps2DocumentImporter(TestPages.Context, store), store);
    }

    private static async Task<List<ImportedPage>> ImportAll(Naps2DocumentImporter importer, string path)
    {
        var pages = new List<ImportedPage>();
        await foreach (var page in importer.ImportAsync(path, null, TestContext.Current.CancellationToken))
        {
            pages.Add(page);
        }

        return pages;
    }

    // ------------------------------------------------------------ Resim / images

    [Fact]
    public async Task Jpeg_and_png_pages_are_copied_without_re_encoding_when_not_rotated()
    {
        var dir = TestPages.NewDir("img-copy");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var bw = TestPages.BwPng(dir, "b.png", 1240, 1754, 150);
        var exporter = Exporter(dir);

        var jpgOut = await exporter.ExportImagesAsync([new ExportPage(jpg, 1240, 1754, 150, 0)],
            Path.Combine(dir, "Tek.jpg"), ImageExportFormat.Jpeg, 92, null, TestContext.Current.CancellationToken);
        Assert.Equal(File.ReadAllBytes(jpg), File.ReadAllBytes(Assert.Single(jpgOut)));

        var pngOut = await exporter.ExportImagesAsync([new ExportPage(bw, 1240, 1754, 150, 0)],
            Path.Combine(dir, "Tek.png"), ImageExportFormat.Png, 92, null, TestContext.Current.CancellationToken);
        Assert.Equal(File.ReadAllBytes(bw), File.ReadAllBytes(Assert.Single(pngOut)));
        Assert.Equal(1, ImageHeader.TryRead(pngOut[0])!.BitDepth); // 1 bit kalır / stays 1-bit
    }

    [Fact]
    public async Task Multiple_pages_get_sequential_names_and_rotation_and_dpi_are_applied()
    {
        var dir = TestPages.NewDir("img-multi");
        var a = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150, seed: 1);
        var b = TestPages.ColorJpeg(dir, "b.jpg", 1240, 1754, 150, seed: 2);
        var c = TestPages.BwPng(dir, "c.png", 1240, 1754, 150);
        var pages = new List<ExportPage>
        {
            new(a, 1240, 1754, 150, 0), new(b, 1240, 1754, 150, 90), new(c, 1240, 1754, 150, 270),
        };

        var files = await Exporter(dir).ExportImagesAsync(pages, Path.Combine(dir, "Belge.png"), ImageExportFormat.Png,
            92, null, TestContext.Current.CancellationToken);

        Assert.Equal(["Belge-001.png", "Belge-002.png", "Belge-003.png"], files.Select(Path.GetFileName));
        var second = ImageHeader.TryRead(files[1])!;
        Assert.Equal((1754, 1240), (second.Width, second.Height)); // döndürüldü / rotated
        Assert.Equal(150, second.Dpi, 0);
        var third = ImageHeader.TryRead(files[2])!;
        Assert.Equal((1754, 1240), (third.Width, third.Height));
        if (OperatingSystem.IsWindows())
        {
            // Uygulamanın GDI bağlamı 1 bit PNG yazar; testteki Skia kodlayıcısı yazamaz (yalnızca test ortamı)
            // The app's GDI context writes 1-bit PNG; the test-only Skia encoder cannot
            Assert.Equal(1, third.BitDepth);
        }
    }

    [Fact]
    public async Task Jpeg_quality_choice_re_encodes_smaller()
    {
        var dir = TestPages.NewDir("img-q");
        var a = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150);
        var small = await Exporter(dir).ExportImagesAsync([new ExportPage(a, 1240, 1754, 150, 0)],
            Path.Combine(dir, "Kucuk.jpg"), ImageExportFormat.Jpeg, 75, null, TestContext.Current.CancellationToken);
        Assert.True(new FileInfo(small[0]).Length < new FileInfo(a).Length);
    }

    [Fact]
    public async Task Multi_page_tiff_holds_every_page_in_order()
    {
        Assert.SkipUnless(TestPages.SupportsTiff, "TIFF yazıcısı yalnızca Windows GDI bağlamında (uygulamanın kullandığı)");
        var dir = TestPages.NewDir("img-tiff");
        var a = TestPages.ColorJpeg(dir, "a.jpg", 1240, 1754, 150, seed: 1);
        var b = TestPages.BwPng(dir, "b.png", 1240, 1754, 150);
        var c = TestPages.ColorJpeg(dir, "c.jpg", 1654, 1165, 200, seed: 2);
        var files = await Exporter(dir).ExportImagesAsync(
            [new(a, 1240, 1754, 150, 0), new(b, 1240, 1754, 150, 90), new(c, 1654, 1165, 200, 0)],
            Path.Combine(dir, "Çok sayfa.tif"), ImageExportFormat.Tiff, 92, null, TestContext.Current.CancellationToken);

        var tiff = Assert.Single(files);
        var sizes = new List<(int, int)>();
        await foreach (var frame in TestPages.Context.LoadFrames(tiff, TestContext.Current.CancellationToken))
        {
            using (frame)
            {
                sizes.Add((frame.Width, frame.Height));
            }
        }

        Assert.Equal([(1240, 1754), (1754, 1240), (1654, 1165)], sizes);
    }

    // ------------------------------------------------------------ İçe aktarma / import

    [Fact]
    public async Task Jpeg_png_and_tiff_import_without_touching_the_source()
    {
        var dir = TestPages.NewDir("imp-img");
        var jpg = TestPages.ColorJpeg(dir, "Fotoğraf ğüşİ.jpg", 1240, 1754, 150);
        var bw = TestPages.BwPng(dir, "sb.png", 1240, 1754, 150);
        var sourceBytes = File.ReadAllBytes(jpg);
        var stamp = File.GetLastWriteTimeUtc(jpg);
        var (importer, store) = Importer(dir);

        var page = Assert.Single(await ImportAll(importer, jpg));
        Assert.Equal(sourceBytes, File.ReadAllBytes(page.ImagePath)); // aynen kopya / exact copy
        Assert.StartsWith(store.SessionDirectory, page.ImagePath, StringComparison.Ordinal);
        Assert.Equal((1240, 1754, 150.0), (page.PixelWidth, page.PixelHeight, Math.Round(page.Dpi)));
        Assert.Equal(sourceBytes, File.ReadAllBytes(jpg));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(jpg));

        var bwPage = Assert.Single(await ImportAll(importer, bw));
        Assert.Equal(1, ImageHeader.TryRead(bwPage.ImagePath)!.BitDepth);

        // Çok sayfalı TIFF (yalnızca Windows GDI) / multi-page TIFF (Windows GDI only)
        if (!TestPages.SupportsTiff)
        {
            store.Dispose();
            return;
        }

        var tiff = (await Exporter(dir).ExportImagesAsync(
            [new(jpg, 1240, 1754, 150, 0), new(bw, 1240, 1754, 150, 0)], Path.Combine(dir, "t.tif"),
            ImageExportFormat.Tiff, 92, null, TestContext.Current.CancellationToken))[0];
        var frames = await ImportAll(importer, tiff);
        Assert.Equal(2, frames.Count);
        Assert.All(frames, f => Assert.Equal((1240, 1754), (f.PixelWidth, f.PixelHeight)));
        store.Dispose();
    }

    [Fact]
    public async Task Bilge_scan_pdf_reimports_with_the_same_images_and_order()
    {
        var dir = TestPages.NewDir("imp-pdf");
        var a = TestPages.ColorJpeg(dir, "a.jpg", 2480, 3508, 300, seed: 1);
        var b = TestPages.ColorJpeg(dir, "b.jpg", 1654, 1165, 200, seed: 2);
        var c = TestPages.ColorJpeg(dir, "c.jpg", 1240, 1754, 150, seed: 3);
        var pdf = Path.Combine(dir, "Belge.pdf");
        await Exporter(dir).ExportPdfAsync(
            [new(a, 2480, 3508, 300, 0), new(b, 1654, 1165, 200, 0), new(c, 1240, 1754, 150, 90)], pdf, null,
            TestContext.Current.CancellationToken);
        var (importer, store) = Importer(dir);

        var pages = await ImportAll(importer, pdf);
        Assert.Equal(3, pages.Count);
        Assert.Equal(File.ReadAllBytes(a), File.ReadAllBytes(pages[0].ImagePath)); // JPEG aynen geri / same JPEG back
        Assert.Equal(300, pages[0].Dpi, 0);
        Assert.Equal(File.ReadAllBytes(b), File.ReadAllBytes(pages[1].ImagePath));
        Assert.Equal(200, pages[1].Dpi, 0);
        // Döndürülmüş sayfa PDF olarak korunur, önizleme döndürülmüş çizilir / rotated page kept as PDF
        Assert.NotNull(pages[2].VectorPdfPath);
        Assert.True(pages[2].PixelWidth > pages[2].PixelHeight);

        // Yeniden dışa aktarma: döndürülmüş sayfanın JPEG'i hâlâ aynı / re-export keeps the rotated JPEG untouched
        var again = Path.Combine(dir, "Tekrar.pdf");
        await Exporter(dir).ExportPdfAsync(pages.Select(p => new ExportPage(p.ImagePath, p.PixelWidth, p.PixelHeight,
            p.Dpi, 0, p.VectorPdfPath)).ToList(), again, null, TestContext.Current.CancellationToken);
        var info = PdfInspector.Read(again);
        Assert.Equal(90, info[2].Rotate);
        // Görünen yön değişmez: dikey MediaBox + /Rotate 90 = yatay (çift döndürme yok) / no double rotation
        var original = PdfInspector.Read(pdf);
        Assert.Equal(original[2].WidthPt, info[2].WidthPt, 1);
        Assert.Equal(original[2].HeightPt, info[2].HeightPt, 1);
        Assert.Equal(original[2].Rotate, info[2].Rotate);
        Assert.Equal(File.ReadAllBytes(c), info[2].Images.Single().Raw);
        store.Dispose();
    }

    [Fact]
    public async Task Vector_pdf_pages_stay_vector_and_get_a_preview()
    {
        var dir = TestPages.NewDir("imp-vec");
        var pdf = Path.Combine(dir, "Metin.pdf");
        using (var doc = new PdfSharpCore.Pdf.PdfDocument())
        {
            for (var i = 0; i < 2; i++)
            {
                var page = doc.AddPage();
                using var g = PdfSharpCore.Drawing.XGraphics.FromPdfPage(page);
                g.DrawRectangle(PdfSharpCore.Drawing.XPens.Black, 50, 50, 300, 200 + (i * 50));
                g.DrawLine(PdfSharpCore.Drawing.XPens.Red, 0, 0, 500, 700);
            }

            doc.Save(pdf);
        }

        var (importer, store) = Importer(dir);
        var pages = await ImportAll(importer, pdf);
        Assert.Equal(2, pages.Count);
        Assert.All(pages, p =>
        {
            Assert.NotNull(p.VectorPdfPath);
            Assert.True(File.Exists(p.ImagePath));
            Assert.Equal(300, p.Dpi, 0);
        });

        var output = Path.Combine(dir, "Tekrar.pdf");
        await Exporter(dir).ExportPdfAsync(pages.Select(p => new ExportPage(p.ImagePath, p.PixelWidth, p.PixelHeight,
            p.Dpi, 90, p.VectorPdfPath)).ToList(), output, null, TestContext.Current.CancellationToken);
        var info = PdfInspector.Read(output);
        Assert.All(info, p =>
        {
            Assert.Empty(p.Images); // rasterleştirilmedi / not rasterised
            Assert.True(p.ContentBytes > 0);
            Assert.Equal(90, p.Rotate);
        });
        store.Dispose();
    }

    [Fact]
    public async Task Landscape_and_rotated_vector_pages_keep_their_geometry_through_import_and_export()
    {
        // Gerçek cihaz testinde bulunan hata: yeniden içe aktarılan döndürülmüş sayfa çift döndürülüyordu
        // Regression from the real-device test: a re-imported rotated page was rotated twice
        var dir = TestPages.NewDir("imp-geo");
        var pdf = Path.Combine(dir, "Yonler.pdf");
        using (var doc = new PdfSharpCore.Pdf.PdfDocument())
        {
            foreach (var (w, h, rotate) in new[] { (595.0, 842.0, 0), (842.0, 595.0, 0), (595.0, 842.0, 270), (842.0, 595.0, 90) })
            {
                var page = doc.AddPage();
                page.Width = w;
                page.Height = h;
                using (var g = PdfSharpCore.Drawing.XGraphics.FromPdfPage(page))
                {
                    g.DrawRectangle(PdfSharpCore.Drawing.XPens.Black, 20, 20, w - 40, h - 40);
                }

                page.Elements.SetInteger("/Rotate", rotate);
                page.Orientation = PdfSharpCore.PageOrientation.Portrait;
            }

            doc.Save(pdf);
        }

        var original = PdfInspector.Read(pdf);
        var (importer, store) = Importer(dir);
        var pages = await ImportAll(importer, pdf);
        var output = Path.Combine(dir, "Tekrar.pdf");
        await Exporter(dir).ExportPdfAsync(pages.Select(p => new ExportPage(p.ImagePath, p.PixelWidth, p.PixelHeight,
            p.Dpi, 0, p.VectorPdfPath)).ToList(), output, null, TestContext.Current.CancellationToken);
        var again = PdfInspector.Read(output);

        Assert.Equal(4, again.Count);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(original[i].WidthPt, again[i].WidthPt, 1);
            Assert.Equal(original[i].HeightPt, again[i].HeightPt, 1);
            Assert.Equal(original[i].Rotate, again[i].Rotate);
            // Önizleme görünen yönde / preview has the displayed orientation
            var shownLandscape = (original[i].WidthPt > original[i].HeightPt) ^ (original[i].Rotate % 180 == 90);
            Assert.Equal(shownLandscape, pages[i].PixelWidth > pages[i].PixelHeight);
        }

        store.Dispose();
    }

    [Fact]
    public async Task Broken_unsupported_password_protected_and_oversized_files_give_clear_errors()
    {
        var dir = TestPages.NewDir("imp-bad");
        var (importer, store) = Importer(dir);

        var text = Path.Combine(dir, "not.txt");
        File.WriteAllText(text, "merhaba");
        Assert.Equal(ImportErrorKind.Unsupported, (await Assert.ThrowsAsync<ImportFailedException>(() => ImportAll(importer, text))).Kind);

        var brokenJpg = Path.Combine(dir, "bozuk.jpg");
        File.WriteAllBytes(brokenJpg, [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, 1, 2, 3]);
        Assert.Equal(ImportErrorKind.Corrupt, (await Assert.ThrowsAsync<ImportFailedException>(() => ImportAll(importer, brokenJpg))).Kind);

        var brokenPdf = Path.Combine(dir, "bozuk.pdf");
        File.WriteAllText(brokenPdf, "%PDF-1.4\nçöp veri / garbage\n%%EOF");
        Assert.Equal(ImportErrorKind.Corrupt, (await Assert.ThrowsAsync<ImportFailedException>(() => ImportAll(importer, brokenPdf))).Kind);

        var locked = Path.Combine(dir, "parolali.pdf");
        using (var doc = new PdfSharpCore.Pdf.PdfDocument())
        {
            doc.AddPage();
            doc.SecuritySettings.UserPassword = "gizli";
            doc.SecuritySettings.OwnerPassword = "sahip";
            doc.Save(locked);
        }

        Assert.Equal(ImportErrorKind.PasswordProtected, (await Assert.ThrowsAsync<ImportFailedException>(() => ImportAll(importer, locked))).Kind);

        // Başlıkta 20000×20000: çözülmeden reddedilir / rejected from the header, never decoded
        var huge = TestPages.BwPng(dir, "dev.png", 16, 16, 300);
        var bytes = File.ReadAllBytes(huge);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), 20000);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), 20000);
        File.WriteAllBytes(huge, bytes);
        Assert.Equal(ImportErrorKind.TooLarge, (await Assert.ThrowsAsync<ImportFailedException>(() => ImportAll(importer, huge))).Kind);

        Assert.Equal(ImportErrorKind.NotFound, (await Assert.ThrowsAsync<ImportFailedException>(() =>
            ImportAll(importer, Path.Combine(dir, "yok.pdf")))).Kind);

        // Hatalı içe aktarmalar oturumda dosya bırakmaz / failed imports leave nothing behind
        Assert.DoesNotContain(Directory.GetFiles(store.SessionDirectory), f => Path.GetFileName(f) != SessionPageStore.LockName); // yalnızca kilit dosyası olabilir
        store.Dispose();
    }

    /// <summary>Testler için sahte parola istemi: sırayla hazırlanmış yanıtları döndürür (P020B).
    /// Test password prompt: returns a queued sequence of responses (null = cancel).</summary>
    private sealed class QueuedPasswordPrompt(params string?[] answers) : IPdfPasswordPrompt
    {
        public List<(string FileName, int AttemptCount)> Requests { get; } = [];
        private int _index;

        public Task<string?> RequestPasswordAsync(string fileName, int attemptCount, CancellationToken cancellationToken)
        {
            Requests.Add((fileName, attemptCount));
            var answer = _index < answers.Length ? answers[_index] : null;
            _index++;
            return Task.FromResult(answer);
        }
    }

    private static string LockedPdf(string path, string password)
    {
        using var doc = new PdfSharpCore.Pdf.PdfDocument();
        doc.AddPage();
        doc.SecuritySettings.UserPassword = password;
        doc.SecuritySettings.OwnerPassword = password + "-sahip";
        doc.Save(path);
        return path;
    }

    [Fact]
    public async Task Password_protected_pdf_opens_after_a_wrong_attempt_with_the_right_password()
    {
        var dir = TestPages.NewDir("imp-pwd-ok");
        var (importer, store) = Importer(dir);
        var locked = LockedPdf(Path.Combine(dir, "gizli.pdf"), "dogru-parola");
        var prompt = new QueuedPasswordPrompt("yanlis", "dogru-parola");

        var pages = new List<ImportedPage>();
        await foreach (var page in importer.ImportAsync(locked, null, TestContext.Current.CancellationToken, prompt))
        {
            pages.Add(page);
        }

        Assert.Single(pages);
        Assert.Equal(2, prompt.Requests.Count);
        Assert.Equal(1, prompt.Requests[0].AttemptCount);
        Assert.Equal(2, prompt.Requests[1].AttemptCount);
        // Kaynak dosya değişmedi (yalnızca okundu) / the source PDF is untouched, read-only
        Assert.True(File.Exists(locked));
        store.Dispose();
    }

    [Fact]
    public async Task Password_protected_pdf_cancel_adds_no_pages_and_reports_password_protected()
    {
        var dir = TestPages.NewDir("imp-pwd-cancel");
        var (importer, store) = Importer(dir);
        var locked = LockedPdf(Path.Combine(dir, "gizli.pdf"), "dogru-parola");
        var prompt = new QueuedPasswordPrompt((string?)null); // kullanıcı ilk istemde vazgeçer / cancels on the first prompt

        var ex = await Assert.ThrowsAsync<ImportFailedException>(async () =>
        {
            await foreach (var _ in importer.ImportAsync(locked, null, TestContext.Current.CancellationToken, prompt))
            {
            }
        });

        Assert.Equal(ImportErrorKind.PasswordProtected, ex.Kind);
        Assert.DoesNotContain(Directory.GetFiles(store.SessionDirectory), f => Path.GetFileName(f) != SessionPageStore.LockName);
        store.Dispose();
    }

    [Fact]
    public void Dpi_is_sanitised_for_photos_without_resolution()
    {
        Assert.Equal(300, ImageHeader.SanitizeDpi(300, 2480, 3508));
        Assert.Equal(4032 / 11.69, ImageHeader.SanitizeDpi(72, 3024, 4032), 3); // 72 DPI telefon fotoğrafı
        Assert.Equal(3508 / 11.69, ImageHeader.SanitizeDpi(0, 2480, 3508), 3);
    }

    [Fact]
    public void Sequential_names_follow_the_belge_001_pattern()
    {
        Assert.Equal(["Belge.png"], ExportFileNames.ForImages(Path.Combine("x", "Belge.png"), 1, ImageExportFormat.Png).Select(Path.GetFileName));
        Assert.Equal(["Belge-001.jpg", "Belge-002.jpg"], ExportFileNames.ForImages("Belge.jpg", 2, ImageExportFormat.Jpeg).Select(Path.GetFileName));
        Assert.Equal("Belge-1000.png", Path.GetFileName(ExportFileNames.ForImages("Belge.png", 1000, ImageExportFormat.Png)[^1]));
        Assert.Equal(["Belge.tif"], ExportFileNames.ForImages("Belge.tif", 5, ImageExportFormat.Tiff).Select(Path.GetFileName));
        Assert.Equal(["Belge-1.pdf", "Belge-2.pdf"], ExportFileNames.ForSplitPdf("Belge.pdf", 2).Select(Path.GetFileName));
    }

    [Fact]
    public void Print_layout_fits_proportionally_and_centres()
    {
        var (x, y, w, h) = PrintLayout.Fit(2480, 3508, 760, 1060);
        Assert.Equal(1060, h, 3);
        Assert.Equal(2480 * (1060.0 / 3508), w, 3);
        Assert.Equal(0, y, 3);
        Assert.Equal((760 - w) / 2, x, 3);
        var (lx, _, lw, lh) = PrintLayout.Fit(3508, 2480, 1060, 760); // yatay / landscape
        Assert.Equal(1060, lw, 3);
        Assert.Equal(2480 * (1060.0 / 3508), lh, 3);
        Assert.Equal(0, lx, 3);
        Assert.Equal((0, 0, 0, 0), PrintLayout.Fit(0, 10, 10, 10));
    }
}
