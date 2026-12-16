using BilgeScan.App.Localization;
using BilgeScan.Core.Documents;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isBarcodeOpen;

    [ObservableProperty] private string? _barcodeBody;
    [ObservableProperty] private string? _barcodeStatus;

    private bool CanRecognizeBarcodes => CanEditTargets && !IsAnyDialogOpen &&
        _documents?.Enhancer?.SupportsBarcodeRecognition == true;

    [RelayCommand(CanExecute = nameof(CanRecognizeBarcodes))]
    private async Task RecognizeBarcodes()
    {
        if (!CanRecognizeBarcodes || _documents?.Enhancer is not { } enhancer) return;
        var pages = EditTargets.ToArray();
        var loc = Localizer.Instance;
        var results = new List<string>();
        int found = 0, failed = 0;
        var error = await RunBusyAsync(loc["Barcode_Busy"], async (progress, ct) =>
        {
            for (var i = 0; i < pages.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var values = await enhancer.RecognizeBarcodesAsync(pages[i].ImagePath, ct).ConfigureAwait(false);
                    foreach (var value in values)
                    {
                        results.Add($"{loc.Format("Barcode_Page", pages[i].Number)} / {value.Format}{Environment.NewLine}{value.Text}");
                        found++;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    failed++;
                }
                progress.Report(new TransferProgress(i + 1, pages.Length));
            }
        }).ConfigureAwait(true);

        if (error is not null)
        {
            SetScanMessage(loc[error == ExportErrorKind.Cancelled ? "RecognizeText_Cancelled" : "Barcode_Failed"], null,
                isError: error != ExportErrorKind.Cancelled);
            return;
        }
        BarcodeBody = string.Join(Environment.NewLine + Environment.NewLine, results);
        BarcodeStatus = loc.Format("Barcode_Status", found, failed, pages.Length);
        IsBarcodeOpen = true;
    }

    [RelayCommand]
    private void CloseBarcode()
    {
        IsBarcodeOpen = false;
        BarcodeBody = null;
        BarcodeStatus = null;
    }
}
