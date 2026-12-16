using Avalonia.Media.Imaging;
using BilgeScan.App.Localization;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    internal bool CanPasteImage => !_disposed && CanImportFiles && !IsCapturingShortcut;

    internal void ReportClipboardFailure()
    {
        if (CanPasteImage)
        {
            SetScanMessage(Localizer.Instance["Clipboard_Failed"], null, isError: true);
        }
    }

    // Explicit paste appends even from the welcome screen, never replacing unsaved pages.
    // Store the PNG only in local session scratch space and remove the source after import.
    internal async Task<bool> ImportClipboardImageAsync(Bitmap? bitmap)
    {
        if (!CanPasteImage)
        {
            return false;
        }

        if (bitmap is null)
        {
            SetScanMessage(Localizer.Instance["Clipboard_Empty"], null, isError: false);
            return false;
        }

        var size = bitmap.PixelSize;
        if (size.Width <= 0 || size.Height <= 0 || (long)size.Width * size.Height > Naps2DocumentImporter.MaxPixels)
        {
            ReportClipboardFailure();
            return false;
        }

        string? folder = null;
        string? path = null;
        try
        {
            var store = _documents?.Journal as SessionPageStore;
            store?.EnsureCreated();
            folder = Path.Combine(store?.TempDirectory ?? Path.GetTempPath(), "bilgescan-paste-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            path = Path.Combine(folder, Localizer.Instance["Clipboard_Source"] + ".png");
            bitmap.Save(path, PngBitmapEncoderOptions.Default);
            IsWelcomeVisible = false;
            return await ImportIntoDocumentAsync([path]).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ReportClipboardFailure();
            return false;
        }
        finally
        {
            if (path is not null)
            {
                SessionPageStore.TryDelete(path);
            }

            if (folder is not null)
            {
                try { Directory.Delete(folder); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
