using BilgeScan.App.Services;
using BilgeScan.Core.Documents;

namespace BilgeScan.Tests.Support;

/// <summary>
/// Belge işlemleri için SİMÜLASYON hizmetleri: dışa aktarma çağrıları kaydedilir, içe aktarma deneme sayfaları
/// verir, yazdırma fiziksel yazıcıya hiçbir şey göndermez. SIMULATION services; printing never reaches a printer.
/// </summary>
internal sealed class FakeDocumentServices
{
    public FakeExporter Exporter { get; } = new();
    public FakeImporter Importer { get; } = new();
    public FakePrinter Printer { get; } = new();
    public FakeDialogs Dialogs { get; } = new();
    public List<string> Deleted { get; } = [];
    public FakeEnhancer Enhancer { get; } = new();

    public FakeEmailComposer Email { get; } = new();

    public FakeRecognizer Recognizer { get; } = new();

    /// <summary>Testler: iyileştirici kullanılamıyor senaryosu (ör. eksik bağımlılık) / enhancer unavailable.</summary>
    public bool DisableEnhancer { get; set; }

    /// <summary>Testler: bağımsız metin tanıma bileşeni yok senaryosu / independent recognizer unavailable.</summary>
    public bool DisableRecognizer { get; set; }

    public DocumentServices Services =>
        new(Exporter, Importer, Printer, Dialogs, Deleted.Add, DisableEnhancer ? null : Enhancer, null, Email,
            DisableRecognizer ? null : Recognizer);

    public static string NewDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-p004-ui", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}

internal sealed class FakeExporter : IDocumentExporter
{
    public List<(string Path, IReadOnlyList<ExportPage> Pages)> PdfCalls { get; } = [];
    public List<(string Path, IReadOnlyList<ExportPage> Pages)> IdCardCalls { get; } = [];
    public bool SupportsIdCardPdf => true;
    public bool SupportsImageCombine => true;
    public List<(string Path, IReadOnlyList<ExportPage> Pages, bool Horizontal)> CombineCalls { get; } = [];

    public async Task ExportCombinedImagesAsync(IReadOnlyList<ExportPage> pages, string targetPath, bool sideBySide,
        CancellationToken cancellationToken)
    {
        CombineCalls.Add((targetPath, pages, sideBySide));
        await File.WriteAllTextAsync(targetPath, "fake combined image", cancellationToken).ConfigureAwait(false);
    }

    public async Task ExportIdCardPdfAsync(IReadOnlyList<ExportPage> pages, string targetPath, CancellationToken cancellationToken)
    {
        IdCardCalls.Add((targetPath, pages));
        await File.WriteAllTextAsync(targetPath, "%PDF-1.7 fake ID card", cancellationToken).ConfigureAwait(false);
    }
    public List<(string Path, ImageExportFormat Format, int Quality, IReadOnlyList<ExportPage> Pages)> ImageCalls { get; } = [];

    /// <summary>Bu çağrı numarasında (1'den) hata / fail on this PDF call number.</summary>
    public int FailOnCall { get; set; }
    public ExportErrorKind FailKind { get; set; } = ExportErrorKind.DiskFull;

    /// <summary>Verilirse dışa aktarma iptal edilene kadar bekler / when set, waits until cancelled.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public List<PdfExportOptions> PdfOptions { get; } = [];
    public PdfExportResult? PdfResultOverride { get; set; }

    /// <summary>Sahte OCR bileşenleri (varsayılan: yok) / simulated OCR components.</summary>
    public OcrAvailability OcrAvailability { get; set; } = OcrAvailability.None;

    public async Task<PdfExportResult> ExportPdfAsync(IReadOnlyList<ExportPage> pages, string targetPath,
        PdfExportOptions options, IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
    {
        PdfCalls.Add((targetPath, pages));
        PdfOptions.Add(options);
        if (Gate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (PdfCalls.Count == FailOnCall)
        {
            throw new ExportFailedException(FailKind, null);
        }

        progress?.Report(new TransferProgress(pages.Count, pages.Count));
        await File.WriteAllTextAsync(targetPath, "%PDF-1.7 fake " + pages.Count, cancellationToken).ConfigureAwait(false);
        return PdfResultOverride ?? new PdfExportResult(1000L * pages.Count, 400L * pages.Count);
    }

    public async Task<IReadOnlyList<string>> ExportImagesAsync(IReadOnlyList<ExportPage> pages, string targetPath,
        ImageExportFormat format, int jpegQuality, IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        ImageCalls.Add((targetPath, format, jpegQuality, pages));
        var names = ExportFileNames.ForImages(targetPath, pages.Count, format);
        foreach (var name in names)
        {
            await File.WriteAllTextAsync(name, "fake", cancellationToken).ConfigureAwait(false);
        }

        return names;
    }
}

internal sealed class FakeImporter : IDocumentImporter
{
    public List<string> Calls { get; } = [];

    /// <summary>Dosya adı → hata / per-file failures.</summary>
    public Dictionary<string, ImportErrorKind> Failures { get; } = [];

    /// <summary>Dosya adı → sayfa sayısı (varsayılan 1) / pages per file.</summary>
    public Dictionary<string, int> PageCounts { get; } = [];

    /// <summary>Dosya adı → korunamayan PDF özellikleri / lost features per file.</summary>
    public Dictionary<string, PdfFeatureLoss> Lost { get; } = [];

    /// <summary>Vektör PDF sayfası üreten dosya adları / files whose pages are vector.</summary>
    public HashSet<string> VectorFiles { get; } = [];

    public PdfFeatureLoss InspectFeatures(string filePath) => Lost.GetValueOrDefault(Path.GetFileName(filePath));

    public IReadOnlyList<string> Extensions { get; } = [".pdf", ".jpg", ".jpeg", ".png", ".tif", ".tiff"];

    /// <summary>Dosya adı → gerçek parola (verilirse ve doğru parola girilene kadar PasswordProtected fırlatılır).
    /// File name → the real password (when set, throws PasswordProtected until the right password is supplied).</summary>
    public Dictionary<string, string> RequiredPasswords { get; } = [];

    /// <summary>Dosya adı → istenen parola istekleri (dosya adı, deneme sayısı) / recorded password requests.</summary>
    public List<(string FileName, int AttemptCount)> PasswordRequests { get; } = [];

    public async IAsyncEnumerable<ImportedPage> ImportAsync(string filePath, IProgress<TransferProgress>? progress,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken,
        IPdfPasswordPrompt? passwordPrompt = null)
    {
        Calls.Add(filePath);
        var name = Path.GetFileName(filePath);
        if (RequiredPasswords.TryGetValue(name, out var required))
        {
            var attempt = 0;
            while (true)
            {
                attempt++;
                if (passwordPrompt is null)
                {
                    throw new ImportFailedException(ImportErrorKind.PasswordProtected, null);
                }

                PasswordRequests.Add((name, attempt));
                var entered = await passwordPrompt.RequestPasswordAsync(name, attempt, cancellationToken)
                    .ConfigureAwait(false);
                if (entered is null)
                {
                    throw new ImportFailedException(ImportErrorKind.PasswordProtected, null); // kullanıcı iptal etti
                }

                if (entered == required)
                {
                    break;
                }
            }
        }

        var count = PageCounts.GetValueOrDefault(name, 1);
        var sources = TestHelpers.CreateDemoPages(Math.Max(1, count));
        for (var i = 0; i < count; i++)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            if (i == count - 1 && Failures.TryGetValue(name, out var kind))
            {
                throw new ImportFailedException(kind, null);
            }

            // Oturum deposundaki kopya gibi: kaynak dosyaya dokunulmaz / a copy, the source is untouched
            var copy = Path.Combine(FakeDocumentServices.NewDir(), $"page-{i + 1}.png");
            File.Copy(sources[i], copy);
            var vector = VectorFiles.Contains(name) ? Path.ChangeExtension(copy, ".pdf") : null;
            if (vector is not null)
            {
                File.WriteAllBytes(vector, "%PDF-1.4\n"u8.ToArray());
            }

            yield return new ImportedPage(copy, 1240, 1754, 150, vector, Lost.GetValueOrDefault(name));
        }
    }
}

internal sealed class FakePrinter : IPrintService
{
    public List<(IReadOnlyList<ExportPage> Pages, string Printer, string Title)> Jobs { get; } = [];
    public bool Fail { get; set; }

    public IReadOnlyList<string> GetPrinters() => ["Ofis Yazıcısı", "Microsoft Print to PDF"];

    public string? DefaultPrinter => "Microsoft Print to PDF";

    public Task PrintAsync(IReadOnlyList<ExportPage> pages, string printerName, string documentName,
        CancellationToken cancellationToken)
    {
        if (Fail)
        {
            throw new InvalidOperationException("printer offline");
        }

        Jobs.Add((pages, printerName, documentName));
        return Task.CompletedTask;
    }
}

internal sealed class FakeDialogs : IFileDialogService
{
    /// <summary>Sıradaki kaydetme yanıtları (null = iptal) / queued save answers.</summary>
    public Queue<string?> SaveAnswers { get; } = new();
    public IReadOnlyList<string> OpenAnswer { get; set; } = [];
    public List<(string Title, string Suggested, string? Folder)> SaveRequests { get; } = [];
    public List<string> Opened { get; } = [];
    public List<string> Shown { get; } = [];

    public Task<string?> PickSaveFileAsync(string title, string suggestedName, string? startFolder,
        IReadOnlyList<FileTypeChoice> types)
    {
        SaveRequests.Add((title, suggestedName, startFolder));
        return Task.FromResult(SaveAnswers.Count > 0 ? SaveAnswers.Dequeue() : null);
    }

    public Task<IReadOnlyList<string>> PickOpenFilesAsync(string title, string? startFolder, FileTypeChoice types) =>
        Task.FromResult(OpenAnswer);

    /// <summary>Sıradaki klasör yanıtları (null = iptal) / queued folder answers.</summary>
    public Queue<string?> FolderAnswers { get; } = new();
    public List<(string Title, string? Folder)> FolderRequests { get; } = [];

    public Task<string?> PickFolderAsync(string title, string? startFolder)
    {
        FolderRequests.Add((title, startFolder));
        return Task.FromResult(FolderAnswers.Count > 0 ? FolderAnswers.Dequeue() : null);
    }

    public void OpenFile(string path) => Opened.Add(path);

    public void ShowInFolder(string path) => Shown.Add(path);
}

/// <summary>SİMÜLASYON iyileştirici: gerçek görüntü işlemez, kaynağı yeni bir dosyaya kopyalar. Simulated enhancer.</summary>
internal sealed class FakeEnhancer : IImageEnhancer
{
    public DocumentQuad? DetectedQuad { get; set; }
    public Task<DocumentQuad?> DetectDocumentAsync(string sourcePath, CancellationToken cancellationToken) =>
        Task.FromResult(DetectedQuad);

    public List<(string Path, EnhanceOptions Options)> Calls { get; } = [];

    /// <summary>Bu çağrı numarasında (1'den) hata / fail on this call number.</summary>
    public int FailOnCall { get; set; }

    public HashSet<string> BlankPaths { get; } = [];

    /// <summary>P018A-R1: otomatik aday yolunun sahte sonucu; elle akıştan (<see cref="BlankPaths"/>) ayrıdır.</summary>
    public HashSet<string> BlankCandidatePaths { get; } = [];

    public double Skew { get; set; }

    public List<string> Created { get; } = [];

    /// <summary>Verilirse işlem iptal edilene kadar bekler / when set, waits for cancellation.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public async Task<EnhancedImage> EnhanceAsync(string sourcePath, double dpi, EnhanceOptions options,
        CancellationToken cancellationToken)
    {
        Calls.Add((sourcePath, options));
        if (Gate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (Calls.Count == FailOnCall)
        {
            throw new EnhanceFailedException("sahte hata");
        }

        var copy = Path.Combine(FakeDocumentServices.NewDir(), "iyilestirilmis.png");
        File.Copy(sourcePath, copy);
        Created.Add(copy);
        return new EnhancedImage(copy, 1240, 1754, Skew);
    }

    public Task<bool> IsBlankAsync(string sourcePath, CancellationToken cancellationToken) =>
        Task.FromResult(BlankPaths.Contains(sourcePath));

    public Task<bool> IsBlankCandidateAsync(string sourcePath, CancellationToken cancellationToken) =>
        Task.FromResult(BlankCandidatePaths.Contains(sourcePath));
}

/// <summary>
/// P018A-R2 testleri: kalıcı kayıt (günlük) başarısını yapay olarak denetlemek için. Varsayılan davranış (hiç
/// kullanılmaması) <see cref="FakeDocumentServices.Services"/>'i etkilemez — testler bunu yalnızca `Services with
/// { Journal = ... }` ile açıkça takar. Lets tests force the durable journal write to fail. Unused by default —
/// opted into only via `Services with { Journal = ... }`, so it never changes any other test's behaviour.
/// </summary>
internal sealed class FakeJournal : ISessionJournal
{
    public List<SessionSnapshot> Writes { get; } = [];

    /// <summary>true ise her Write çağrısı başarısız olur (disk dolu/yetki benzetimi) / forces every Write to fail.</summary>
    public bool FailWrites { get; set; }

    /// <summary>
    /// Verilirse, 1'den başlayan çağrı numarasına göre seçici olarak başarısız olur (ör. yalnızca ilk çağrı veya
    /// yalnızca çift numaralı çağrılar); <see cref="FailWrites"/>'ten ÖNCELİKLİDİR. Testlerin, ham sayfa ön-günlüğü
    /// ile düzeltme-sonrası günlüğü birbirinden bağımsız olarak denetlemesini sağlar.
    /// When set, selectively fails by the 1-based call number (e.g. only the first call, or only even-numbered
    /// calls); takes PRIORITY over <see cref="FailWrites"/>. Lets tests control the raw pre-flush independently
    /// from the post-correction flush.
    /// </summary>
    public Func<int, bool>? FailWriteNumber { get; set; }

    private int _writeCalls;

    public bool Write(SessionSnapshot snapshot)
    {
        _writeCalls++;
        if (FailWriteNumber?.Invoke(_writeCalls) ?? FailWrites)
        {
            return false;
        }

        Writes.Add(snapshot);
        return true;
    }

    public IReadOnlyList<RecoverableSession> FindRecoverable() => [];

    public RecoveredDocument? Adopt(RecoverableSession session) => null;

    public void Discard(RecoverableSession session)
    {
    }
}

/// <summary>
/// SİMÜLASYON OCR tanıyıcısı (P019A): gerçek Tesseract çalıştırmaz; yol başına sahte sonuç döner (varsayılan: iki
/// satırlık örnek metin). Simulated OCR recognizer: no real Tesseract; returns a canned result per path (default:
/// two lines of sample text).
/// </summary>
internal sealed class FakeRecognizer : ITextRecognizer
{
    public OcrAvailability Availability { get; set; } = new(true, true, true);

    public List<(string ImagePath, int Rotation, OcrLanguage Language)> Calls { get; } = [];

    /// <summary>Yol → döndürülecek sonuk (null: tanıma başarısız) / path → result to return (null: recognition failed).</summary>
    public Dictionary<string, OcrPageResult?> Results { get; } = [];

    /// <summary>Verilirse iptal edilene kadar bekler / when set, waits until cancelled.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public async Task<OcrPageResult?> RecognizeAsync(string imagePath, int displayRotation, OcrOptions options,
        CancellationToken cancellationToken)
    {
        Calls.Add((imagePath, displayRotation, options.Language));
        if (Gate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (Results.TryGetValue(imagePath, out var result))
        {
            return result;
        }

        return new OcrPageResult(1240, 1754,
            [new OcrWord("Örnek", 10, 10, 100, 30), new OcrWord("satır", 120, 10, 100, 30),
             new OcrWord("ikinci", 10, 60, 100, 30), new OcrWord("satır", 120, 60, 100, 30)]);
    }
}

/// <summary>SİMÜLASYON e-posta bağdaştırıcısı: gerçek e-posta uygulaması açılmaz. Simulated mail adapter.</summary>
internal sealed class FakeEmailComposer : IEmailComposer
{
    public EmailClientInfo? Client { get; set; } = new("Sahte Posta");

    public EmailComposeOutcome Outcome { get; set; } = EmailComposeOutcome.Opened;

    public List<(string Path, string Subject, bool FileExistedWhenOpened)> Composed { get; } = [];

    public EmailClientInfo? DetectClient() => Client;

    public string NewAttachmentPath(string fileName) => Path.Combine(FakeDocumentServices.NewDir(), fileName);

    public Task<EmailComposeOutcome> ComposeAsync(string attachmentPath, string subject, string body,
        CancellationToken cancellationToken)
    {
        Composed.Add((attachmentPath, subject, File.Exists(attachmentPath)));
        return Task.FromResult(Outcome);
    }

    public bool WebmailResult { get; set; } = true;

    public List<(string Provider, string Path, bool FileExisted)> Webmail { get; } = [];

    public Task<bool> OpenWebmailAsync(WebmailProvider provider, string attachmentPath)
    {
        Webmail.Add((provider.Id, attachmentPath, File.Exists(attachmentPath)));
        return Task.FromResult(WebmailResult);
    }

    public void CleanupStale()
    {
    }
}
