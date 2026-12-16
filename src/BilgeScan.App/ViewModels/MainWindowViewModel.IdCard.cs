using BilgeScan.App.Localization;
using BilgeScan.Core.Documents;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private bool CanSaveIdCardPdf => IsPdfExportAvailable && CanTransfer
        && _documents?.Exporter?.SupportsIdCardPdf == true
        && SelectedPages.Count == 2 && SelectedPages.All(p => p.VectorPdfPath is null && Pages.Contains(p));

    // Only the explicitly selected two raster pages, in document order.
    // A separate output does not mark the source document saved.
    [RelayCommand(CanExecute = nameof(CanSaveIdCardPdf))]
    private async Task SaveIdCardPdf()
    {
        if (!CanSaveIdCardPdf || _documents?.Exporter is not { } exporter || _documents.Dialogs is not { } dialogs)
        {
            return;
        }

        var sources = Pages.Where(SelectedPages.Contains).ToList();
        var snapshot = sources.Select(p => p.ToExportPage()).ToList();
        var loc = Localizer.Instance;
        var target = await dialogs.PickSaveFileAsync(loc.Format("IdCard_SaveTitle_Format", sources[0].Number, sources[1].Number),
            loc["IdCard_DefaultName"] + ".pdf", Settings.LastSaveFolder, [_pdfType]).ConfigureAwait(true);
        if (target is null || !CanSaveIdCardPdf
            || !sources.SequenceEqual(Pages.Where(SelectedPages.Contains))
            || !snapshot.SequenceEqual(sources.Select(p => p.ToExportPage())))
        {
            return;
        }

        if (File.Exists(target))
        {
            SetScanMessage(loc["Save_Failed"], loc["IdCard_NewFile"], isError: true);
            return;
        }

        var error = await RunBusyAsync(loc["Busy_SavingPdf"], async (_, ct) =>
            await exporter.ExportIdCardPdfAsync(snapshot, target, ct).ConfigureAwait(false)).ConfigureAwait(true);
        if (error is { } failure)
        {
            ShowExportError(failure);
            return;
        }

        ShowOutput(loc["IdCard_Saved"], Path.GetFileName(target), target);
    }
}
