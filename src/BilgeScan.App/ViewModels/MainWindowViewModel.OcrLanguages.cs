using BilgeScan.App.Localization;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Ocr;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isOcrLanguagesOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OcrLanguageActionText), nameof(OcrLanguageStatus))]
    private OptionItem? _selectedAdditionalOcrLanguage;

    public IReadOnlyList<OptionItem> AdditionalOcrLanguages { get; } = Enum.GetValues<OcrLanguage>()
        .Where(l => l is not (OcrLanguage.TurkishEnglish or OcrLanguage.Turkish or OcrLanguage.English))
        .Select(l => new OptionItem(l, () => Localizer.Instance["Ocr_Lang_" + l])).ToArray();

    private bool CanManageOcrFromSettings => IsSettingsOpen && !IsBusy && !IsScanInProgress &&
        _documents?.Recognizer is TesseractRecognizer { CanInstallLanguages: true };

    [RelayCommand(CanExecute = nameof(CanManageOcrFromSettings))]
    private void OpenOcrLanguagesFromSettings()
    {
        if (!CanManageOcrFromSettings) return;
        CloseDialog();
        OpenOcrLanguages();
    }

    private bool CanManageOcrLanguages => _documents?.Recognizer is TesseractRecognizer { CanInstallLanguages: true } &&
        !IsBusy && !IsScanInProgress && !IsAnyDialogOpen;

    public string OcrLanguageStatus => SelectedAdditionalOcrLanguage?.Value is OcrLanguage language
        ? Localizer.Instance[OcrSupported(language) ? "Ocr_Pack_Installed" : "Ocr_Pack_Missing"]
        : string.Empty;

    public string OcrLanguageActionText => SelectedAdditionalOcrLanguage?.Value is OcrLanguage language && OcrSupported(language)
        ? Localizer.Instance["Ocr_Pack_Select"] : Localizer.Instance["Ocr_Pack_Install"];

    public string CurrentOcrLanguageText => Settings.PdfOcrLanguage switch
    {
        OcrLanguage.TurkishEnglish => Localizer.Instance["Ocr_Lang_Both"],
        _ => Localizer.Instance["Ocr_Lang_" + Settings.PdfOcrLanguage],
    };

    [RelayCommand(CanExecute = nameof(CanManageOcrLanguages))]
    private void OpenOcrLanguages()
    {
        if (!CanManageOcrLanguages) return;
        foreach (var item in AdditionalOcrLanguages) item.Refresh();
        SelectedAdditionalOcrLanguage = AdditionalOcrLanguages.FirstOrDefault(i => Equals(i.Value, Settings.PdfOcrLanguage))
            ?? AdditionalOcrLanguages[0];
        IsOcrLanguagesOpen = true;
    }

    [RelayCommand]
    private void CloseOcrLanguages()
    {
        IsOcrLanguagesOpen = false;
        SelectedAdditionalOcrLanguage = null;
    }

    [RelayCommand]
    private async Task InstallOrSelectOcrLanguage()
    {
        if (!IsOcrLanguagesOpen || IsBusy || IsScanInProgress ||
            SelectedAdditionalOcrLanguage?.Value is not OcrLanguage language ||
            _documents?.Recognizer is not TesseractRecognizer { CanInstallLanguages: true } recognizer) return;

        CloseOcrLanguages();
        var loc = Localizer.Instance;
        var error = await RunBusyAsync(loc["Ocr_Pack_Busy"], async (_, ct) =>
        {
            try { await recognizer.InstallLanguageAsync(language, ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            { throw new IOException("Language pack could not be installed.", ex); }
        }).ConfigureAwait(true);

        if (error is not null)
        {
            SetScanMessage(loc[error == ExportErrorKind.Cancelled ? "RecognizeText_Cancelled" : "Ocr_Pack_Failed"], null,
                isError: error != ExportErrorKind.Cancelled);
            return;
        }
        SetOcrLanguage(language);
        SetScanMessage(loc.Format("Ocr_Pack_Selected", loc["Ocr_Lang_" + language]), null, isError: false);
    }
}
