using Avalonia.Layout;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.Core.Documents;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isImageCombineOpen;

    [ObservableProperty]
    private PageItemViewModel? _combineFirst;

    [ObservableProperty]
    private PageItemViewModel? _combineSecond;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CombineOrientation))]
    private bool _combineSideBySide;

    public Orientation CombineOrientation => CombineSideBySide ? Orientation.Horizontal : Orientation.Vertical;

    private bool CanOpenImageCombine => CanTransfer && _documents?.Exporter?.SupportsImageCombine == true
        && _documents.Dialogs is not null && SelectedPages.Count == 2
        && SelectedPages.All(p => p.VectorPdfPath is null && Pages.Contains(p));

    [RelayCommand(CanExecute = nameof(CanOpenImageCombine))]
    private void OpenImageCombine()
    {
        if (!CanOpenImageCombine)
        {
            return;
        }

        var sources = Pages.Where(SelectedPages.Contains).ToArray();
        CombineFirst = sources[0];
        CombineSecond = sources[1];
        CombineSideBySide = false;
        IsImageCombineOpen = true;
    }

    [RelayCommand]
    private void CloseImageCombine()
    {
        IsImageCombineOpen = false;
        CombineFirst = null;
        CombineSecond = null;
    }

    private bool CanSaveCombined => IsImageCombineOpen && !IsBusy && !IsScanInProgress
        && CombineFirst is not null && CombineSecond is not null;

    [RelayCommand(CanExecute = nameof(CanSaveCombined))]
    private async Task SaveCombined(string? format)
    {
        if (!CanSaveCombined || CombineFirst is not { } first || CombineSecond is not { } second
            || _documents?.Exporter is not { } exporter || _documents.Dialogs is not { } dialogs)
        {
            return;
        }

        FileTypeChoice type;
        switch (format)
        {
            case "pdf": type = _pdfType; break;
            case "jpg": type = new FileTypeChoice("JPEG", ["*.jpg"]); break;
            case "png": type = new FileTypeChoice("PNG", ["*.png"]); break;
            default: return;
        }

        var loc = Localizer.Instance;
        ExportPage[] snapshot = [first.ToExportPage(), second.ToExportPage()];
        var horizontal = CombineSideBySide;
        var target = await dialogs.PickSaveFileAsync(loc["Combine_SaveTitle"], loc["Combine_DefaultName"] + "." + format,
            Settings.LastSaveFolder, [type]).ConfigureAwait(true);
        if (target is null || !CanSaveCombined || !Pages.Contains(first) || !Pages.Contains(second)
            || snapshot[0] != first.ToExportPage() || snapshot[1] != second.ToExportPage())
        {
            return;
        }

        if (File.Exists(target))
        {
            SetScanMessage(loc["Save_Failed"], loc["IdCard_NewFile"], isError: true);
            return;
        }

        CloseImageCombine();
        var error = await RunBusyAsync(loc["Busy_CombiningImages"], async (_, ct) =>
            await exporter.ExportCombinedImagesAsync(snapshot, target, horizontal, ct).ConfigureAwait(false)).ConfigureAwait(true);
        if (error is { } failure)
        {
            ShowExportError(failure);
            return;
        }

        ShowOutput(loc["Combine_Saved"], Path.GetFileName(target), target);
    }
}
