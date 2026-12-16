using BilgeScan.Core.Documents;

namespace BilgeScan.App.Services;

/// <summary>Kaydetme/açma penceresi dosya türü / file type for the save/open dialogs.</summary>
public sealed record FileTypeChoice(string Name, IReadOnlyList<string> Patterns);

/// <summary>
/// İşletim sisteminin dosya pencereleri ve kabuk işlemleri (görünüm katmanı uygular; testlerde sahte uygulama).
/// OS file dialogs and shell actions (implemented by the view layer; faked in tests).
/// </summary>
public interface IFileDialogService
{
    /// <summary>
    /// Kaydetme penceresi; var olan dosya için işletim sisteminin üzerine yazma onayı gösterilir. İptalde null.
    /// Save dialog with the OS overwrite prompt; null when cancelled.
    /// </summary>
    Task<string?> PickSaveFileAsync(string title, string suggestedName, string? startFolder,
        IReadOnlyList<FileTypeChoice> types);

    Task<IReadOnlyList<string>> PickOpenFilesAsync(string title, string? startFolder, FileTypeChoice types);

    /// <summary>Klasör seçme penceresi (ör. otomatik kaydetme hedefi); iptalde null.
    /// Folder picker (e.g. the autosave destination); null when cancelled.</summary>
    Task<string?> PickFolderAsync(string title, string? startFolder);

    /// <summary>Dosyayı varsayılan uygulamayla açar / opens the file with its default app.</summary>
    void OpenFile(string path);

    /// <summary>Dosyayı klasöründe seçili gösterir / shows the file selected in its folder.</summary>
    void ShowInFolder(string path);
}

/// <summary>
/// Belge hizmetleri: dışa/içe aktarma, yazdırma ve dosya pencereleri. Yoksa ilgili işlevler devre dışıdır.
/// <see cref="Recognizer"/>, aranabilir PDF'in (P005) kullandığı AYNI yerel Tesseract örneğidir; PDF çıktısı
/// olmadan bağımsız metin tanıma ve TXT dışa aktarma için paylaşılır (P019A).
/// Document services; missing ones keep their features disabled. <see cref="Recognizer"/> is the exact same local
/// Tesseract instance the searchable-PDF feature (P005) uses, shared for PDF-independent text recognition and
/// TXT export (P019A).
/// </summary>
public sealed record DocumentServices(
    IDocumentExporter? Exporter,
    IDocumentImporter? Importer,
    IPrintService? Printer,
    IFileDialogService? Dialogs,
    Action<string>? DeleteFile = null,
    IImageEnhancer? Enhancer = null,
    ISessionJournal? Journal = null,
    IEmailComposer? Email = null,
    ITextRecognizer? Recognizer = null);
