using System.Reflection;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export.Imaging;
using NAPS2.Images;
using NAPS2.Images.Transforms;
using NAPS2.ImportExport;
using NAPS2.Pdf;
using NAPS2.Scan;
using NAPS2.Util;
using PdfSharpCore.Pdf.IO;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// NAPS2.Sdk ile PDF ve resim dışa aktarma (D-057).
/// <list type="bullet">
/// <item>PDF (D-059): taranmış/içe aktarılmış JPEG ve PNG sayfalar <see cref="StreamingPdfWriter"/> ile sabit bellekte,
/// yeniden kodlanmadan yazılır. Vektör PDF sayfası içeren belgelerde NAPS2 dışa aktarıcısı kullanılır:
/// sayfa dosyaları NAPS2'ye dönüşümsüz verilir; JPEG sayfalar yeniden kodlanmadan gömülür, 1 bit PNG
/// 1 bit kalır (JBIG2), içe aktarılmış vektör PDF sayfaları rasterleştirilmeden kopyalanır. Fiziksel ölçü
/// piksel/DPI'dan hesaplanır.</item>
/// <item>Döndürme tahribatsızdır: NAPS2 çıktısına PdfSharp ile yalnızca sayfa /Rotate özniteliği eklenir; görüntü
/// akışları aynen kopyalanır, yeniden kodlanmaz.</item>
/// <item>Resim: döndürme yoksa ve biçim aynıysa dosya aynen kopyalanır; aksi halde sayfa sayfa çözülür, döndürülür,
/// yazılır. TIFF çok sayfalıdır (sayfalar sırayla açılıp bırakılır).</item>
/// <item>Her çıktı <see cref="SafeFileWriter"/> ile geçici dosyaya yazılır ve doğrulanır.</item>
/// </list>
/// PDF/image export via NAPS2.Sdk without re-encoding; rotation via PDF /Rotate; safe temp-then-replace writes.
/// </summary>
public sealed class Naps2DocumentExporter : IDocumentExporter
{
    private readonly ImageContext _imageContext;
    private readonly string _workRoot;
    private readonly ITextRecognizer? _recognizer;

    public Naps2DocumentExporter(ImageContext imageContext, string workRoot, ITextRecognizer? recognizer = null)
    {
        _imageContext = imageContext;
        _workRoot = workRoot;
        _recognizer = recognizer;
    }

    public OcrAvailability OcrAvailability => _recognizer?.Availability ?? OcrAvailability.None;

    public bool SupportsIdCardPdf => true;
    public bool SupportsImageCombine => true;

    public Task ExportCombinedImagesAsync(IReadOnlyList<ExportPage> pages, string targetPath, bool sideBySide,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        var extension = Path.GetExtension(targetPath).ToLowerInvariant();
        if (pages.Count != 2 || pages.Any(p => p.VectorPdfPath is not null)
            || extension is not (".pdf" or ".jpg" or ".jpeg" or ".png"))
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        if (extension == ".pdf")
        {
            return IdCardPdfComposer.WriteAsync(pages, targetPath, this, _workRoot, cancellationToken, sideBySide);
        }

        var snapshot = pages.ToArray();
        return Task.Run(() => WriteCombinedRaster(snapshot, targetPath, sideBySide, extension, cancellationToken),
            cancellationToken);
    }

    private void WriteCombinedRaster(ExportPage[] pages, string targetPath, bool sideBySide, string extension,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (File.Exists(targetPath))
        {
            throw new ExportFailedException(ExportErrorKind.FileInUse);
        }

        var temp = SafeFileWriter.TempPathFor(targetPath);
        try
        {
            CheckSources(pages);
            // Ordinary two-page scans fit comfortably; reject huge images instead of silently downsampling.
            const long MaxPixels = 60_000_000;
            if (pages.Any(p => p.PixelWidth <= 0 || p.PixelHeight <= 0
                || (long)p.PixelWidth * p.PixelHeight > MaxPixels))
            {
                throw new ExportFailedException(ExportErrorKind.OutOfMemory);
            }

            PixelBuffer ReadPage(ExportPage page)
            {
                using var image = LoadRotated(page);
                if ((long)image.Width * image.Height > MaxPixels)
                {
                    throw new ExportFailedException(ExportErrorKind.OutOfMemory);
                }

                return PixelBuffer.Read(image, 0, 0);
            }

            var first = ReadPage(pages[0]);
            ct.ThrowIfCancellationRequested();
            var second = ReadPage(pages[1]);
            var width = sideBySide ? checked(first.Width + second.Width) : Math.Max(first.Width, second.Width);
            var height = sideBySide ? Math.Max(first.Height, second.Height) : checked(first.Height + second.Height);
            if ((long)width * height > MaxPixels || width > 32768 || height > 32768)
            {
                throw new ExportFailedException(ExportErrorKind.OutOfMemory);
            }

            var rgb = new byte[checked(width * height * 3)];
            Array.Fill(rgb, (byte)255);
            void Copy(PixelBuffer source, int x, int y)
            {
                for (var row = 0; row < source.Height; row++)
                {
                    ct.ThrowIfCancellationRequested();
                    var dest = ((y + row) * width + x) * 3;
                    if (source.Channels == 3)
                    {
                        Buffer.BlockCopy(source.Data, row * source.Width * 3, rgb, dest, source.Width * 3);
                    }
                    else
                    {
                        for (var col = 0; col < source.Width; col++)
                        {
                            var gray = source.Data[row * source.Width + col];
                            rgb[dest++] = gray;
                            rgb[dest++] = gray;
                            rgb[dest++] = gray;
                        }
                    }
                }
            }

            Copy(first, sideBySide ? 0 : (width - first.Width) / 2, sideBySide ? (height - first.Height) / 2 : 0);
            Copy(second, sideBySide ? first.Width : (width - second.Width) / 2,
                sideBySide ? (height - second.Height) / 2 : first.Height);
            var dpi = double.IsFinite(pages[0].Dpi) && pages[0].Dpi > 0 ? Math.Min(1200, pages[0].Dpi) : 300;
            if (extension == ".png")
            {
                PngWriter.WriteRgb(temp, rgb, width, height, dpi, ct);
            }
            else
            {
                File.WriteAllBytes(temp, JpegEncoder.Encode(rgb, width, height, 3, 92, subsample420: false, dpi));
            }

            ct.ThrowIfCancellationRequested();
            using (var output = _imageContext.Load(temp))
            {
                if (output.Width != width || output.Height != height)
                {
                    throw new ExportFailedException(ExportErrorKind.InvalidOutput);
                }
            }

            File.Move(temp, targetPath, overwrite: false);
        }
        catch (Exception ex)
        {
            SafeFileWriter.TryDelete(temp);
            throw SafeFileWriter.Map(ex);
        }
    }

    public Task ExportIdCardPdfAsync(IReadOnlyList<ExportPage> pages, string targetPath, CancellationToken cancellationToken)
        => IdCardPdfComposer.WriteAsync(pages, targetPath, this, _workRoot, cancellationToken);

    public async Task<PdfExportResult> ExportPdfAsync(IReadOnlyList<ExportPage> pages, string targetPath,
        PdfExportOptions options, IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        CheckSources(pages);
        var title = Path.GetFileNameWithoutExtension(targetPath);
        var hasVector = pages.Any(p => p.VectorPdfPath is not null);
        var canStream = CanStream(pages) || (hasVector && StreamVectorPages && CanStreamMixed(pages));
        if (options.Ocr is { } wanted)
        {
            // OCR isteği sessizce yok sayılmaz: bileşen yoksa veya belge desteklenmiyorsa baştan açık hata
            // An OCR request is never silently dropped.
            if (_recognizer is null || !_recognizer.Availability.Supports(wanted.Language))
            {
                throw new ExportFailedException(ExportErrorKind.OcrUnavailable);
            }

            if (!canStream)
            {
                throw new ExportFailedException(ExportErrorKind.OcrMixedDocument);
            }
        }

        if (canStream)
        {
            // Taranmış/içe aktarılmış görüntü sayfaları (ve vektör sayfalar, OI-30): önce profile göre hazırla (JPEG yeniden
            // kodlama, G4), sonra akışlı yazıcı (sabit bellek) / prepare per profile, then the streaming writer
            var spec = PdfProfiles.Spec(PdfProfiles.Normalize(options.Profile));
            var ocrPages = 0;
            var ocrFailed = 0;
            var resampled = 0;
            var minDpi = 0;
            await SafeFileWriter.WriteAsync(targetPath,
                async temp => (ocrPages, ocrFailed, resampled, minDpi) = await PrepareAndStreamAsync(pages, spec, options.Ocr, temp, title,
                    progress, cancellationToken).ConfigureAwait(false),
                temp =>
                {
                    if (hasVector)
                    {
                        VerifyStreamed(temp, pages);
                    }
                    else
                    {
                        StreamingPdfWriter.Verify(temp, pages.Count);
                    }
                },
                cancellationToken).ConfigureAwait(false);
            var preserved = options.Ocr is null ? 0 : pages.Count(p => p.VectorPdfPath is not null);
            return new PdfExportResult(SourceBytes(pages), new FileInfo(targetPath).Length, ocrPages, ocrFailed,
                resampled, minDpi, preserved);
        }

        // Vektör PDF sayfası veya desteklenmeyen görüntü: NAPS2 dışa aktarıcısı / NAPS2 exporter fallback.
        // Bu yol tüm sayfaları bellekte kurar (ölçüm, P006: çıktı boyutunun ≈5–8 katı). Bellek yetmeyecekse çökmeden ve hedefe
        // dokunmadan baştan açık hata verilir (OI-30).
        if (EstimateMemoryBytes(pages) > AvailableMemory() * MemoryBudgetFraction)
        {
            throw new ExportFailedException(ExportErrorKind.OutOfMemory);
        }

        await SafeFileWriter.WriteAsync(targetPath,
            temp => WritePdfAsync(pages, temp, title, progress, cancellationToken),
            temp => VerifyPdf(temp, pages), cancellationToken).ConfigureAwait(false);
        return new PdfExportResult(SourceBytes(pages), new FileInfo(targetPath).Length);
    }

    private async Task<(int OcrPages, int OcrFailed, int Resampled, int MinDpi)> PrepareAndStreamAsync(IReadOnlyList<ExportPage> pages,
        PdfProfileSpec spec, OcrOptions? ocrOptions, string temp, string title, IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        var work = Path.Combine(_workRoot, "export-" + Guid.NewGuid().ToString("N"));
        var phases = ocrOptions is null ? 2 : 3;
        try
        {
            var prepProgress = progress is null
                ? null
                : new DirectProgress(p => progress.Report(new TransferProgress(p.Done, pages.Count * phases)));
            var prepared = await PdfPagePreparer.PrepareAsync(pages, spec, _imageContext, work, prepProgress,
                cancellationToken).ConfigureAwait(false);

            // Çözünürlüğü düşürülen sayfalar (D-067): kullanıcıya bildirilir / pages whose resolution was reduced
            var resampled = 0;
            var minDpi = int.MaxValue;
            for (var i = 0; i < prepared.Count; i++)
            {
                if (prepared[i].Kind == PreparedKind.Jpeg && prepared[i].Page.PixelWidth < pages[i].PixelWidth)
                {
                    resampled++;
                    minDpi = Math.Min(minDpi, (int)Math.Round(prepared[i].Page.Dpi));
                }
            }

            IReadOnlyList<OcrPageResult?>? ocr = null;
            var failed = 0;
            if (ocrOptions is not null)
            {
                var ocrProgress = progress is null
                    ? null
                    : new DirectProgress(p => progress.Report(new TransferProgress(pages.Count + p.Done, pages.Count * phases)));
                ocr = await RecognizeAllAsync(pages, ocrOptions, ocrProgress, cancellationToken).ConfigureAwait(false);
                // Null for a preserved PDF page is intentional, not an OCR failure.
                failed = pages.Count(p => p.VectorPdfPath is null) - ocr.Count(r => r is not null);
            }

            var writeProgress = progress is null
                ? null
                : new DirectProgress(p => progress.Report(
                    new TransferProgress(pages.Count * (phases - 1) + p.Done, pages.Count * phases)));
            await Task.Run(() => StreamingPdfWriter.WriteAsync(prepared, temp, title, writeProgress, cancellationToken, ocr),
                cancellationToken).ConfigureAwait(false);
            return (ocr?.Count(r => r is not null) ?? 0, failed, resampled, resampled == 0 ? 0 : minDpi);
        }
        finally
        {
            TryDeleteDirectory(work);
        }
    }

    /// <summary>
    /// Tüm sayfaları tanır (en çok birkaç sayfa aynı anda). Bir sayfanın hatası belgeyi durdurmaz: o sayfa metinsiz kalır
    /// ve sonuçta bildirilir; iptal anında durur.
    /// </summary>
    private async Task<IReadOnlyList<OcrPageResult?>> RecognizeAllAsync(IReadOnlyList<ExportPage> pages,
        OcrOptions options, IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
    {
        var results = new OcrPageResult?[pages.Count];
        var done = 0;
        using var gate = new SemaphoreSlim(Math.Clamp(Environment.ProcessorCount / 2, 1, 3));
        var tasks = new List<Task>(pages.Count);
        try
        {
            for (var i = 0; i < pages.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Keep original PDF objects and existing text intact. A vector PDF may
                // have complex content or no text; do not infer coverage or rasterize it.
                if (pages[i].VectorPdfPath is not null)
                {
                    progress?.Report(new TransferProgress(Interlocked.Increment(ref done), pages.Count));
                    continue;
                }

                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                var index = i;
                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        results[index] = await _recognizer!.RecognizeAsync(pages[index].ImagePath, pages[index].Rotation,
                            options, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        results[index] = null; // yalnızca bu sayfa metinsiz / only this page loses its text
                    }
                    finally
                    {
                        progress?.Report(new TransferProgress(Interlocked.Increment(ref done), pages.Count));
                        gate.Release();
                    }
                }, cancellationToken));
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch
        {
            // Başlamış tanıma görevleri bitmeden çıkılmaz (çalışma klasörü altlarından silinmesin)
            await Task.WhenAll(tasks.Select(t => t.ContinueWith(_ => { }, TaskScheduler.Default))).ConfigureAwait(false);
            throw;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return results;
    }

    /// <summary>İlerlemeyi çağıran iş parçacığında hemen iletir (bağlam yakalamaz) / invokes the callback directly.</summary>
    private sealed class DirectProgress(Action<TransferProgress> report) : IProgress<TransferProgress>
    {
        public void Report(TransferProgress value) => report(value);
    }

    /// <summary>NAPS2 yolunun tahmini bellek ihtiyacı (ölçüm: kaynak boyutunun ≈6 katı) / estimated peak of the NAPS2 path.</summary>
    internal static long EstimateMemoryBytes(IReadOnlyList<ExportPage> pages) => SourceBytes(pages) * 6;

    internal const double MemoryBudgetFraction = 0.6;

    /// <summary>Vektör sayfalar akışlı yazılsın mı? Yalnızca önce/sonra ölçümü için kapatılır (OI-30) / measurement switch.</summary>
    internal bool StreamVectorPages { get; init; } = true;

    /// <summary>Kullanılabilir bellek: işletim sistemi/kapsayıcı sınırı, test için geçersiz kılınabilir.</summary>
    internal Func<long> AvailableMemory { get; init; } = () => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    /// <summary>Sayfa dosyalarının toplam boyutu (sıkıştırma öncesi) / total size of the page files.</summary>
    internal static long SourceBytes(IReadOnlyList<ExportPage> pages) =>
        pages.Sum(p => new FileInfo(p.VectorPdfPath ?? p.ImagePath).Length);

    /// <summary>Tüm sayfalar akışlı yazılabilir mi? / can every page be streamed?</summary>
    internal static bool CanStream(IReadOnlyList<ExportPage> pages) => pages.All(StreamingPdfWriter.CanWrite);

    /// <summary>
    /// Vektör sayfalar dahil tüm sayfalar akışlı yazılabilir mi? (OI-30: tek vektör sayfa artık bütün belgeyi
    /// bellek tüketen NAPS2 yoluna yöneltmez.) / can every page, vector pages included, be streamed?
    /// </summary>
    internal static bool CanStreamMixed(IReadOnlyList<ExportPage> pages) => pages.All(StreamingPdfWriter.CanWriteOrCopy);

    private static void VerifyStreamed(string path, IReadOnlyList<ExportPage> pages) => StreamingPdfWriter.VerifyDocument(path, pages);

    private async Task WritePdfAsync(IReadOnlyList<ExportPage> pages, string temp, string title,
        IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
    {
        var work = Path.Combine(_workRoot, "export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var images = new List<ProcessedImage>(pages.Count);
        try
        {
            using var context = new ScanningContext(_imageContext) { TempFolderPath = work };
            context.FileStorageManager = FileStorageManager.CreateFolder(Path.Combine(work, "pages"));
            var importer = new FileImporter(context);
            var total = pages.Count * 2;
            for (var i = 0; i < pages.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var page = pages[i];
                var image = await ImportFirstAsync(importer, page.VectorPdfPath ?? page.ImagePath, cancellationToken)
                    .ConfigureAwait(false);
                images.Add(page.VectorPdfPath is null ? WithPhysicalSize(image, page) : image);
                progress?.Report(new TransferProgress(i + 1, total));
            }

            var exportParams = new PdfExportParams
            {
                Metadata = new PdfMetadata { Creator = "Bilge Scan", Title = title },
            };
            var handler = new ProgressHandler(
                (current, max) => progress?.Report(new TransferProgress(pages.Count + Math.Min(current, pages.Count), total)),
                cancellationToken);
            // Döndürme veya vektör sayfa varsa sonraki geçişte sayfa geometrisi düzeltilir / fix geometry afterwards
            var fixGeometry = pages.Any(p => p.Rotation % 360 != 0 || p.VectorPdfPath is not null);
            var raw = fixGeometry ? Path.Combine(work, "ham.pdf") : temp;
            var ok = await new PdfExporter(context).Export(raw, images, exportParams, null, handler).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!ok)
            {
                throw new ExportFailedException(ExportErrorKind.InvalidOutput);
            }

            foreach (var image in images)
            {
                image.Dispose();
            }

            images.Clear();
            if (fixGeometry)
            {
                // Görüntü akışları aynen kopyalanır; yalnızca /Rotate (raster) ve vektör sayfanın kaynak geometrisi
                // yazılır. Streams untouched; only /Rotate and, for vector pages, the source geometry are set.
                using var doc = PdfReader.Open(raw, PdfDocumentOpenMode.Modify);
                for (var i = 0; i < pages.Count && i < doc.PageCount; i++)
                {
                    var page = pages[i];
                    if (page.VectorPdfPath is { } vector && PdfPageGeometry.TryReadFirstPage(vector) is { } geometry)
                    {
                        PdfPageGeometry.Apply(doc.Pages[i], geometry, page.Rotation);
                    }
                    else if (page.VectorPdfPath is null)
                    {
                        // Raster sayfa: yalnızca kullanıcı döndürmesi / raster page: only the user rotation
                        doc.Pages[i].Elements.SetInteger("/Rotate", PdfPageGeometry.Normalize(page.Rotation));
                        PdfPageGeometry.KeepBox(doc.Pages[i]);
                    }
                }

                doc.Save(temp);
            }
        }
        finally
        {
            foreach (var image in images)
            {
                image.Dispose();
            }

            TryDeleteDirectory(work);
        }
    }

    private static async Task<ProcessedImage> ImportFirstAsync(FileImporter importer, string path,
        CancellationToken cancellationToken)
    {
        ProcessedImage? first = null;
        await foreach (var image in importer.Import(path, new ImportParams(), cancellationToken).ConfigureAwait(false))
        {
            if (first is null)
            {
                first = image;
            }
            else
            {
                image.Dispose();
            }
        }

        return first ?? throw new ExportFailedException(ExportErrorKind.SourceMissing);
    }

    /// <summary>Fiziksel sayfa ölçüsü piksel/DPI'dan / physical page size from pixels and DPI.</summary>
    private static ProcessedImage WithPhysicalSize(ProcessedImage image, ExportPage page)
    {
        if (page.Dpi <= 0)
        {
            return image;
        }

        var size = new PageSize((decimal)(page.PixelWidth / page.Dpi), (decimal)(page.PixelHeight / page.Dpi),
            PageSizeUnit.Inch);
        return image.WithMetadata(image.Metadata with { PageSize = size }, disposeSelf: true);
    }

    /// <summary>
    /// Yazılan PDF doğrulanır: sayfa sayısı ve döndürmeler beklenenle aynı olmalı; aksi halde başarılı sayılmaz.
    /// Verifies page count and rotations before the target is replaced.
    /// </summary>
    internal static void VerifyPdf(string path, IReadOnlyList<ExportPage> pages)
    {
        using var doc = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        if (doc.PageCount != pages.Count)
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            var actual = PdfPageGeometry.Read(doc.Pages[i]);
            if (page.VectorPdfPath is null)
            {
                if (actual.Rotate != PdfPageGeometry.Normalize(page.Rotation))
                {
                    throw new ExportFailedException(ExportErrorKind.InvalidOutput);
                }
            }
            else if (PdfPageGeometry.TryReadFirstPage(page.VectorPdfPath) is { } source
                     && (actual.Rotate != PdfPageGeometry.Normalize(source.Rotate + page.Rotation)
                         || actual.IsLandscapeBox != source.IsLandscapeBox))
            {
                // Vektör sayfanın görünen yönü kaynakla aynı olmalı (çift döndürme yok) / no double rotation
                throw new ExportFailedException(ExportErrorKind.InvalidOutput,
                    new InvalidOperationException($"sayfa {i + 1}: kaynak {source}, çıktı {actual}"));
            }
        }
    }

    private static void CheckSources(IReadOnlyList<ExportPage> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        if (pages.Count == 0)
        {
            throw new ArgumentException("En az bir sayfa gerekir / at least one page required", nameof(pages));
        }

        if (pages.Any(p => !File.Exists(p.ImagePath) || (p.VectorPdfPath is { } v && !File.Exists(v))))
        {
            throw new ExportFailedException(ExportErrorKind.SourceMissing);
        }
    }

    // ---------------------------------------------------------------- Resim / images

    public async Task<IReadOnlyList<string>> ExportImagesAsync(IReadOnlyList<ExportPage> pages, string targetPath,
        ImageExportFormat format, int jpegQuality, IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        CheckSources(pages);
        var names = ExportFileNames.ForImages(targetPath, pages.Count, format);
        if (format == ImageExportFormat.Tiff)
        {
            await SafeFileWriter.WriteAsync(names[0], temp => Task.Run(() => WriteTiff(pages, temp, progress,
                    cancellationToken), cancellationToken),
                temp => VerifyImage(temp, pages[0]), cancellationToken).ConfigureAwait(false);
            return names;
        }

        var created = new List<string>();
        try
        {
            for (var i = 0; i < pages.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var page = pages[i];
                var existed = File.Exists(names[i]);
                await SafeFileWriter.WriteAsync(names[i],
                    temp => Task.Run(() => WriteImage(page, temp, format, jpegQuality), cancellationToken),
                    temp => VerifyImage(temp, page), cancellationToken).ConfigureAwait(false);
                if (!existed)
                {
                    created.Add(names[i]);
                }

                progress?.Report(new TransferProgress(i + 1, pages.Count));
            }
        }
        catch
        {
            // Yarım kalan çok dosyalı kayıtta bu işlemde yeni oluşturulanlar silinir / remove files new in this run
            foreach (var file in created)
            {
                SafeFileWriter.TryDelete(file);
            }

            throw;
        }

        return names;
    }

    private void WriteImage(ExportPage page, string temp, ImageExportFormat format, int jpegQuality)
    {
        var sourceFormat = ImageHeader.DetectFormat(page.ImagePath);
        var sameFormat = (format == ImageExportFormat.Jpeg && sourceFormat == "jpeg" && jpegQuality >= 90)
                         || (format == ImageExportFormat.Png && sourceFormat == "png");
        if (sameFormat && page.Rotation % 360 == 0)
        {
            // Yeniden kodlama yok: dosya aynen / no re-encoding: copied as-is
            File.Copy(page.ImagePath, temp, overwrite: true);
            return;
        }

        // Kaynak 1 bit ise çıktı da 1 bit (gereksiz 24 bit dönüşüm yok) / 1-bit sources stay 1-bit
        var bw = sourceFormat == "png" && ImageHeader.TryRead(page.ImagePath)?.BitDepth == 1;
        using var image = LoadRotated(page);
        var fileFormat = format == ImageExportFormat.Jpeg ? ImageFileFormat.Jpeg : ImageFileFormat.Png;
        image.Save(temp, fileFormat, new ImageSaveOptions
        {
            Quality = jpegQuality,
            PixelFormatHint = bw || image.PixelFormat == ImagePixelFormat.BW1 ? ImagePixelFormat.BW1 : ImagePixelFormat.Unknown,
        });
    }

    /// <summary>Sayfayı açar ve kayıpsız 90° katlarıyla döndürür; DPI korunur / loads and rotates losslessly.</summary>
    private IMemoryImage LoadRotated(ExportPage page)
    {
        var image = _imageContext.Load(page.ImagePath);
        var rotation = ((page.Rotation % 360) + 360) % 360;
        if (rotation != 0)
        {
            var rotated = _imageContext.PerformTransform(image, new RotationTransform(rotation));
            if (!ReferenceEquals(rotated, image))
            {
                image.Dispose();
            }

            image = rotated;
        }

        if (page.Dpi > 0)
        {
            image.SetResolution((float)page.Dpi, (float)page.Dpi);
        }

        return image;
    }

    private void WriteTiff(IReadOnlyList<ExportPage> pages, string temp, IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var frames = new LazyFrames(pages, LoadRotated, progress, cancellationToken);
        if (!_imageContext.TiffWriter.SaveTiff(frames, temp, TiffCompressionType.Auto, cancellationToken))
        {
            throw new ExportFailedException(ExportErrorKind.Cancelled);
        }
    }

    private void VerifyImage(string path, ExportPage page)
    {
        using var image = _imageContext.Load(path);
        var expectSwap = page.Rotation % 180 != 0;
        var width = expectSwap ? page.PixelHeight : page.PixelWidth;
        if (image.Width != width || image.Height != (expectSwap ? page.PixelWidth : page.PixelHeight))
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Oturum kapanışında temizlenir / cleaned when the session closes
        }
    }

    /// <summary>
    /// TIFF yazıcısına verilen sayfa listesi: sayfa yalnızca istendiğinde açılır, bir sonraki istenince öncekisi
    /// bırakılır; tüm sayfalar aynı anda bellekte tutulmaz.
    /// Lazy frame list for the TIFF writer: only the requested page is kept in memory.
    /// </summary>
    private sealed class LazyFrames(
        IReadOnlyList<ExportPage> pages,
        Func<ExportPage, IMemoryImage> load,
        IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken) : IList<IMemoryImage>, IDisposable
    {
        private int _index = -1;
        private IMemoryImage? _current;

        public IMemoryImage this[int index]
        {
            get
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (index != _index)
                {
                    _current?.Dispose();
                    _current = load(pages[index]);
                    _index = index;
                    progress?.Report(new TransferProgress(index + 1, pages.Count));
                }

                return _current!;
            }
            set => throw new NotSupportedException();
        }

        public int Count => pages.Count;

        public bool IsReadOnly => true;

        public IEnumerator<IMemoryImage> GetEnumerator()
        {
            for (var i = 0; i < pages.Count; i++)
            {
                yield return this[i];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public void Dispose() => _current?.Dispose();

        public int IndexOf(IMemoryImage item) => ReferenceEquals(item, _current) ? _index : -1;

        public bool Contains(IMemoryImage item) => ReferenceEquals(item, _current);

        public void CopyTo(IMemoryImage[] array, int arrayIndex) => throw new NotSupportedException();

        public void Add(IMemoryImage item) => throw new NotSupportedException();

        public void Clear() => throw new NotSupportedException();

        public void Insert(int index, IMemoryImage item) => throw new NotSupportedException();

        public bool Remove(IMemoryImage item) => throw new NotSupportedException();

        public void RemoveAt(int index) => throw new NotSupportedException();
    }
}

/// <summary>
/// NAPS2'nin içe aktardığı sayfanın dosya yolu (NAPS2 1.6.1'de iç özellik); bulunamazsa null.
/// File path of a NAPS2-imported page (internal in NAPS2 1.6.1); null if unavailable.
/// </summary>
internal static class Naps2Storage
{
    public static string? TryGetFilePath(ProcessedImage image)
    {
        var property = image.Storage.GetType().GetProperty("FullPath",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return property?.GetValue(image.Storage) as string;
    }
}
