using System.Collections.ObjectModel;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// P004 belge işlemleri: PDF olarak kaydet (F8), resim olarak kaydet (JPEG/PNG/TIFF), ayrı belge, ayraçlarla PDF bölme,
/// yazdırma ve dosya içe aktarma (F3, sürükle-bırak).
/// <list type="bullet">
/// <item>Dışa aktarma her zaman değişmez sayfa anlık görüntüsüyle çalışır; işlem sürerken tarama ve düzenleme kapalıdır.</item>
/// <item>D-042: iptal ve hata belgeyi ve "kaydedilmedi" durumunu korur; yalnızca tüm sayfaların PDF'e başarıyla
/// kaydı belgeyi kaydedilmiş yapar; sonraki düzenleme yeniden "kaydedilmedi" yapar.</item>
/// <item>Hedef dosya güvenli yazılır (geçici dosya → doğrulama → tek adımda değiştirme, D-056).</item>
/// </list>
/// Document operations: save PDF/images, split-off, split by separators, print and import.
/// </summary>
public sealed partial class MainWindowViewModel
{
    public const int JpegHighQuality = 92;
    public const int JpegSmallQuality = 75;

    private static readonly FileTypeChoice _pdfType = new("PDF", ["*.pdf"]);
    private static readonly FileTypeChoice _importTypes = new("PDF, JPEG, PNG, TIFF, WebP, HEIC",
        ["*.pdf", "*.jpg", "*.jpeg", "*.jfif", "*.png", "*.tif", "*.tiff", "*.webp", "*.heic", "*.heif"]);

    // Same extension list as the existing file picker; does not claim the file contents are valid.
    internal static bool IsSupportedImportPath(string path) =>
        _importTypes.Patterns.Any(pattern => string.Equals(Path.GetExtension(path),
            pattern[1..], StringComparison.OrdinalIgnoreCase));

    private readonly DocumentServices? _documents;
    private CancellationTokenSource? _busyCts;
    private TaskCompletionSource<bool>? _overwriteAnswer;
    private PendingImport? _pendingImport;

    /// <summary>Kaydedilmemiş belge onayı beklerken saklanan dosyalar ve seçilen aracın niyeti (P009B-007).
    /// Files queued behind an unsaved-document confirmation, with the tool intent that requested them.</summary>
    private sealed record PendingImport(IReadOnlyList<string> Files, WelcomeToolIntent Intent);

    /// <summary>Kaydetme, içe aktarma veya yazdırma sürüyor / a document operation is running.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BusyCancelling))]
    private bool _isBusy;

    [ObservableProperty]
    private string? _busyText;

    [ObservableProperty]
    private string? _busyProgressText;

    /// <summary>Başarılı kaydın dosyası: bildirimde "Aç" ve "Klasörde göster" / the saved file for the banner actions.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutputActions))]
    private string? _lastOutputPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isOverwriteConfirmOpen;

    [ObservableProperty]
    private string? _overwriteBodyText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isPrintDialogOpen;

    // ---------------------------------------------------------------- Parola korumalı PDF / password-protected PDF

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isPasswordPromptOpen;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmPasswordPromptCommand))]
    private string _passwordPromptValue = string.Empty;

    [ObservableProperty]
    private string? _passwordPromptFileName;

    /// <summary>İlk denemeden sonra "yanlış parola" notu gösterir / shows the "wrong password" hint after attempt 1.</summary>
    [ObservableProperty]
    private bool _passwordPromptIsRetry;

    private TaskCompletionSource<string?>? _passwordPromptAnswer;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmPrintCommand))]
    private string? _selectedPrinter;

    public ObservableCollection<string> Printers { get; } = [];

    public bool HasOutputActions => LastOutputPath is not null && _documents?.Dialogs is not null;

    public bool BusyCancelling => IsBusy && _busyCts?.IsCancellationRequested == true;

    /// <summary>PDF kaydetme kullanılabilir mi? / is PDF export available?</summary>
    public bool IsPdfExportAvailable => _documents is { Exporter: not null, Dialogs: not null };

    /// <summary>Dosya içe aktarma kullanılabilir mi? / is file import available?</summary>
    public bool IsImportAvailable => _documents?.Importer is not null;

    public bool IsPrintAvailable => _documents?.Printer is not null;

    /// <summary>Yazdırma penceresinde kapsam: "Tüm sayfalar (12)" / print scope text.</summary>
    public string PrintScopeText => Localizer.Instance.Format("Print_Scope_Format", SaveScope switch
    {
        Core.Documents.SaveScope.SelectedPages => Localizer.Instance["Print_ScopeSelected"],
        Core.Documents.SaveScope.SelectedGroup => CurrentPage?.Group?.Title ?? Localizer.Instance["Ws_ScopeAll"],
        _ => Localizer.Instance["Ws_ScopeAll"],
    }, PagesFor(SaveScope).Count);

    private bool CanTransfer => CanUseWorkspaceWithPages && !IsScanInProgress && !IsBusy;

    private string DefaultDocumentName =>
        _documentName ?? Localizer.Instance.Format("Doc_DefaultName_Format", _clock.GetLocalNow().DateTime);

    private List<PageItemViewModel> PagesFor(SaveScope scope) => scope switch
    {
        Core.Documents.SaveScope.SelectedPages => Pages.Where(SelectedPages.Contains).ToList(),
        Core.Documents.SaveScope.SelectedGroup => CurrentPage?.Group?.Pages.ToList() ?? [],
        _ => Pages.ToList(),
    };

    // ---------------------------------------------------------------- PDF

    /// <summary>F8 — PDF olarak kaydet (kapsam: hızlı çubuktaki seçim, varsayılan tüm sayfalar).</summary>
    [RelayCommand(CanExecute = nameof(CanSavePdf))]
    private async Task SavePdf() => await SavePdfAsync(SaveScope).ConfigureAwait(true);

    /// <summary>Geçerli PDF seçenekleri (kalite profili; OCR eklenecek) / current PDF options.</summary>
    private PdfExportOptions PdfOptions => new(PdfProfiles.Normalize(Settings.PdfProfile),
        IsOcrOn ? new OcrOptions(Settings.PdfOcrLanguage) : null);

    /// <summary>Bu kayıtta zorla OCR (Gelişmiş menüsündeki "Aranabilir PDF") / force OCR for this save.</summary>
    private bool _forceOcr;

    private bool CanSavePdf => IsPdfExportAvailable && CanTransfer;

    /// <summary>
    /// Kapsamdaki sayfaları PDF'e kaydeder; başarıyı döndürür. Yalnızca tüm sayfaların kaydı belgeyi kaydedilmiş yapar.
    /// Saves the scope as PDF and returns success; only an all-pages save marks the document saved.
    /// </summary>
    internal async Task<bool> SavePdfAsync(SaveScope scope)
    {
        try
        {
            return await SavePdfCoreAsync(scope).ConfigureAwait(true);
        }
        finally
        {
            _forceOcr = false;
        }
    }

    private async Task<bool> SavePdfCoreAsync(SaveScope scope)
    {
        var pages = PagesFor(scope);
        if (!IsPdfExportAvailable || pages.Count == 0 || IsBusy || IsScanInProgress)
        {
            return false;
        }

        var loc = Localizer.Instance;
        if (!await ConfirmFeatureLossAsync(pages).ConfigureAwait(true))
        {
            CompleteSave(scope, SaveOutcome.Cancelled); // varsayılan: iptal; hiçbir şey yazılmaz
            return false;
        }

        var path = await _documents!.Dialogs!.PickSaveFileAsync(loc["Save_PdfTitle"], DefaultDocumentName + ".pdf",
            Settings.LastSaveFolder, [_pdfType]).ConfigureAwait(true);
        if (path is null)
        {
            CompleteSave(scope, SaveOutcome.Cancelled);
            return false;
        }

        var snapshot = pages.Select(p => p.ToExportPage()).ToList();
        PdfExportResult? result = null;
        var options = PdfOptions;
        var error = await RunBusyAsync(loc[options.Ocr is null ? "Busy_SavingPdf" : "Busy_SavingPdfOcr"],
            async (progress, ct) => result = await _documents.Exporter!.ExportPdfAsync(snapshot, path, options,
                progress, ct).ConfigureAwait(false)).ConfigureAwait(true);
        if (error is not null)
        {
            CompleteSave(scope, SaveOutcome.Failed);
            ShowExportError(error.Value);
            return false;
        }

        CompleteSave(scope, SaveOutcome.Saved);
        if (scope == Core.Documents.SaveScope.AllPages)
        {
            _documentName = Path.GetFileNameWithoutExtension(path);
            NotifyDocumentText();
        }

        ShowOutput(loc.Format("Saved_Pdf_Format", snapshot.Count), SavedBody(result, Path.GetFileName(path)), path);
        return true;
    }

    /// <summary>"12,4 MB → 2,1 MB (%83 küçüldü) · Belge.pdf" / before → after sizes and the file name.</summary>
    private static string SavedBody(PdfExportResult? result, string fileName)
    {
        var loc = Localizer.Instance;
        if (result is null || result.OutputBytes <= 0)
        {
            return fileName;
        }

        var after = ByteSize.Format(result.OutputBytes, loc.Culture);
        var body = result.ReductionPercent < 5
            ? loc.Format("Saved_PdfSize_Body", after, fileName)
            : loc.Format("Saved_PdfSizes_Body", ByteSize.Format(result.OriginalBytes, loc.Culture), after,
                result.ReductionPercent, fileName);
        body = AppendOcrSummary(body, result);

        if (result.ResampledPages > 0)
        {
            body += " · " + loc.Format("Saved_Resampled", result.ResampledPages, result.MinOutputDpi);
        }

        return body;
    }

    private static string AppendOcrSummary(string body, PdfExportResult? result)
    {
        if (result is null)
        {
            return body;
        }

        var loc = Localizer.Instance;
        if (result.OcrPages > 0 || result.OcrFailedPages > 0)
        {
            body += " · " + (result.OcrFailedPages > 0
                ? loc.Format("Saved_Ocr_Partial", result.OcrPages, result.OcrPages + result.OcrFailedPages)
                : loc.Format("Saved_Ocr_Done", result.OcrPages));
        }

        if (result.OcrPreservedPages > 0)
        {
            body += " · " + loc.Format("Saved_Ocr_Preserved", result.OcrPreservedPages);
        }

        return body;
    }

    // ---------------------------------------------------------------- OCR (aranabilir PDF)

    /// <summary>OCR bileşeni (motor + dil verisi) var mı? / are the OCR components present?</summary>
    public bool IsOcrAvailable => _documents?.Exporter?.OcrAvailability.AnyLanguage == true;

    /// <summary>Bu kayıtta OCR yapılacak mı: ayar açık (veya zorlanmış) ve bileşen seçili dili destekliyor.</summary>
    public bool IsOcrOn => (Settings.PdfOcr || _forceOcr) && OcrSupported(Settings.PdfOcrLanguage);

    private bool OcrSupported(OcrLanguage language) => _documents?.Exporter?.OcrAvailability.Supports(language) == true;

    public bool IsOcrLangBoth => Settings.PdfOcrLanguage == OcrLanguage.TurkishEnglish;

    public bool IsOcrLangTurkish => Settings.PdfOcrLanguage == OcrLanguage.Turkish;

    public bool IsOcrLangEnglish => Settings.PdfOcrLanguage == OcrLanguage.English;

    public bool IsOcrSettingOn => Settings.PdfOcr && IsOcrAvailable;

    public bool CanPickOcrBoth => OcrSupported(OcrLanguage.TurkishEnglish);

    public bool CanPickOcrTurkish => OcrSupported(OcrLanguage.Turkish);

    public bool CanPickOcrEnglish => OcrSupported(OcrLanguage.English);

    /// <summary>Menü satırı: bileşen yoksa nedenini söyler / menu item text, with the reason when unavailable.</summary>
    public string OcrToggleText => Localizer.Instance[IsOcrAvailable ? "Ocr_Toggle" : "Ocr_ToggleMissing"];

    /// <summary>Profil düğmesi ipucu ve etiketi: OCR açıksa "· OCR" / chip text, with "· OCR" when on.</summary>
    public string PdfOcrBadge => IsOcrSettingOn ? " · OCR" : string.Empty;

    [RelayCommand]
    private void ToggleOcr()
    {
        if (!_applyingProfile)
        {
            InvalidateAutosaveIntent();
        }

        Persist(Settings with { PdfOcr = !Settings.PdfOcr });
        NotifyOcrChanged();
    }

    [RelayCommand]
    private void SetOcrLanguage(OcrLanguage language)
    {
        if (!_applyingProfile)
        {
            InvalidateAutosaveIntent();
        }

        Persist(Settings with { PdfOcrLanguage = language });
        NotifyOcrChanged();
    }

    /// <summary>Gelişmiş menüsü: bu kaydı aranabilir PDF olarak yap (ayarı değiştirmez) / one-off searchable save.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveOcr))]
    private async Task SaveSearchablePdf()
    {
        _forceOcr = true;
        await SavePdfAsync(SaveScope).ConfigureAwait(true);
    }

    private bool CanSaveOcr => CanSavePdf && IsOcrAvailable && OcrSupported(Settings.PdfOcrLanguage);

    private void NotifyOcrChanged()
    {
        foreach (var name in new[] { nameof(IsOcrLangBoth), nameof(IsOcrLangTurkish), nameof(IsOcrLangEnglish),
                     nameof(IsOcrSettingOn), nameof(PdfOcrBadge), nameof(PdfProfileTip), nameof(OcrToggleText), nameof(CurrentOcrLanguageText), nameof(IsOcrAvailable), nameof(IsTextRecognitionAvailable), nameof(IsOcrOn) })
        {
            OnPropertyChanged(name);
        }

        SaveSearchablePdfCommand.NotifyCanExecuteChanged();
        RecognizeTextCommand.NotifyCanExecuteChanged();
        OpenTableCommand.NotifyCanExecuteChanged();
        NotifyProfileState();
    }

    // ---------------------------------------------------------------- PDF kalite profili / PDF quality profile

    public bool IsProfileSmall => Settings.PdfProfile == PdfQualityProfile.Small;

    public bool IsProfileBalanced => Settings.PdfProfile == PdfQualityProfile.Balanced;

    public bool IsProfileHigh => Settings.PdfProfile == PdfQualityProfile.High;

    /// <summary>"PDF kalitesi: Dengeli" — dar düzende etiket gizlendiğinde ipucu / tooltip when the label is hidden.</summary>
    public string PdfProfileTip => Localizer.Instance["Pdf_QualityTip"] + ": " + PdfProfileText + PdfOcrBadge;

    public string PdfProfileText => Localizer.Instance["Pdf_Profile_" + PdfProfiles.Normalize(Settings.PdfProfile)];

    /// <summary>Kalite profili seçilir ve hatırlanır; ayar penceresi açılmaz / pick and remember the profile.</summary>
    [RelayCommand]
    private void SetPdfProfile(PdfQualityProfile profile)
    {
        profile = PdfProfiles.Normalize(profile);
        if (profile != Settings.PdfProfile)
        {
            if (!_applyingProfile)
            {
                InvalidateAutosaveIntent();
            }

            Persist(Settings with { PdfProfile = profile });
        }

        OnPropertyChanged(nameof(PdfProfileText));
        OnPropertyChanged(nameof(PdfProfileTip));
        OnPropertyChanged(nameof(IsProfileSmall));
        OnPropertyChanged(nameof(IsProfileBalanced));
        OnPropertyChanged(nameof(IsProfileHigh));
        NotifyProfileState();
    }

    /// <summary>
    /// "PDF sıkıştır": var olan bir PDF'i seçili profille küçültüp YENİ dosyaya yazar; özgün dosyaya ve açık belgeye
    /// dokunulmaz. Sonuç daha küçük değilse yeni dosya oluşturulmaz. Compresses an existing PDF into a new file.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCompressPdf))]
    private async Task CompressPdf()
    {
        var loc = Localizer.Instance;
        var dialogs = _documents!.Dialogs!;
        var picked = await dialogs.PickOpenFilesAsync(loc["Compress_PickTitle"], Settings.LastImportFolder, _pdfType)
            .ConfigureAwait(true);
        if (picked.Count == 0)
        {
            return;
        }

        var source = picked[0];
        if (!await ConfirmFeatureLossAsync(_documents.Importer!.InspectFeatures(source)).ConfigureAwait(true))
        {
            return; // varsayılan: iptal / default: cancel
        }

        var suggested = Path.GetFileNameWithoutExtension(source) + loc["Compress_NameSuffix"] + ".pdf";
        var target = await dialogs.PickSaveFileAsync(loc["Compress_SaveTitle"], suggested,
            Path.GetDirectoryName(source), [_pdfType]).ConfigureAwait(true);
        if (target is null)
        {
            return;
        }

        if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase))
        {
            SetScanMessage(loc["Compress_SameFile_Title"], loc["Compress_SameFile_Body"], isError: true);
            return;
        }

        var originalBytes = new FileInfo(source).Length;
        var temp = SafeFileWriter.TempPathFor(target) + ".pdf";
        var collected = new List<ImportedPage>();
        PdfExportResult? result = null;
        var error = await RunBusyAsync(loc["Busy_Compressing"], async (progress, ct) =>
        {
            try
            {
                await foreach (var page in _documents.Importer!.ImportAsync(source, null, ct).ConfigureAwait(false))
                {
                    collected.Add(page);
                }

                var pages = collected.Select(p => new ExportPage(p.ImagePath, p.PixelWidth, p.PixelHeight, p.Dpi, 0,
                    p.VectorPdfPath)).ToList();
                result = await _documents.Exporter!.ExportPdfAsync(pages, temp, PdfOptions, progress, ct)
                    .ConfigureAwait(false);
            }
            finally
            {
                DeleteImported(collected);
            }
        }).ConfigureAwait(true);

        if (error is not null)
        {
            TryDeleteFile(temp);
            ShowExportError(error.Value);
            return;
        }

        var written = result?.OutputBytes ?? 0;
        if (written <= 0 || written >= originalBytes)
        {
            TryDeleteFile(temp);
            SetScanMessage(loc["Compress_NoGain_Title"],
                loc.Format("Compress_NoGain_Body", ByteSize.Format(originalBytes, loc.Culture)), isError: false);
            return;
        }

        try
        {
            File.Move(temp, target, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteFile(temp);
            ShowExportError(ex is UnauthorizedAccessException ? ExportErrorKind.AccessDenied : ExportErrorKind.Unknown);
            return;
        }

        ShowOutput(loc["Compress_Done"],
            SavedBody(result is null ? new PdfExportResult(originalBytes, written) : result with { OriginalBytes = originalBytes }, Path.GetFileName(target)), target);
    }

    // P007B: karşılamadan da kullanılır; kaynak dosya seçilir, belgeyle ilgisi yoktur
    private bool CanCompressPdf => IsPdfExportAvailable && IsImportAvailable && !IsBusy && !IsScanInProgress
                                   && !IsAnyDialogOpen && !IsOnboardingVisible;

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Bir sonraki çalıştırmada temizlenir / cleaned later
        }
    }

    /// <summary>Ayrı belge: seçili sayfalar (yoksa geçerli grup) ayrı PDF; belge değişmez / split-off PDF.</summary>
    [RelayCommand(CanExecute = nameof(CanSplitOff))]
    private async Task SplitOff()
    {
        var scope = HasSelection ? Core.Documents.SaveScope.SelectedPages : Core.Documents.SaveScope.SelectedGroup;
        var pages = PagesFor(scope);
        var loc = Localizer.Instance;
        if (!await ConfirmFeatureLossAsync(pages).ConfigureAwait(true))
        {
            return;
        }

        var path = await _documents!.Dialogs!.PickSaveFileAsync(loc["Save_SplitOffTitle"],
            loc.Format("Doc_PartName_Format", DefaultDocumentName) + ".pdf", Settings.LastSaveFolder, [_pdfType])
            .ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        var snapshot = pages.Select(p => p.ToExportPage()).ToList();
        PdfExportResult? partResult = null;
        var error = await RunBusyAsync(loc["Busy_SavingPdf"],
            async (progress, ct) => partResult = await _documents.Exporter!.ExportPdfAsync(snapshot, path, PdfOptions,
                progress, ct).ConfigureAwait(false)).ConfigureAwait(true);
        if (error is not null)
        {
            ShowExportError(error.Value);
            return;
        }

        // Belge "kaydedildi" sayılmaz; sayfalar belgede kalır / the document stays as it is
        ShowOutput(loc.Format("Saved_Pdf_Format", snapshot.Count), SavedBody(partResult, Path.GetFileName(path)), path);
    }

    private bool CanSplitOff => IsPdfExportAvailable && CanTransfer && (HasSelection || CurrentPage?.Group is not null);

    /// <summary>Ayraçlara göre belgeyi birden fazla PDF'e böler; belge değişmez / split by separators.</summary>
    [RelayCommand(CanExecute = nameof(CanSplitPdf))]
    private async Task SplitPdf()
    {
        var parts = new List<List<PageItemViewModel>> { new() };
        foreach (var page in Pages)
        {
            parts[^1].Add(page);
            if (page.HasSeparatorAfter && !ReferenceEquals(page, Pages[^1]))
            {
                parts.Add([]);
            }
        }

        var loc = Localizer.Instance;
        if (!await ConfirmFeatureLossAsync(Pages.ToList()).ConfigureAwait(true))
        {
            return;
        }

        var path = await _documents!.Dialogs!.PickSaveFileAsync(loc["Save_SplitTitle"], DefaultDocumentName + ".pdf",
            Settings.LastSaveFolder, [_pdfType]).ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        var names = ExportFileNames.ForSplitPdf(path, parts.Count);
        if (!await ConfirmOverwriteAsync(names).ConfigureAwait(true))
        {
            return;
        }

        var snapshots = parts.Select(part => part.Select(p => p.ToExportPage()).ToList()).ToList();
        var created = new List<string>();
        var error = await RunBusyAsync(loc["Busy_SavingPdf"], async (progress, ct) =>
        {
            for (var i = 0; i < snapshots.Count; i++)
            {
                var existed = File.Exists(names[i]);
                await _documents.Exporter!.ExportPdfAsync(snapshots[i], names[i], PdfOptions, null, ct).ConfigureAwait(false);
                if (!existed)
                {
                    created.Add(names[i]);
                }

                progress.Report(new TransferProgress(i + 1, snapshots.Count));
            }
        }).ConfigureAwait(true);
        if (error is not null)
        {
            // Yarım kalan bölmede bu işlemde oluşturulan parçalar silinir / remove parts created by this run
            foreach (var file in created)
            {
                _documents.DeleteFile?.Invoke(file);
            }

            ShowExportError(error.Value);
            return;
        }

        ShowOutput(loc.Format("Saved_Split_Format", names.Count), Path.GetFileName(names[0]) + " …", names[0]);
    }

    private bool CanSplitPdf => IsPdfExportAvailable && CanTransfer && HasSeparators;

    // ---------------------------------------------------------------- Resim / images

    /// <summary>Resim olarak kaydet: "jpeg", "jpeg-small", "png", "tiff" / save as images.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveImages))]
    private async Task SaveImages(string? kind)
    {
        // Bölünmüş düğmenin ana kısmı son seçimi kullanır; menüden seçilen biçim hatırlanır (P007B)
        kind = BilgeScan.Core.Settings.AppSettings.ImageSaveKinds.Contains(kind ?? string.Empty) ? kind! : Settings.ImageSaveKind;
        if (kind != Settings.ImageSaveKind)
        {
            Persist(Settings with { ImageSaveKind = kind });
        }

        NotifyImageKind();
        var (format, quality) = kind switch
        {
            "jpeg-small" => (ImageExportFormat.Jpeg, JpegSmallQuality),
            "png" => (ImageExportFormat.Png, JpegHighQuality),
            "tiff" => (ImageExportFormat.Tiff, JpegHighQuality),
            _ => (ImageExportFormat.Jpeg, JpegHighQuality),
        };
        var pages = PagesFor(SaveScope);
        var loc = Localizer.Instance;
        var extension = ExportFileNames.Extension(format);
        var type = new FileTypeChoice(format.ToString().ToUpperInvariant(), [$"*{extension}"]);
        var path = await _documents!.Dialogs!.PickSaveFileAsync(loc["Save_ImageTitle"], DefaultDocumentName + extension,
            Settings.LastSaveFolder, [type]).ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        var names = ExportFileNames.ForImages(path, pages.Count, format);
        if (names.Count > 1 && !await ConfirmOverwriteAsync(names).ConfigureAwait(true))
        {
            return;
        }

        var snapshot = pages.Select(p => p.ToExportPage()).ToList();
        IReadOnlyList<string> written = [];
        var error = await RunBusyAsync(loc["Busy_SavingImages"], async (progress, ct) =>
            written = await _documents.Exporter!.ExportImagesAsync(snapshot, path, format, quality, progress, ct)
                .ConfigureAwait(false)).ConfigureAwait(true);
        if (error is not null)
        {
            ShowExportError(error.Value);
            return;
        }

        // Resim çıktısı belgeyi "kaydedildi" yapmaz (belge biçimi PDF'tir) / images never mark the document saved
        ShowOutput(loc.Format("Saved_Images_Format", written.Count), Path.GetFileName(written[0])
            + (written.Count > 1 ? " …" : string.Empty), written[0]);
    }

    private bool CanSaveImages => IsPdfExportAvailable && CanTransfer;

    /// <summary>Ana "Resim" düğmesinin kullandığı son biçim / the remembered format used by the main button.</summary>
    public string ImageSaveKind => Settings.ImageSaveKind;

    public bool IsImageJpeg => ImageSaveKind == "jpeg";

    public bool IsImageJpegSmall => ImageSaveKind == "jpeg-small";

    public bool IsImagePng => ImageSaveKind == "png";

    public bool IsImageTiff => ImageSaveKind == "tiff";

    public string ImageKindText => Localizer.Instance[ImageSaveKind switch
    {
        "jpeg-small" => "Img_JpegSmall",
        "png" => "Img_Png",
        "tiff" => "Img_Tiff",
        _ => "Img_JpegHigh",
    }];

    public string SaveImageSplitTip => IsImageExportEnabled
        ? Localizer.Instance.Format("Img_SplitTip_Format", ImageKindText)
        : SaveImageAction.ToolTip;

    private void NotifyImageKind()
    {
        OnPropertyChanged(nameof(ImageSaveKind));
        OnPropertyChanged(nameof(IsImageJpeg));
        OnPropertyChanged(nameof(IsImageJpegSmall));
        OnPropertyChanged(nameof(IsImagePng));
        OnPropertyChanged(nameof(IsImageTiff));
        OnPropertyChanged(nameof(ImageKindText));
        OnPropertyChanged(nameof(SaveImageSplitTip));
    }

    /// <summary>"Resim" menü düğmesi etkin mi (biçim menüsü açar) / enables the image format menu button.</summary>
    public bool IsImageExportEnabled => CanSaveImages;

    // ---------------------------------------------------------------- Yazdırma / printing

    [RelayCommand(CanExecute = nameof(CanPrint))]
    private void Print()
    {
        Printers.Clear();
        foreach (var printer in _documents!.Printer!.GetPrinters())
        {
            Printers.Add(printer);
        }

        SelectedPrinter = _documents.Printer.DefaultPrinter is { } d && Printers.Contains(d) ? d : Printers.FirstOrDefault();
        OnPropertyChanged(nameof(PrintScopeText));
        IsPrintDialogOpen = true;
    }

    private bool CanPrint => IsPrintAvailable && CanTransfer;

    /// <summary>Kullanıcı onayıyla yazdırır; hata belgeyi etkilemez / prints after confirmation.</summary>
    [RelayCommand(CanExecute = nameof(CanConfirmPrint))]
    private async Task ConfirmPrint()
    {
        IsPrintDialogOpen = false;
        var printer = SelectedPrinter!;
        var snapshot = PagesFor(SaveScope).Select(p => p.ToExportPage()).ToList();
        var loc = Localizer.Instance;
        var error = await RunBusyAsync(loc["Busy_Printing"],
            (_, ct) => _documents!.Printer!.PrintAsync(snapshot, printer, DocumentTitle, ct)).ConfigureAwait(true);
        if (error is null)
        {
            SetScanMessage(loc.Format("Printed_Format", snapshot.Count), printer, isError: false);
        }
        else if (error == ExportErrorKind.Cancelled)
        {
            SetScanMessage(loc["Print_Cancelled"], null, isError: false);
        }
        else
        {
            SetScanMessage(loc["Print_Failed"], loc["Print_Failed_Body"], isError: true);
        }
    }

    private bool CanConfirmPrint => SelectedPrinter is not null;

    [RelayCommand]
    private void CancelPrint() => IsPrintDialogOpen = false;

    // ---------------------------------------------------------------- İçe aktarma / import

    /// <summary>F3 — Dosya içe aktar: karşılamada yeni belge, çalışma alanında mevcut belgeye yeni grup.</summary>
    [RelayCommand(CanExecute = nameof(CanImportFiles))]
    private async Task ImportFiles()
    {
        if (_documents?.Dialogs is not { } dialogs)
        {
            return;
        }

        var files = await dialogs.PickOpenFilesAsync(Localizer.Instance["Import_Title"], Settings.LastImportFolder,
            _importTypes).ConfigureAwait(true);
        if (files.Count == 0)
        {
            return;
        }

        if (Path.GetDirectoryName(files[0]) is { } folder)
        {
            Persist(Settings with { LastImportFolder = folder });
        }

        await ImportPathsAsync(files).ConfigureAwait(true);
    }

    private bool CanImportFiles => IsImportAvailable && !IsBusy && !IsScanInProgress && !IsAnyDialogOpen
                                   && !IsOnboardingVisible && !Welcome.IsScanAnimating;

    /// <summary>
    /// Dosyaları içe aktarır (F3 veya sürükle-bırak). Karşılamada kaydedilmemiş belge varsa önce sorulur.
    /// Döndürülen değer yalnızca en az bir yeni sayfa iptalsiz/hatasız eklendiğinde doğru olur (onay beklerken
    /// henüz yanlıştır; devamı <see cref="ContinuePendingAsync"/> ile gelir).
    /// Imports files; on the welcome screen an unsaved document is confirmed first. The result is true only
    /// once new page(s) were actually imported without a cancelled/failed import (queuing behind a
    /// confirmation returns false here; the real outcome follows via <see cref="ContinuePendingAsync"/>).
    /// </summary>
    public async Task<bool> ImportPathsAsync(IReadOnlyList<string> files, WelcomeToolIntent intent = WelcomeToolIntent.None)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (!CanImportFiles || files.Count == 0)
        {
            return false;
        }

        if (IsWelcomeVisible)
        {
            if (HasPages && IsDocumentDirty)
            {
                _pendingImport = new PendingImport(files, intent);
                IsNewDocumentConfirmOpen = true;
                return false;
            }

            if (HasPages)
            {
                CloseDocument();
            }

            IsWelcomeVisible = false;
        }

        var success = await ImportIntoDocumentAsync(files).ConfigureAwait(true);
        if (success)
        {
            HandleToolIntentSuccess(intent);
        }

        return success;
    }

    /// <summary>Bekleyen araç niyetini yalnızca gerçek bir başarılı içe aktarmadan sonra uygular (P009B-007).
    /// Applies the queued tool intent only after a genuinely successful import.</summary>
    private void HandleToolIntentSuccess(WelcomeToolIntent intent)
    {
        switch (intent)
        {
            case WelcomeToolIntent.OpenEditor:
                if (OpenEditorCommand.CanExecute(null))
                {
                    OpenEditorCommand.Execute(null);
                }
                break;
            case WelcomeToolIntent.OpenOcrMenu:
                OcrMenuOpenRequested?.Invoke(this, EventArgs.Empty);
                break;
            case WelcomeToolIntent.None:
                break;
        }
    }

    /// <returns>En az bir yeni sayfa hatasız/iptalsiz eklendiyse true / true only if new page(s) were added
    /// with no error and no cancellation.</returns>
    private async Task<bool> ImportIntoDocumentAsync(IReadOnlyList<string> files)
    {
        // İçe aktarma, tarama gibi geri alma geçmişini kapatır (D-054) / closes the undo history like a scan
        ClearHistory();
        var loc = Localizer.Instance;
        var errors = new List<string>();
        var added = new List<PageItemViewModel>();
        var error = await RunBusyAsync(loc["Busy_Importing"], async (progress, ct) =>
        {
            for (var i = 0; i < files.Count; i++)
            {
                var file = files[i];
                ct.ThrowIfCancellationRequested();
                var collected = new List<ImportedPage>();
                try
                {
                    await foreach (var page in _documents!.Importer!.ImportAsync(file, null, ct, this)
                        .ConfigureAwait(false))
                    {
                        collected.Add(page);
                    }

                    ThumbnailSizing.Update(Pages.Count + collected.Count); // büyük belgede küçük resimler küçülür (OI-38)
                    var thumbs = collected.Select(p => TryDecodeThumbnail(p.ImagePath)).ToList();
                    await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        var group = CreateGroup(Path.GetFileName(file));
                        for (var k = 0; k < collected.Count; k++)
                        {
                            var p = collected[k];
                            var item = new PageItemViewModel(p.ImagePath, p.PixelWidth, p.PixelHeight, thumbs[k], isDemo: false)
                            {
                                Dpi = p.Dpi,
                                VectorPdfPath = p.VectorPdfPath,
                                LostFeatures = p.Lost,
                            };
                            AddPage(group, item);
                            added.Add(item);
                        }
                    });
                }
                catch (ImportFailedException ex) when (ex.Kind != ImportErrorKind.Cancelled)
                {
                    DeleteImported(collected);
                    errors.Add(loc.Format("Import_FileError_Format", Path.GetFileName(file), loc["Import_Err_" + ex.Kind]));
                }
                catch
                {
                    DeleteImported(collected);
                    throw;
                }

                progress.Report(new TransferProgress(i + 1, files.Count));
            }
        }).ConfigureAwait(true);

        IsDemoContent = Pages.Any(p => p.IsDemo);
        if (added.Count > 0)
        {
            CurrentPage = added[0];
        }

        RebuildShelfRows();
        var cancelled = error == ExportErrorKind.Cancelled;
        if (error is not null && !cancelled)
        {
            errors.Add(loc["Import_Err_Unknown"]);
        }

        if (errors.Count == 0)
        {
            SetScanMessage(loc.Format("Imported_Format", added.Count), null, isError: false);
        }
        else
        {
            SetScanMessage(loc.Format(added.Count > 0 ? "Imported_Partial_Format" : "Import_Failed_Format", added.Count,
                errors.Count), string.Join(" · ", errors), isError: true);
        }

        return !cancelled && errors.Count == 0 && added.Count > 0;
    }

    /// <summary>
    /// <see cref="IPdfPasswordPrompt"/>: içe aktarma sırasında (arka plan iş parçacığında) çağrılır; maskelenmiş yerel
    /// iletişim kutusunu UI iş parçacığında açar ve kullanıcı yanıtlayana kadar YALNIZCA ÇAĞIRANI bloklar (UI donmaz).
    /// Parola hiçbir yerde (ayar, günlük, pano) tutulmaz; alan her yanıttan hemen sonra temizlenir (D-065).
    /// Called off the UI thread during import; opens the masked local dialog on the UI thread and blocks only the
    /// caller until answered (the UI stays responsive). The password is never persisted anywhere and is cleared
    /// right after use.
    /// </summary>
    async Task<string?> IPdfPasswordPrompt.RequestPasswordAsync(string fileName, int attemptCount,
        CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            _passwordPromptAnswer = tcs;
            PasswordPromptFileName = fileName;
            PasswordPromptIsRetry = attemptCount > 1;
            PasswordPromptValue = string.Empty;
            IsPasswordPromptOpen = true;
        });

        await using var registration = cancellationToken.Register(() => tcs.TrySetResult(null));
        var result = await tcs.Task.ConfigureAwait(false);
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            IsPasswordPromptOpen = false;
            PasswordPromptValue = string.Empty;
            _passwordPromptAnswer = null;
        });
        return result;
    }

    /// <summary>"Dene": girilen parolayla içe aktarmaya devam eder / submits the entered password.</summary>
    [RelayCommand(CanExecute = nameof(CanConfirmPasswordPrompt))]
    private void ConfirmPasswordPrompt()
    {
        var value = PasswordPromptValue;
        PasswordPromptValue = string.Empty;
        _passwordPromptAnswer?.TrySetResult(value);
    }

    private bool CanConfirmPasswordPrompt => !string.IsNullOrEmpty(PasswordPromptValue);

    /// <summary>Vazgeç: bu dosya parolasız/sayfasız kalır; diğer dosyalar etkilenmez / cancels just this file.</summary>
    [RelayCommand]
    private void CancelPasswordPrompt()
    {
        PasswordPromptValue = string.Empty;
        _passwordPromptAnswer?.TrySetResult(null);
    }

    private void DeleteImported(List<ImportedPage> pages)
    {
        foreach (var page in pages)
        {
            _deletePageFile?.Invoke(page.ImagePath);
            if (page.VectorPdfPath is { } vector)
            {
                _deletePageFile?.Invoke(vector);
            }
        }
    }

    // ---------------------------------------------------------------- Ortak / shared

    /// <summary>
    /// Uzun işlemi arka planda çalıştırır; arayüz donmaz, Esc veya İptal güvenle durdurur. Hata türünü döndürür.
    /// Runs a long operation off the UI thread; returns the failure kind or null.
    /// </summary>
    private async Task<ExportErrorKind?> RunBusyAsync(string text,
        Func<IProgress<TransferProgress>, CancellationToken, Task> work)
    {
        _busyCts?.Dispose();
        _busyCts = new CancellationTokenSource();
        var token = _busyCts.Token;
        DismissScanMessage();
        BusyText = text;
        BusyProgressText = null;
        IsBusy = true;
        RefreshCommandStates();
        var progress = new Progress<TransferProgress>(p => BusyProgressText = Localizer.Instance.Format(
            "Busy_Progress_Format", p.Done, p.Total));
        try
        {
            await Task.Run(() => work(progress, token), token).ConfigureAwait(true);
            return null;
        }
        catch (ExportFailedException ex)
        {
            return ex.Kind;
        }
        catch (OperationCanceledException)
        {
            return ExportErrorKind.Cancelled;
        }
        catch (ImportFailedException ex) when (ex.Kind == ImportErrorKind.Cancelled)
        {
            return ExportErrorKind.Cancelled;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or System.ComponentModel.Win32Exception
                                       or System.Runtime.InteropServices.ExternalException)
        {
            return ex is UnauthorizedAccessException ? ExportErrorKind.AccessDenied : ExportErrorKind.Unknown;
        }
        finally
        {
            IsBusy = false;
            BusyText = null;
            BusyProgressText = null;
            RefreshCommandStates();
        }
    }

    /// <summary>Esc / İptal: süren kaydetme, içe aktarma veya yazdırmayı güvenle durdurur / cancels the operation.</summary>
    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void CancelBusy()
    {
        _busyCts?.Cancel();
        OnPropertyChanged(nameof(BusyCancelling));
    }

    /// <summary>
    /// Çok dosyalı çıktıda var olan dosyalar için tek onay (tek dosyada işletim sisteminin sorusu yeterlidir).
    /// One confirmation when generated names already exist.
    /// </summary>
    private async Task<bool> ConfirmOverwriteAsync(IReadOnlyList<string> names)
    {
        var existing = names.Where(File.Exists).ToList();
        if (existing.Count == 0)
        {
            return true;
        }

        OverwriteBodyText = Localizer.Instance.Format("Overwrite_Body_Format", existing.Count,
            string.Join(", ", existing.Take(3).Select(Path.GetFileName)) + (existing.Count > 3 ? " …" : string.Empty));
        _overwriteAnswer = new TaskCompletionSource<bool>();
        IsOverwriteConfirmOpen = true;
        var answer = await _overwriteAnswer.Task.ConfigureAwait(true);
        IsOverwriteConfirmOpen = false;
        return answer;
    }

    [RelayCommand]
    private void ConfirmOverwrite() => _overwriteAnswer?.TrySetResult(true);

    [RelayCommand]
    private void CancelOverwrite() => _overwriteAnswer?.TrySetResult(false);

    [RelayCommand(CanExecute = nameof(HasOutputActions))]
    private void OpenOutput()
    {
        if (LastOutputPath is { } path)
        {
            _documents?.Dialogs?.OpenFile(path);
        }
    }

    [RelayCommand(CanExecute = nameof(HasOutputActions))]
    private void ShowOutputInFolder()
    {
        if (LastOutputPath is { } path)
        {
            _documents?.Dialogs?.ShowInFolder(path);
        }
    }

    private void ShowOutput(string title, string body, string path)
    {
        // Klasör yalnızca başarılı kayıttan sonra hatırlanır (yazılamayan konum önerilmez) / remember only on success
        RememberSaveFolder(path);
        SetScanMessage(title, body, isError: false);
        LastOutputPath = path;
        OpenOutputCommand.NotifyCanExecuteChanged();
        ShowOutputInFolderCommand.NotifyCanExecuteChanged();
    }

    private void ShowExportError(ExportErrorKind kind)
    {
        var loc = Localizer.Instance;
        if (kind == ExportErrorKind.Cancelled)
        {
            SetScanMessage(loc["Save_Cancelled"], loc["Save_Kept"], isError: false);
            return;
        }

        SetScanMessage(loc["Save_Failed"], loc["Export_Err_" + kind] + " " + loc["Save_Kept"], isError: true);
    }

    private void RememberSaveFolder(string path)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } folder && folder != Settings.LastSaveFolder)
        {
            Persist(Settings with { LastSaveFolder = folder });
        }
    }

    // ---------------------------------------------------------------- Onaylarda kaydet / save in confirmations

    /// <summary>
    /// "PDF olarak kaydet, sonra yeni belge": belge yalnızca kayıt başarıyla doğrulanınca kapatılır; ardından bekleyen
    /// işlem (yeni tarama veya içe aktarma) yapılır. The document closes only after a verified save.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsPdfExportAvailable))]
    private async Task SaveThenNew()
    {
        IsNewDocumentConfirmOpen = false;
        IsDiscardConfirmOpen = false;
        if (!await SavePdfAsync(Core.Documents.SaveScope.AllPages).ConfigureAwait(true))
        {
            _pendingImport = null;
            return;
        }

        CloseDocument();
        await ContinuePendingAsync().ConfigureAwait(true);
    }

    private async Task ContinuePendingAsync()
    {
        if (_pendingImport is { } pending)
        {
            IsWelcomeVisible = false;
            _pendingImport = null;
            if (await ImportIntoDocumentAsync(pending.Files).ConfigureAwait(true))
            {
                HandleToolIntentSuccess(pending.Intent);
            }

            return;
        }

        StartNewScanFromWelcome();
    }

    /// <summary>Çıkış onayında "PDF olarak kaydet ve kapat" / save then exit.</summary>
    [RelayCommand(CanExecute = nameof(IsPdfExportAvailable))]
    private async Task SaveAndExit()
    {
        IsExitConfirmOpen = false;
        if (await SavePdfAsync(Core.Documents.SaveScope.AllPages).ConfigureAwait(true))
        {
            ExitConfirmed?.Invoke(this, EventArgs.Empty);
        }
    }
}

/// <summary>Karşılama stüdyo aracının içe aktarma sonrası isteği (P009B-007); bekleyen onaydan sonra da korunur.
/// What a welcome studio tool wants once import succeeds; survives a queued unsaved-document confirmation.</summary>
public enum WelcomeToolIntent
{
    None,
    OpenEditor,
    OpenOcrMenu,
}
