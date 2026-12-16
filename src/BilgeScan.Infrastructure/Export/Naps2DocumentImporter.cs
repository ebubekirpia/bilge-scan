using System.Runtime.CompilerServices;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Storage;
using NAPS2.Images;
using NAPS2.ImportExport;
using NAPS2.Pdf;
using NAPS2.Scan;
using NAPS2.Util;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// PDF, JPEG, PNG ve TIFF içe aktarma (D-058). Kaynak dosyaya yalnızca okunarak erişilir; sayfalar oturum klasörüne
/// kopyalanır.
/// <list type="bullet">
/// <item>JPEG/PNG: dosya aynen kopyalanır (yeniden kodlama yok); boyut başlıktan okunur.</item>
/// <item>TIFF: her kare kayıpsız PNG olur (S/B kareler 1 bit).</item>
/// <item>PDF (pdfium, NAPS2): yalnızca görüntüden oluşan sayfanın görüntüsü aynen çıkarılır; metin/vektör sayfa
/// rasterleştirilmeden tek sayfalık PDF olarak saklanır (PDF çıktısında aynen kullanılır) ve önizleme için 300 DPI
/// çizilir.</item>
/// <item>Sınırlar: dosya en çok <see cref="MaxFileBytes"/>, görüntü en çok <see cref="MaxPixels"/> piksel, PDF en çok
/// <see cref="MaxPages"/> sayfa; sayfalar tek tek işlenir.</item>
/// </list>
/// Imports PDF/JPEG/PNG/TIFF page by page without touching the source; vector PDF pages stay vector.
/// </summary>
public sealed class Naps2DocumentImporter : IDocumentImporter
{
    public const long MaxFileBytes = 1L << 30;
    public const long MaxPixels = 150_000_000;
    public const int MaxPages = 2000;

    private readonly ImageContext _imageContext;
    private readonly SessionPageStore _store;
    private readonly Action<string, string>? _decodeWebp;

    public Naps2DocumentImporter(ImageContext imageContext, SessionPageStore store, Action<string, string>? decodeWebp = null)
    {
        _imageContext = imageContext;
        _store = store;
        _decodeWebp = decodeWebp;
    }

    public PdfFeatureLoss InspectFeatures(string filePath) =>
        string.Equals(Path.GetExtension(filePath), ".pdf", StringComparison.OrdinalIgnoreCase)
            ? PdfFeatureScanner.Scan(filePath)
            : PdfFeatureLoss.None;

    public IReadOnlyList<string> Extensions => _decodeWebp is null
        ? [".pdf", ".jpg", ".jpeg", ".jfif", ".png", ".tif", ".tiff", ".heic", ".heif"]
        : QuickFileProcessor.Extensions;

    public async IAsyncEnumerable<ImportedPage> ImportAsync(string filePath, IProgress<TransferProgress>? progress,
        [EnumeratorCancellation] CancellationToken cancellationToken, IPdfPasswordPrompt? passwordPrompt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
        {
            throw new ImportFailedException(ImportErrorKind.NotFound);
        }

        if (new FileInfo(filePath).Length > MaxFileBytes)
        {
            throw new ImportFailedException(ImportErrorKind.TooLarge);
        }

        var format = Guard(() => ImageHeader.DetectFormat(filePath));
        switch (format)
        {
            case "jpeg" or "png":
                yield return CopyImage(filePath, format);
                progress?.Report(new TransferProgress(1, 1));
                break;
            case "webp" when _decodeWebp is not null:
                cancellationToken.ThrowIfCancellationRequested();
                var png = Store("png", temp => _decodeWebp(filePath, temp));
                var header = Guard(() => ImageHeader.TryRead(png)) ?? throw new ImportFailedException(ImportErrorKind.Corrupt);
                yield return new ImportedPage(png, header.Width, header.Height,
                    ImageHeader.SanitizeDpi(header.Dpi, header.Width, header.Height), null);
                progress?.Report(new TransferProgress(1, 1));
                break;
            case "heic":
                cancellationToken.ThrowIfCancellationRequested();
                var heicPng = Store("png", temp => WindowsHeicDecoder.ConvertToPng(filePath, temp, cancellationToken));
                var heicHeader = Guard(() => ImageHeader.TryRead(heicPng)) ?? throw new ImportFailedException(ImportErrorKind.Corrupt);
                yield return new ImportedPage(heicPng, heicHeader.Width, heicHeader.Height,
                    ImageHeader.SanitizeDpi(heicHeader.Dpi, heicHeader.Width, heicHeader.Height), null);
                progress?.Report(new TransferProgress(1, 1));
                break;
            case "tiff":
                await foreach (var page in ImportTiffAsync(filePath, progress, cancellationToken).ConfigureAwait(false))
                {
                    yield return page;
                }

                break;
            case "pdf":
                await foreach (var page in ImportPdfAsync(filePath, progress, passwordPrompt, cancellationToken)
                    .ConfigureAwait(false))
                {
                    yield return page;
                }

                break;
            default:
                throw new ImportFailedException(ImportErrorKind.Unsupported);
        }
    }

    private ImportedPage CopyImage(string filePath, string format)
    {
        var header = Guard(() => ImageHeader.TryRead(filePath)) ?? throw new ImportFailedException(ImportErrorKind.Corrupt);
        if (header.Width <= 0 || header.Height <= 0)
        {
            throw new ImportFailedException(ImportErrorKind.Corrupt);
        }

        if ((long)header.Width * header.Height > MaxPixels)
        {
            throw new ImportFailedException(ImportErrorKind.TooLarge);
        }

        // Görüntünün gerçekten çözülebildiği önce doğrulanır (bozuk dosya belgeye girmez) / decode check first
        Guard(() =>
        {
            using var check = _imageContext.Load(filePath);
            return check.Width;
        });
        var target = Store(format == "jpeg" ? "jpg" : "png", temp => File.Copy(filePath, temp, overwrite: true));
        return new ImportedPage(target, header.Width, header.Height,
            ImageHeader.SanitizeDpi(header.Dpi, header.Width, header.Height), null);
    }

    private async IAsyncEnumerable<ImportedPage> ImportTiffAsync(string filePath, IProgress<TransferProgress>? progress,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var count = 0;
        var frames = _imageContext.LoadFrames(filePath, cancellationToken).ConfigureAwait(false);
        await using var enumerator = frames.GetAsyncEnumerator();
        while (true)
        {
            IMemoryImage frame;
            try
            {
                if (!await enumerator.MoveNextAsync())
                {
                    break;
                }

                frame = enumerator.Current;
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not ImportFailedException)
            {
                throw new ImportFailedException(ImportErrorKind.Corrupt, ex);
            }

            using (frame)
            {
                if (++count > MaxPages)
                {
                    throw new ImportFailedException(ImportErrorKind.TooLarge);
                }

                var bw = frame.PixelFormat == ImagePixelFormat.BW1;
                var target = Store("png", temp => frame.Save(temp, ImageFileFormat.Png,
                    new ImageSaveOptions { PixelFormatHint = bw ? ImagePixelFormat.BW1 : ImagePixelFormat.Unknown }));
                var dpi = ImageHeader.SanitizeDpi(frame.HorizontalResolution, frame.Width, frame.Height);
                progress?.Report(new TransferProgress(count, count));
                yield return new ImportedPage(target, frame.Width, frame.Height, dpi, null);
            }
        }
    }

    private async IAsyncEnumerable<ImportedPage> ImportPdfAsync(string filePath, IProgress<TransferProgress>? progress,
        IPdfPasswordPrompt? passwordPrompt, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var work = Path.Combine(_store.TempDirectory, "import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var passwords = new PasswordBridge(passwordPrompt, filePath, cancellationToken);
        try
        {
            using var context = new ScanningContext(_imageContext) { TempFolderPath = work };
            context.FileStorageManager = FileStorageManager.CreateFolder(Path.Combine(work, "pages"));
            var importer = new PdfImporter(context, passwords);
            var handler = new ProgressHandler((current, max) => progress?.Report(new TransferProgress(current, max)),
                cancellationToken);
            await using var enumerator = importer.Import(filePath, new ImportParams(), handler).GetAsyncEnumerator(cancellationToken);
            var count = 0;
            using var jpegs = new PdfJpegSource(filePath);
            var lost = PdfFeatureScanner.Scan(filePath);
            while (true)
            {
                ProcessedImage image;
                try
                {
                    if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                    {
                        break;
                    }

                    image = enumerator.Current;
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not ImportFailedException)
                {
                    throw new ImportFailedException(
                        passwords.WasAsked ? ImportErrorKind.PasswordProtected : ImportErrorKind.Corrupt, ex);
                }

                using (image)
                {
                    if (++count > MaxPages)
                    {
                        throw new ImportFailedException(ImportErrorKind.TooLarge);
                    }

                    yield return StorePdfPage(image, jpegs, filePath, count - 1) with { Lost = lost };
                }
            }

            if (count == 0)
            {
                throw new ImportFailedException(passwords.WasAsked ? ImportErrorKind.PasswordProtected : ImportErrorKind.Corrupt);
            }
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Oturum kapanışında temizlenir / cleaned with the session
            }
        }
    }

    private ImportedPage StorePdfPage(ProcessedImage image, PdfJpegSource jpegs, string sourcePdf, int pageIndex)
    {
        var path = Naps2Storage.TryGetFilePath(image);
        var extension = path is null ? null : Path.GetExtension(path).ToLowerInvariant();
        if (path is not null && extension is ".jpg" or ".jpeg" or ".png" && ImageHeader.TryRead(path) is { } header)
        {
            // Yalnızca görüntüden oluşan sayfa. JPEG, PDF'teki baytlarıyla aynen alınır (NAPS2 çıkarırken yeniden
            // kodlar); boyutu tutarsa kullanılır. Image-only page: the JPEG is taken byte-for-byte from the PDF.
            var raw = extension is ".jpg" or ".jpeg" ? jpegs.TryGet(pageIndex, header.Width, header.Height) : null;
            var target = raw is not null
                ? Store("jpg", temp => File.WriteAllBytes(temp, raw))
                : Store(extension == ".png" ? "png" : "jpg", temp => File.Copy(path, temp, overwrite: true));
            var dpi = image.Metadata.PageSize is { WidthInInches: > 0 } size
                ? header.Width / (double)size.WidthInInches
                : header.Dpi;
            return new ImportedPage(target, header.Width, header.Height,
                ImageHeader.SanitizeDpi(dpi, header.Width, header.Height), null);
        }

        // Metin/vektör sayfa: PDF olarak korunur, önizleme için çizilir / vector page kept as PDF, rendered for preview
        // Sayfa, kaynak PDF'ten geometrisi (MediaBox, /Rotate) aynen korunarak çıkarılır; PdfSharp okuyamazsa (ör.
        // şifreli) NAPS2'nin çıkardığı sayfa kullanılır. Extracted with its exact geometry; NAPS2's copy as fallback.
        string? vector = null;
        if (path is not null && extension == ".pdf")
        {
            vector = Store("pdf", temp =>
            {
                if (!PdfPageGeometry.TryExtractPage(sourcePdf, pageIndex, temp))
                {
                    File.Copy(path, temp, overwrite: true);
                }
            });
        }

        using var rendered = image.Render();
        var raster = Store("png", temp => rendered.Save(temp, ImageFileFormat.Png, new ImageSaveOptions()));
        var renderedDpi = rendered.HorizontalResolution > 1 ? rendered.HorizontalResolution : 300;
        return new ImportedPage(raster, rendered.Width, rendered.Height,
            ImageHeader.SanitizeDpi(renderedDpi, rendered.Width, rendered.Height), vector);
    }

    private string Store(string extension, Action<string> write)
    {
        try
        {
            return _store.WriteAtomically(extension, write);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ImportFailedException(ImportErrorKind.StorageError, ex);
        }
    }

    private static T Guard<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is not ImportFailedException and not OperationCanceledException
                                       and not OutOfMemoryException)
        {
            throw new ImportFailedException(ImportErrorKind.Corrupt, ex);
        }
    }

    /// <summary>
    /// PDF sayfasındaki tek JPEG görüntünün ham baytları (PdfSharp). Açılamazsa veya sayfa uygun değilse null.
    /// Raw bytes of a page's single DCT image, read with PdfSharp; null when unavailable.
    /// </summary>
    private sealed class PdfJpegSource(string path) : IDisposable
    {
        private PdfSharpCore.Pdf.PdfDocument? _doc;
        private PdfLazyJpegSource? _lazy;
        private bool _lazyTried;
        private bool _failed;

        public byte[]? TryGet(int pageIndex, int width, int height)
        {
            if (_failed)
            {
                return null;
            }

            // Önce hafif okuyucu (OI-38): belgeyi belleğe almadan yalnızca bu sayfanın görüntüsünü okur. Dosya biçimi
            // desteklenmiyorsa (çapraz başvuru akışı, şifreli, kalıtılan kaynak) eski PdfSharp yoluna düşülür.
            if (!_lazyTried)
            {
                _lazyTried = true;
                _lazy = PdfLazyJpegSource.TryOpen(path);
            }

            if (_lazy is not null)
            {
                switch (_lazy.TryGet(pageIndex, width, height, out var jpeg))
                {
                    case LazyJpegStatus.Found:
                        return jpeg;
                    case LazyJpegStatus.NoMatch:
                        return null;
                    default:
                        _lazy.Dispose();
                        _lazy = null;
                        break;
                }
            }

            try
            {
                _doc ??= PdfSharpCore.Pdf.IO.PdfReader.Open(path, PdfSharpCore.Pdf.IO.PdfDocumentOpenMode.Import);
                if (pageIndex >= _doc.PageCount)
                {
                    return null;
                }

                var xobjects = _doc.Pages[pageIndex].Resources.Elements.GetDictionary("/XObject");
                var images = xobjects?.Elements.Keys
                    .Select(k => xobjects.Elements.GetReference(k)?.Value as PdfSharpCore.Pdf.PdfDictionary)
                    .Where(d => d?.Elements.GetName("/Subtype") == "/Image")
                    .ToList();
                if (images is not { Count: 1 } || images[0] is not { } image
                    || image.Elements["/Filter"] is not PdfSharpCore.Pdf.PdfName { Value: "/DCTDecode" }
                    || image.Elements.GetInteger("/Width") != width || image.Elements.GetInteger("/Height") != height)
                {
                    return null;
                }

                return image.Stream?.Value;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _failed = true;
                return null;
            }
        }

        public void Dispose()
        {
            _lazy?.Dispose();
            _doc?.Dispose();
        }
    }

    /// <summary>
    /// NAPS2'nin eşzamanlı parola isteğini <see cref="IPdfPasswordPrompt"/>'un UI iş parçacığını bloklamayan
    /// eşzamansız iletişim kutusuna bağlar. Yalnızca BU arka plan iş parçacığı yanıtı bekler (UI donmaz); yanlış
    /// parolada NAPS2 artan attemptCount ile tekrar çağırır. Parola hiçbir yerde saklanmaz veya günlüğe yazılmaz.
    /// Bridges NAPS2's synchronous password request to the async, UI-thread-safe <see cref="IPdfPasswordPrompt"/>;
    /// only this background thread blocks while waiting. NAPS2 retries with an increasing attemptCount on a wrong
    /// password. The password is never stored or logged anywhere.
    /// </summary>
    private sealed class PasswordBridge(IPdfPasswordPrompt? prompt, string filePath, CancellationToken cancellationToken)
        : IPdfPasswordProvider
    {
        public bool WasAsked { get; private set; }

        public bool ProvidePassword(string fileName, int attemptCount, out string password)
        {
            WasAsked = true;
            password = string.Empty;
            if (prompt is null)
            {
                return false;
            }

            // fileName burada NAPS2'nin dahili (genelde geçici) yolu olabilir; kullanıcıya özgün dosya adı gösterilir.
            var entered = prompt.RequestPasswordAsync(Path.GetFileName(filePath), attemptCount + 1, cancellationToken)
                .ConfigureAwait(false).GetAwaiter().GetResult();
            if (string.IsNullOrEmpty(entered))
            {
                return false; // kullanıcı iptal etti / the user cancelled
            }

            password = entered;
            return true;
        }
    }
}
