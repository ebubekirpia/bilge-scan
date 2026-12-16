using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using NAPS2.Images;
using NAPS2.Images.Transforms;
using NAPS2.Ocr;
using NAPS2.Scan;

namespace BilgeScan.Infrastructure.Ocr;

/// <summary>
/// Yerel Tesseract (NAPS2.Sdk TesseractOcrEngine) ile çevrimdışı OCR (P005, D-065). Ağa hiçbir şey gönderilmez.
/// Kullanıcı döndürmesi tanımadan önce uygulanır, böylece yan taranmış sayfa doğru okunur. Geçici döndürülmüş görüntü
/// işlem biter bitmez silinir.
/// Offline OCR through the local Tesseract; the user rotation is applied before recognition.
/// </summary>
public sealed class TesseractRecognizer : ITextRecognizer
{
    /// <summary>Bir sayfa için en uzun süre / per-page time limit.</summary>
    public const double PageTimeoutSeconds = 180;

    // Defense in depth: keep OCR inputs well below the engine's 32767-pixel boundary.
    // This is not a substitute for updating Tesseract to a patched version.
    internal const int MaxOcrDimension = 16000;

    internal static bool IsSafeOcrSize(int width, int height) =>
        width > 0 && height > 0 && width <= MaxOcrDimension && height <= MaxOcrDimension &&
        (long)width * height <= Naps2DocumentImporter.MaxPixels;

    private readonly TesseractOcrEngine _engine;
    private readonly string _tesseractPath;
    private readonly string _tessdataPath;
    private readonly string? _additionalDataDirectory;
    private readonly ImageContext _imageContext;
    private readonly string _workRoot;

    public TesseractRecognizer(string tesseractPath, string tessdataPath, ImageContext imageContext, string workRoot, string? additionalDataDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tesseractPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tessdataPath);
        _engine = TesseractOcrEngine.Custom(tesseractPath, tessdataPath);
        _imageContext = imageContext;
        _workRoot = workRoot;
        _tesseractPath = tesseractPath;
        _tessdataPath = tessdataPath;
        _additionalDataDirectory = additionalDataDirectory;
    }

    public OcrAvailability Availability => new(
            File.Exists(_tesseractPath),
            File.Exists(Path.Combine(_tessdataPath, "tur.traineddata")),
            File.Exists(Path.Combine(_tessdataPath, "eng.traineddata")),
            _additionalDataDirectory is null ? null :
                OcrLanguagePacks.All.Where(p => OcrLanguagePacks.IsPresent(_additionalDataDirectory, p))
                    .Select(p => p.Language).ToHashSet());

    public bool CanInstallLanguages => _additionalDataDirectory is not null && File.Exists(_tesseractPath);

    public Task InstallLanguageAsync(OcrLanguage language, CancellationToken token) =>
        OcrLanguagePacks.InstallAsync(_additionalDataDirectory ?? throw new InvalidOperationException("Language-pack location unavailable."), language, token);

    public async Task<OcrPageResult?> RecognizeAsync(string imagePath, int displayRotation, OcrOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ArgumentNullException.ThrowIfNull(options);
        if (!Availability.Supports(options.Language))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var header = ImageHeader.TryRead(imagePath);
        if (header is not null && !IsSafeOcrSize(header.Width, header.Height))
            return null;

        var rotation = ((displayRotation % 360) + 360) % 360;
        var work = Path.Combine(_workRoot, "ocr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            // Never hand an externally named file directly to the OCR engine. A fresh
            // per-call directory isolates the input from adjacent zone/sidecar files.
            var input = Path.Combine(work, "page" + Path.GetExtension(imagePath));
            int width, height;
            using (var image = _imageContext.Load(imagePath))
            {
                if (!IsSafeOcrSize(image.Width, image.Height))
                    return null;
                cancellationToken.ThrowIfCancellationRequested();
                if (rotation != 0)
                {
                    input = Path.Combine(work, "page.png");
                    using var rotated = _imageContext.PerformTransform(image, new RotationTransform(rotation));
                    width = rotated.Width;
                    height = rotated.Height;
                    rotated.Save(input, ImageFileFormat.Png);
                }
                else
                {
                    width = image.Width;
                    height = image.Height;
                    File.Copy(imagePath, input);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();

            using var context = new ScanningContext(_imageContext) { TempFolderPath = work };
            var engine = _engine;
            if (options.Language is not (OcrLanguage.TurkishEnglish or OcrLanguage.Turkish or OcrLanguage.English))
            {
                if (_additionalDataDirectory is null || !OcrLanguagePacks.IsVerified(_additionalDataDirectory, OcrLanguagePacks.Get(options.Language)))
                    return null;
                engine = TesseractOcrEngine.Custom(_tesseractPath, _additionalDataDirectory);
            }
            var result = await engine.ProcessImage(context, input,
                new OcrParams(options.TesseractCode, OcrMode.Default, PageTimeoutSeconds), cancellationToken)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (result is null)
            {
                return null; // Tesseract hata verdi veya süre aşıldı / engine error or timeout
            }

            var words = new List<OcrWord>(result.Words.Count);
            foreach (var element in result.Words)
            {
                var text = element.Text?.Trim();
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                var (x, y, w, h) = element.Bounds;
                if (w > 0 && h > 0)
                {
                    words.Add(new OcrWord(text, x, y, w, h));
                }
            }

            return new OcrPageResult(width, height, words);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Oturum kapanışında temizlenir / cleaned at session end
            }
        }
    }
}
