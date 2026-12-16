using BilgeScan.Core.Documents;
using BilgeScan.Core.Scanning;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.Export.Tests;

/// <summary>
/// P018B otomatik kaydetme: dosya adı çakışması, üzerine yazmama ve iptal/hata temizliği. Gerçek PDF/resim motoru
/// yerine SİMÜLASYON <see cref="FakeAutosaveExporter"/> kullanılır; dosya sistemi kuralları gerçek diskte denenir.
/// Autosave: filename collisions, never overwriting, and cleanup on cancel/error — a fake exporter stands in for
/// the real PDF/image engine, but every file-system rule below runs against the real disk.
/// </summary>
public sealed class AutosaveServiceTests
{
    private static ExportPage Page(string path = "src.jpg") => new(path, 100, 100, 150, 0);

    private static string NewDir() => TestPages.NewDir("autosave");

    [Fact]
    public async Task A_successful_pdf_save_uses_the_template_name_and_cleans_up_the_staging_file()
    {
        var dir = NewDir();
        var exporter = new FakeAutosaveExporter();
        var options = new AutosaveOptions { Enabled = true, Folder = dir, Format = AutosaveFormat.Pdf, FileNameTemplate = "Belge" };
        var now = DateTimeOffset.UtcNow;

        var result = await AutosaveService.SaveAsync(exporter, [Page()], options, PdfExportOptions.Default, 92, now,
            null, TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(dir, "Belge.pdf"), result.Path);
        Assert.True(File.Exists(result.Path));
        Assert.Equal(1, exporter.PdfCalls);
        Assert.Empty(Directory.GetFiles(dir, ".bilgescan-autosave-*"));
    }

    [Fact]
    public async Task A_name_collision_increments_the_counter_and_never_touches_the_existing_file()
    {
        var dir = NewDir();
        var existing = Path.Combine(dir, "Belge.pdf");
        await File.WriteAllTextAsync(existing, "ÖNEMLİ — dokunulmamalı", TestContext.Current.CancellationToken);
        var exporter = new FakeAutosaveExporter();
        var options = new AutosaveOptions { Enabled = true, Folder = dir, Format = AutosaveFormat.Pdf, FileNameTemplate = "Belge" };

        var result = await AutosaveService.SaveAsync(exporter, [Page()], options, PdfExportOptions.Default, 92,
            DateTimeOffset.UtcNow, null, TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(dir, "Belge-2.pdf"), result.Path);
        Assert.Equal("ÖNEMLİ — dokunulmamalı", await File.ReadAllTextAsync(existing, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_counter_token_in_the_template_is_used_instead_of_a_suffix()
    {
        var dir = NewDir();
        await File.WriteAllTextAsync(Path.Combine(dir, "Tarama-1.pdf"), "x", TestContext.Current.CancellationToken);
        var exporter = new FakeAutosaveExporter();
        var options = new AutosaveOptions { Enabled = true, Folder = dir, Format = AutosaveFormat.Pdf, FileNameTemplate = "Tarama-{sayac}" };

        var result = await AutosaveService.SaveAsync(exporter, [Page()], options, PdfExportOptions.Default, 92,
            DateTimeOffset.UtcNow, null, TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(dir, "Tarama-2.pdf"), result.Path);
    }

    [Fact]
    public async Task Jpeg_output_writes_one_file_per_page_and_a_collision_bumps_the_whole_batch()
    {
        var dir = NewDir();
        // İkinci sayfanın adı ("Tarama-002.jpg") şimdiden dolu: tüm paket bir sonraki sayaca kayar.
        await File.WriteAllTextAsync(Path.Combine(dir, "Tarama-002.jpg"), "x", TestContext.Current.CancellationToken);
        var exporter = new FakeAutosaveExporter();
        var options = new AutosaveOptions { Enabled = true, Folder = dir, Format = AutosaveFormat.Jpeg, FileNameTemplate = "Tarama" };

        var result = await AutosaveService.SaveAsync(exporter, [Page("a.jpg"), Page("b.jpg")], options,
            PdfExportOptions.Default, 92, DateTimeOffset.UtcNow, null, TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(dir, "Tarama-2-001.jpg"), result.Path);
        Assert.True(File.Exists(Path.Combine(dir, "Tarama-2-002.jpg")));
        Assert.False(File.Exists(Path.Combine(dir, "Tarama-001.jpg"))); // ilk deneme hiç yayınlanmadı / first attempt never published
    }

    [Fact]
    public async Task Tiff_output_is_a_single_file_regardless_of_page_count()
    {
        var dir = NewDir();
        var exporter = new FakeAutosaveExporter();
        var options = new AutosaveOptions { Enabled = true, Folder = dir, Format = AutosaveFormat.Tiff, FileNameTemplate = "Tarama" };

        var result = await AutosaveService.SaveAsync(exporter, [Page("a.jpg"), Page("b.jpg")], options,
            PdfExportOptions.Default, 92, DateTimeOffset.UtcNow, null, TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(dir, "Tarama.tif"), result.Path);
    }

    [Fact]
    public async Task A_missing_destination_folder_fails_honestly_without_creating_anything()
    {
        var dir = NewDir();
        var missing = Path.Combine(dir, "yok-boyle-bir-klasor");
        var exporter = new FakeAutosaveExporter();
        var options = new AutosaveOptions { Enabled = true, Folder = missing, Format = AutosaveFormat.Pdf };

        var ex = await Assert.ThrowsAsync<ExportFailedException>(() => AutosaveService.SaveAsync(exporter, [Page()],
            options, PdfExportOptions.Default, 92, DateTimeOffset.UtcNow, null, TestContext.Current.CancellationToken));

        Assert.Equal(ExportErrorKind.PathNotFound, ex.Kind);
        Assert.Equal(0, exporter.PdfCalls); // klasör denetlenmeden hiç dışa aktarma denenmez
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public async Task No_folder_and_zero_pages_fail_without_writing_anything()
    {
        var dir = NewDir();
        var exporter = new FakeAutosaveExporter();

        var noFolder = await Assert.ThrowsAsync<ExportFailedException>(() => AutosaveService.SaveAsync(exporter,
            [Page()], new AutosaveOptions { Enabled = true, Folder = null }, PdfExportOptions.Default, 92,
            DateTimeOffset.UtcNow, null, TestContext.Current.CancellationToken));
        Assert.Equal(ExportErrorKind.PathNotFound, noFolder.Kind);

        var zeroPages = await Assert.ThrowsAsync<ExportFailedException>(() => AutosaveService.SaveAsync(exporter,
            [], new AutosaveOptions { Enabled = true, Folder = dir }, PdfExportOptions.Default, 92,
            DateTimeOffset.UtcNow, null, TestContext.Current.CancellationToken));
        Assert.Equal(ExportErrorKind.SourceMissing, zeroPages.Kind);
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task A_cancelled_export_leaves_no_staged_files_behind()
    {
        var dir = NewDir();
        var exporter = new FakeAutosaveExporter { Gate = new TaskCompletionSource() };
        var options = new AutosaveOptions { Enabled = true, Folder = dir, Format = AutosaveFormat.Pdf };
        using var cts = new CancellationTokenSource();

        var task = AutosaveService.SaveAsync(exporter, [Page()], options, PdfExportOptions.Default, 92,
            DateTimeOffset.UtcNow, null, cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Empty(Directory.GetFileSystemEntries(dir));
    }

    [Fact]
    public void A_late_collision_after_the_first_file_publishes_is_reported_as_partial_and_never_rolled_back()
    {
        // Gerçek bir TOCTOU yarışını deterministik kurmak için TryPublish doğrudan çağrılır (internal test erişimi):
        // önceden denetlenmiş adlardan biri, AutosaveService'in döngüsü ile bu çağrı arasında "başka bir süreçten"
        // dolmuş gibi davranır. Calling TryPublish directly to deterministically set up a real TOCTOU race: one of
        // the pre-checked names behaves as if "another process" filled it in between the check and this call.
        var dir = TestPages.NewDir("autosave-race");
        var staged1 = Path.Combine(dir, ".staged-1");
        var staged2 = Path.Combine(dir, ".staged-2");
        File.WriteAllText(staged1, "sayfa 1");
        File.WriteAllText(staged2, "sayfa 2");
        var final1 = Path.Combine(dir, "Tarama-001.jpg");
        var final2 = Path.Combine(dir, "Tarama-002.jpg");
        File.WriteAllText(final2, "başka süreç"); // ikinci dosya artık doluymuş gibi görünüyor

        var stagedFiles = new List<string> { staged1, staged2 };
        var published = AutosaveService.TryPublish(stagedFiles, [final1, final2], TestContext.Current.CancellationToken);

        Assert.NotNull(published);
        Assert.Equal([final1], published);
        Assert.True(File.Exists(final1)); // ilk dosya yayınlandı ve asla geri alınmadı
        Assert.Equal("sayfa 1", File.ReadAllText(final1));
        Assert.Equal("başka süreç", File.ReadAllText(final2)); // "başka süreç"e hiç dokunulmadı
        Assert.Equal([staged2], stagedFiles); // yalnızca yayınlanamamış, hâlâ sahip olunan dosya kalır (temizlik için)
    }

    [Fact]
    public async Task A_relative_or_unc_folder_is_rejected_without_writing_anything()
    {
        var exporter = new FakeAutosaveExporter();
        var relative = await Assert.ThrowsAsync<ExportFailedException>(() => AutosaveService.SaveAsync(exporter,
            [Page()], new AutosaveOptions { Enabled = true, Folder = "gorece-klasor" }, PdfExportOptions.Default, 92,
            DateTimeOffset.UtcNow, null, TestContext.Current.CancellationToken));
        Assert.Equal(ExportErrorKind.PathNotFound, relative.Kind);

        var unc = await Assert.ThrowsAsync<ExportFailedException>(() => AutosaveService.SaveAsync(exporter,
            [Page()], new AutosaveOptions { Enabled = true, Folder = @"\\sunucu\pay" }, PdfExportOptions.Default, 92,
            DateTimeOffset.UtcNow, null, TestContext.Current.CancellationToken));
        Assert.Equal(ExportErrorKind.PathNotFound, unc.Kind);
        Assert.Equal(0, exporter.PdfCalls);
    }

    [Fact]
    public async Task Malformed_exporter_output_with_the_wrong_file_count_fails_honestly()
    {
        var dir = NewDir();
        var exporter = new FakeAutosaveExporter { ReturnTooFewImageFiles = true };
        var options = new AutosaveOptions { Enabled = true, Folder = dir, Format = AutosaveFormat.Jpeg, FileNameTemplate = "Tarama" };

        var ex = await Assert.ThrowsAsync<ExportFailedException>(() => AutosaveService.SaveAsync(exporter,
            [Page("a.jpg"), Page("b.jpg")], options, PdfExportOptions.Default, 92, DateTimeOffset.UtcNow, null,
            TestContext.Current.CancellationToken));

        Assert.Equal(ExportErrorKind.InvalidOutput, ex.Kind);
        Assert.Empty(Directory.GetFileSystemEntries(dir));
    }

    [Fact]
    public async Task A_failed_export_leaves_no_staged_files_and_the_folder_stays_empty()
    {
        var dir = NewDir();
        var exporter = new FakeAutosaveExporter { Fail = true };
        var options = new AutosaveOptions { Enabled = true, Folder = dir, Format = AutosaveFormat.Pdf };

        await Assert.ThrowsAsync<ExportFailedException>(() => AutosaveService.SaveAsync(exporter, [Page()], options,
            PdfExportOptions.Default, 92, DateTimeOffset.UtcNow, null, TestContext.Current.CancellationToken));

        Assert.Empty(Directory.GetFileSystemEntries(dir));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Invalid_exporter_paths_or_partial_write_never_touch_foreign_files(bool failAfterWrite)
    {
        var dir = NewDir();
        var foreign = Path.Combine(dir, "existing.jpg");
        await File.WriteAllTextAsync(foreign, "untouched", TestContext.Current.CancellationToken);
        var exporter = new FakeAutosaveExporter { ForeignOutput = foreign, FailAfterFirstImage = failAfterWrite };
        var options = new AutosaveOptions { Enabled = true, Folder = dir, Format = AutosaveFormat.Jpeg };
        var ex = await Assert.ThrowsAsync<ExportFailedException>(() => AutosaveService.SaveAsync(exporter,
            [Page("a.jpg"), Page("b.jpg")], options, PdfExportOptions.Default, 92, DateTimeOffset.UtcNow, null,
            TestContext.Current.CancellationToken));
        Assert.Equal(failAfterWrite ? ExportErrorKind.DiskFull : ExportErrorKind.InvalidOutput, ex.Kind);
        Assert.Equal("untouched", await File.ReadAllTextAsync(foreign, TestContext.Current.CancellationToken));
        Assert.Equal([foreign], Directory.GetFileSystemEntries(dir));
    }

    private sealed class FakeAutosaveExporter : IDocumentExporter
    {
        public int PdfCalls { get; private set; }

        public bool Fail { get; set; }

        /// <summary>Bozuk dışa aktarıcı çıktısını simüle eder: beklenenden az dosya döner / simulates malformed output: fewer files than expected.</summary>
        public bool ReturnTooFewImageFiles { get; set; }
        public string? ForeignOutput { get; set; }
        public bool FailAfterFirstImage { get; set; }

        public TaskCompletionSource? Gate { get; set; }

        public async Task<PdfExportResult> ExportPdfAsync(IReadOnlyList<ExportPage> pages, string targetPath,
            PdfExportOptions options, IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
        {
            PdfCalls++;
            if (Gate is { } gate)
            {
                await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            if (Fail)
            {
                throw new ExportFailedException(ExportErrorKind.DiskFull);
            }

            await File.WriteAllTextAsync(targetPath, "sahte PDF · " + pages.Count, cancellationToken).ConfigureAwait(false);
            return new PdfExportResult(100, 50);
        }

        public async Task<IReadOnlyList<string>> ExportImagesAsync(IReadOnlyList<ExportPage> pages, string targetPath,
            ImageExportFormat format, int jpegQuality, IProgress<TransferProgress>? progress,
            CancellationToken cancellationToken)
        {
            var names = ExportFileNames.ForImages(targetPath, pages.Count, format);
            IReadOnlyList<string> produced = ReturnTooFewImageFiles && names.Count > 1 ? [names[0]] : names;
            foreach (var name in produced)
            {
                await File.WriteAllTextAsync(name, "sahte görüntü", cancellationToken).ConfigureAwait(false);
                if (FailAfterFirstImage)
                {
                    throw new ExportFailedException(ExportErrorKind.DiskFull);
                }
            }

            return ForeignOutput is { } foreign ? [foreign, .. produced.Skip(1)] : produced;
        }
    }
}
