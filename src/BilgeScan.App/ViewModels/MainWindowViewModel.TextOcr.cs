using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// P019A: PDF'ten bağımsız metin tanıma. Aranabilir PDF'in (P005) kullandığı AYNI yerel Tesseract örneğini
/// (<see cref="DocumentServices.Recognizer"/>) kullanır; hiçbir PDF üretmez. Sonuç düzenlenebilir, çok satırlı metindir;
/// kopyalama metin kutusunun kendi seçimiyle veya panoya açıkça kopyalayarak yapılır; UTF-8 TXT olarak kaydedilebilir
/// (yeni dosya adı, var olanın üzerine sessizce yazılmaz — işletim sisteminin kaydetme penceresi sorar).
/// İçe aktarılmış vektör PDF sayfaları atlanır (D-065 kapsamında kurulu kütüphanelerle güvenilir metin çıkarma yok;
/// bkz. R2/OI-30); sayfa bu nedenle "atlandı" sayılır, tahmin yürütülmez veya sessizce taranmaz.
/// Aynı sayfa/döndürme/dil için sonuç <see cref="PageItemViewModel"/> üzerinde önbelleğe alınır (kalıcı değildir).
/// PDF-independent text recognition, sharing the exact same local Tesseract instance the searchable-PDF feature
/// (P005) uses; never produces a PDF. The result is editable, multi-line text; copying uses the text box's own
/// selection or an explicit clipboard copy; it can be saved as UTF-8 TXT (a new file name; the OS save dialog
/// asks before any overwrite). Imported vector PDF pages are skipped (no reliable text extraction with the
/// installed libraries) and reported as skipped, never guessed or silently rasterised. Results are cached per
/// <see cref="PageItemViewModel"/> for the same page/rotation/language (not persisted).
/// </summary>
public sealed partial class MainWindowViewModel
{
    private static readonly FileTypeChoice _txtType = new("TXT", ["*.txt"]);
    private static readonly FileTypeChoice _docxType = new("Word (DOCX)", ["*.docx"]);
    private string[] _recognizedTextPages = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isRecognizeTextOpen;

    [ObservableProperty]
    private string? _recognizeTextBody;

    [ObservableProperty]
    private string? _recognizeTextStatusText;

    /// <summary>OCR bileşeni var mı (bağımsız metin tanıma için) / is the OCR component present (for independent recognition)?</summary>
    public bool IsTextRecognitionAvailable => _documents?.Recognizer?.Availability.AnyLanguage == true;

    private bool TextOcrSupported(OcrLanguage language) => _documents?.Recognizer?.Availability.Supports(language) == true;

    /// <summary>Gelişmiş menüsü: "Metni tanı (TXT)" / Advanced menu: "Recognize text (TXT)".</summary>
    [RelayCommand(CanExecute = nameof(CanRecognizeText))]
    private async Task RecognizeText()
    {
        var pages = PagesFor(SaveScope);
        if (!CanRecognizeText || pages.Count == 0)
        {
            return;
        }

        var loc = Localizer.Instance;
        var language = Settings.PdfOcrLanguage;
        var options = new OcrOptions(language);
        var texts = new string?[pages.Count];
        var recognized = 0;
        var blank = 0;
        var failed = 0;
        var skippedVector = 0;
        var error = await RunBusyAsync(loc["Busy_RecognizingText"], async (progress, ct) =>
        {
            for (var i = 0; i < pages.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var page = pages[i];
                if (page.VectorPdfPath is not null)
                {
                    // İçe aktarılmış vektör/metin PDF sayfası: kurulu kütüphanelerle güvenilir çıkarma yok,
                    // sayfa rasterleştirilip tahmin yürütülmez; açıkça "atlandı" sayılır (R2/OI-30).
                    skippedVector++;
                    progress.Report(new TransferProgress(i + 1, pages.Count));
                    continue;
                }

                OcrPageResult? result;
                if (page.TryGetCachedOcr(language, out var cached))
                {
                    result = cached;
                }
                else
                {
                    try
                    {
                        result = await _documents!.Recognizer!.RecognizeAsync(page.ImagePath, page.Rotation, options, ct)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        result = null; // yalnızca bu sayfa tanınamadı / only this page failed
                    }

                    if (result is not null)
                    {
                        page.SetCachedOcr(language, result);
                    }
                }

                if (result is null)
                {
                    failed++;
                    texts[i] = null;
                }
                else if (result.Words.Count == 0)
                {
                    blank++;
                    texts[i] = string.Empty;
                }
                else
                {
                    recognized++;
                    texts[i] = OcrTextFormatter.ToText(result);
                }

                progress.Report(new TransferProgress(i + 1, pages.Count));
            }
        }).ConfigureAwait(true);

        if (error == ExportErrorKind.Cancelled)
        {
            SetScanMessage(loc["RecognizeText_Cancelled"], null, isError: false);
            return;
        }

        if (error is not null)
        {
            SetScanMessage(loc["RecognizeText_Failed"], loc["Export_Err_" + error.Value], isError: true);
            return;
        }

        _recognizedTextPages = texts.OfType<string>().ToArray();
        RecognizeTextBody = string.Join(Environment.NewLine + Environment.NewLine, _recognizedTextPages);
        RecognizeTextStatusText = BuildRecognizeTextStatus(loc, recognized, blank, failed, skippedVector);
        IsRecognizeTextOpen = true;
    }

    private static string BuildRecognizeTextStatus(Localizer loc, int recognized, int blank, int failed, int skippedVector)
    {
        var parts = new List<string>();
        if (recognized > 0)
        {
            parts.Add(loc.Format("RecognizeText_Status_Recognized_Format", recognized));
        }

        if (blank > 0)
        {
            parts.Add(loc.Format("RecognizeText_Status_Blank_Format", blank));
        }

        if (failed > 0)
        {
            parts.Add(loc.Format("RecognizeText_Status_Failed_Format", failed));
        }

        if (skippedVector > 0)
        {
            parts.Add(loc.Format("RecognizeText_Status_SkippedVector_Format", skippedVector));
        }

        return parts.Count == 0 ? loc["RecognizeText_NoText"] : string.Join(" · ", parts);
    }

    private bool CanRecognizeText => _documents is { Recognizer: not null, Dialogs: not null } && CanTransfer
                                     && TextOcrSupported(Settings.PdfOcrLanguage) && PagesFor(SaveScope).Count > 0;

    [RelayCommand]
    private void CloseRecognizeText()
    {
        IsRecognizeTextOpen = false;
        _recognizedTextPages = [];
        RecognizeTextBody = null;
        RecognizeTextStatusText = null;
    }

    /// <summary>Tanınan metni YENİ bir UTF-8 TXT dosyasına kaydeder (var olanın üzerine sessizce yazılmaz).
    /// Saves the recognised text as a NEW UTF-8 TXT file (no silent overwrite).</summary>
    [RelayCommand(CanExecute = nameof(CanSaveRecognizedText))]
    private async Task SaveRecognizedText()
    {
        var loc = Localizer.Instance;
        var path = await _documents!.Dialogs!.PickSaveFileAsync(loc["Save_TxtTitle"], DefaultDocumentName + ".txt",
            Settings.LastSaveFolder, [_txtType]).ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        var text = RecognizeTextBody ?? string.Empty;
        try
        {
            await SafeFileWriter.WriteAsync(path,
                temp => File.WriteAllTextAsync(temp, text, new System.Text.UTF8Encoding(false)),
                temp =>
                {
                    if (!File.Exists(temp))
                    {
                        throw new ExportFailedException(ExportErrorKind.InvalidOutput);
                    }
                }, CancellationToken.None).ConfigureAwait(true);
        }
        catch (ExportFailedException ex)
        {
            RecognizeTextStatusText = loc["Export_Err_" + ex.Kind];
            return;
        }
        RememberSaveFolder(path);
        RecognizeTextStatusText = loc.Format("RecognizeText_Saved_Format", Path.GetFileName(path));
    }

    [RelayCommand(CanExecute = nameof(CanSaveRecognizedText))]
    private async Task SaveRecognizedWord()
    {
        if (!CanSaveRecognizedText)
        {
            return;
        }

        var loc = Localizer.Instance;
        var text = RecognizeTextBody ?? string.Empty;
        // Page boundaries are reliable only while the combined preview is unchanged.
        string[] pages = string.Equals(text, string.Join(Environment.NewLine + Environment.NewLine, _recognizedTextPages),
            StringComparison.Ordinal) && _recognizedTextPages.Length > 0 ? _recognizedTextPages.ToArray() : [text];
        var path = await _documents!.Dialogs!.PickSaveFileAsync(loc["Save_DocxTitle"], DefaultDocumentName + ".docx",
            Settings.LastSaveFolder, [_docxType]).ConfigureAwait(true);
        if (path is null || !IsRecognizeTextOpen)
        {
            return;
        }

        try
        {
            await EditableWordWriter.SaveAsync(path, pages, CancellationToken.None).ConfigureAwait(true);
        }
        catch (ExportFailedException ex)
        {
            RecognizeTextStatusText = loc["Export_Err_" + ex.Kind];
            return;
        }

        RememberSaveFolder(path);
        RecognizeTextStatusText = loc.Format("RecognizeText_Saved_Format", Path.GetFileName(path));
    }

    private bool CanSaveRecognizedText => IsRecognizeTextOpen && _documents?.Dialogs is not null;
}
