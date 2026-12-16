namespace BilgeScan.Core.Documents;

/// <summary>
/// Dışa aktarılacak (veya yazdırılacak) sayfanın değişmez anlık görüntüsü. Dışa aktarma bu listeyle çalışır; belge
/// sırası işlem sırasında değişse bile çıktı etkilenmez.
/// Immutable snapshot of a page to export or print; export works on this list, never on the live document.
/// </summary>
/// <param name="ImagePath">Sayfa görüntüsü (JPEG/PNG) / page raster file.</param>
/// <param name="PixelWidth">Dosyadaki genişlik (döndürülmemiş) / stored width (unrotated).</param>
/// <param name="PixelHeight">Dosyadaki yükseklik / stored height.</param>
/// <param name="Dpi">Çözünürlük; fiziksel sayfa ölçüsü buradan hesaplanır / resolution for the physical page size.</param>
/// <param name="Rotation">Tahribatsız saat yönü döndürme (0/90/180/270) / non-destructive clockwise rotation.</param>
/// <param name="VectorPdfPath">
/// İçe aktarılmış vektör/metin PDF sayfası (tek sayfalık PDF); varsa PDF çıktısında rasterleştirilmeden kullanılır.
/// Imported vector PDF page; used as-is in PDF output.
/// </param>
public sealed record ExportPage(
    string ImagePath, int PixelWidth, int PixelHeight, double Dpi, int Rotation, string? VectorPdfPath = null);

/// <summary>Resim olarak kaydetme biçimi / image export format.</summary>
public enum ImageExportFormat
{
    Jpeg,
    Png,
    Tiff,
}

/// <summary>Dışa aktarma hatası türü (kullanıcıya anlaşılır mesaj) / export failure kind.</summary>
public enum ExportErrorKind
{
    Cancelled,
    DiskFull,
    AccessDenied,
    PathNotFound,
    FileInUse,
    SourceMissing,
    InvalidOutput,

    /// <summary>OCR bileşeni veya dil dosyası yok / OCR components or language data missing.</summary>
    OcrUnavailable,

    /// <summary>OCR, metin/vektör sayfa içeren belgede desteklenmiyor / OCR with vector pages unsupported.</summary>
    OcrMixedDocument,

    /// <summary>Bellek yetmiyor (ör. vektör sayfalı büyük belge) / not enough memory.</summary>
    OutOfMemory,
    Unknown,
}

/// <summary>Dışa aktarma başarısız; hedef dosyaya dokunulmamıştır / export failed; the target was not touched.</summary>
public sealed class ExportFailedException : Exception
{
    public ExportFailedException()
    {
    }

    public ExportFailedException(string message)
        : base(message)
    {
    }

    public ExportFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ExportFailedException(ExportErrorKind kind, Exception? innerException = null)
        : base(kind.ToString(), innerException)
    {
        Kind = kind;
    }

    public ExportErrorKind Kind { get; } = ExportErrorKind.Unknown;
}

/// <summary>İlerleme: tamamlanan / toplam / progress: done of total.</summary>
public sealed record TransferProgress(int Done, int Total);

/// <summary>
/// PDF ve resim dışa aktarma. Uygulamalar önce geçici dosyaya yazar, doğrular, sonra hedefi tek adımda oluşturur
/// veya değiştirir; başarısız kayıt mevcut hedef dosyaya zarar vermez (D-042, D-056).
/// PDF and image export; writes to a temp file, verifies, then creates/replaces the target in one step.
/// </summary>
public interface IDocumentExporter
{
    /// <summary>OCR bileşenlerinin durumu; yoksa "yok" / state of the OCR components (none by default).</summary>
    OcrAvailability OcrAvailability => OcrAvailability.None;

    bool SupportsIdCardPdf => false;

    bool SupportsImageCombine => false;

    Task ExportCombinedImagesAsync(IReadOnlyList<ExportPage> pages, string targetPath, bool sideBySide,
        CancellationToken cancellationToken)
        => Task.FromException(new ExportFailedException(ExportErrorKind.InvalidOutput));

    Task ExportIdCardPdfAsync(IReadOnlyList<ExportPage> pages, string targetPath, CancellationToken cancellationToken)
        => Task.FromException(new ExportFailedException(ExportErrorKind.InvalidOutput));

    Task<PdfExportResult> ExportPdfAsync(IReadOnlyList<ExportPage> pages, string targetPath, PdfExportOptions options,
        IProgress<TransferProgress>? progress, CancellationToken cancellationToken);

    /// <summary>
    /// JPEG/PNG: sayfa başına dosya (tek sayfada hedef adı, çok sayfada "Ad-001.png" …); TIFF: tek çok sayfalı dosya.
    /// Returns the written files.
    /// </summary>
    Task<IReadOnlyList<string>> ExportImagesAsync(IReadOnlyList<ExportPage> pages, string targetPath,
        ImageExportFormat format, int jpegQuality, IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken);
}

/// <summary>
/// Seçenek vermeyen çağrılar için yüksek kalite (yeniden kodlama yok) / calls without options use High quality.
/// </summary>
public static class DocumentExporterExtensions
{
    public static Task<PdfExportResult> ExportPdfAsync(this IDocumentExporter exporter, IReadOnlyList<ExportPage> pages,
        string targetPath, IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(exporter);
        return exporter.ExportPdfAsync(pages, targetPath, new PdfExportOptions(PdfQualityProfile.High), progress,
            cancellationToken);
    }
}

/// <summary>İçe aktarılan bir sayfa (oturum klasörüne kopyalanmış) / an imported page, copied into the session.</summary>
public sealed record ImportedPage(string ImagePath, int PixelWidth, int PixelHeight, double Dpi, string? VectorPdfPath,
    PdfFeatureLoss Lost = PdfFeatureLoss.None);

/// <summary>İçe aktarma hatası türü / import failure kind.</summary>
public enum ImportErrorKind
{
    NotFound,
    Unsupported,
    Corrupt,
    PasswordProtected,
    TooLarge,
    StorageError,
    Cancelled,
    HeicDecodeFailed,
}

public sealed class ImportFailedException : Exception
{
    public ImportFailedException()
    {
    }

    public ImportFailedException(string message)
        : base(message)
    {
    }

    public ImportFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ImportFailedException(ImportErrorKind kind, Exception? innerException = null)
        : base(kind.ToString(), innerException)
    {
        Kind = kind;
    }

    public ImportErrorKind Kind { get; } = ImportErrorKind.Corrupt;
}

/// <summary>
/// Parola korumalı PDF içe aktarırken, yalnızca o dosya için yerel ve maskelenmiş parola ister; UI iş parçacığını
/// bloklamadan çağrılır. Parola hiçbir yerde (günlük, pano, ayar, dosya adı, istisna) tutulmaz (D-065).
/// Asks for a password when a PDF turns out to be password-protected, local and masked to that file only;
/// must not block the UI thread. The password is never logged, persisted, put on the clipboard or named in a path.
/// </summary>
public interface IPdfPasswordPrompt
{
    /// <summary>
    /// attemptCount 1'den başlar (2+ önceki denemenin yanlış olduğunu gösterir); null dönüşü kullanıcının iptalidir.
    /// attemptCount starts at 1 (2+ means the previous attempt was wrong); a null result means the user cancelled.
    /// </summary>
    Task<string?> RequestPasswordAsync(string fileName, int attemptCount, CancellationToken cancellationToken);
}

/// <summary>
/// PDF, JPEG, PNG ve TIFF içe aktarma. Kaynak dosyaya dokunulmaz; sayfalar oturum klasörüne kopyalanır.
/// Imports PDF/JPEG/PNG/TIFF without touching the source; pages are copied into the session folder.
/// </summary>
public interface IDocumentImporter
{
    /// <summary>Desteklenen uzantılar / supported extensions.</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>
    /// <paramref name="passwordPrompt"/> verilmezse parola korumalı PDF <see cref="ImportErrorKind.PasswordProtected"/>
    /// ile başarısız olur (önceki davranış); verilirse yanlış parolada tekrar sorar, iptalde sayfa eklenmeden durur.
    /// Without <paramref name="passwordPrompt"/> a protected PDF fails with <see cref="ImportErrorKind.PasswordProtected"/>
    /// (previous behavior); with it, a wrong password asks again and cancelling adds no pages.
    /// </summary>
    IAsyncEnumerable<ImportedPage> ImportAsync(string filePath, IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken, IPdfPasswordPrompt? passwordPrompt = null);

    /// <summary>
    /// Dosyanın sayfa tabanlı kayıtta korunamayacak PDF özelliklerini (dosyaya dokunmadan) saptar; PDF olmayan dosyada yok.
    /// Detects PDF features page-based saving cannot keep, without touching the file.
    /// </summary>
    PdfFeatureLoss InspectFeatures(string filePath) => PdfFeatureLoss.None;
}

/// <summary>Windows yazdırma (standart yazdırma altyapısı) / printing through the standard Windows spooler.</summary>
public interface IPrintService
{
    IReadOnlyList<string> GetPrinters();

    string? DefaultPrinter { get; }

    Task PrintAsync(IReadOnlyList<ExportPage> pages, string printerName, string documentName,
        CancellationToken cancellationToken);
}

/// <summary>Çok sayfalı resim çıktısı için sıralı dosya adları / sequential names for multi-page image output.</summary>
public static class ExportFileNames
{
    public static string Extension(ImageExportFormat format) => format switch
    {
        ImageExportFormat.Jpeg => ".jpg",
        ImageExportFormat.Png => ".png",
        _ => ".tif",
    };

    /// <summary>
    /// "Belge.png" + 3 sayfa → Belge-001.png, Belge-002.png, Belge-003.png; tek sayfada ad aynen kalır; TIFF tek dosyadır.
    /// </summary>
    public static IReadOnlyList<string> ForImages(string targetPath, int pageCount, ImageExportFormat format)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        var dir = Path.GetDirectoryName(targetPath) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(targetPath);
        var ext = Extension(format);
        if (pageCount <= 1 || format == ImageExportFormat.Tiff)
        {
            return [Path.Combine(dir, stem + ext)];
        }

        var digits = Math.Max(3, pageCount.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
        return Enumerable.Range(1, pageCount)
            .Select(i => Path.Combine(dir, $"{stem}-{i.ToString("D" + digits, System.Globalization.CultureInfo.InvariantCulture)}{ext}"))
            .ToList();
    }

    /// <summary>Ayraçlarla bölünmüş PDF'ler için adlar: "Belge-1.pdf", "Belge-2.pdf" … / names for split PDFs.</summary>
    public static IReadOnlyList<string> ForSplitPdf(string targetPath, int partCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        var dir = Path.GetDirectoryName(targetPath) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(targetPath);
        return Enumerable.Range(1, partCount)
            .Select(i => Path.Combine(dir, $"{stem}-{i.ToString(System.Globalization.CultureInfo.InvariantCulture)}.pdf"))
            .ToList();
    }
}

/// <summary>
/// İçe aktarılan PDF'te, sayfa tabanlı kayıtta korunamayan belge düzeyi özellikler (R2, OI-41). Kayıt öncesi kullanıcıya
/// bildirilir; varsayılan davranış iptaldir. Features of an imported PDF that page-based saving cannot keep.
/// </summary>
[Flags]
public enum PdfFeatureLoss
{
    None = 0,

    /// <summary>Etkileşimli form alanları: görünümleri korunur, doldurulamaz / interactive fields become static.</summary>
    Forms = 1,

    /// <summary>Yer imleri (içindekiler) / bookmarks.</summary>
    Bookmarks = 2,

    /// <summary>Sayfalar arası/belge içi bağlantılar / links inside the document.</summary>
    InternalLinks = 4,

    /// <summary>Dijital imza: belge yeniden yazıldığı için imza geçersiz olur / digital signature is invalidated.</summary>
    Signature = 8,

    /// <summary>Gömülü dosya, JavaScript, açılış eylemi / attachments, scripts, open action.</summary>
    ActiveContent = 16,

    /// <summary>Kaynak tam incelenemedi (büyük, şifreli, okunamayan): kayıp olmadığı doğrulanamaz / source could not be fully inspected.</summary>
    Unknown = 32,
}
