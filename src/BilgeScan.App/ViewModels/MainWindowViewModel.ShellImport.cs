using BilgeScan.App.Localization;

namespace BilgeScan.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    // Called by startup only. False means the request remains queued, not discarded.
    internal async Task<bool> TryAcceptShellImportAsync(IReadOnlyList<string> files)
    {
        if (files.Count == 0 || _disposed)
            return true;

        if (!IsImportAvailable)
        {
            SetScanMessage(Localizer.Instance["ShellImport_Unavailable"], null, isError: true);
            return true;
        }

        if (!CanImportFiles || RecoverDocumentCommand.IsRunning)
            return false;

        // Shell Open is a new document operation, never a silent merge into recovered work.
        if (HasPages && IsDocumentDirty)
        {
            _pendingImport = new PendingImport(files.ToArray(), WelcomeToolIntent.None);
            IsNewDocumentConfirmOpen = true;
            return true;
        }

        if (HasPages)
            CloseDocument();

        await ImportPathsAsync(files).ConfigureAwait(true);
        return true;
    }
}
