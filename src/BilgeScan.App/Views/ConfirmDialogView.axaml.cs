using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input.Platform;
using BilgeScan.App.ViewModels;

namespace BilgeScan.App.Views;

public sealed partial class ConfirmDialogView : UserControl
{
    public ConfirmDialogView() => InitializeComponent();

    /// <summary>
    /// P019A: metin kutusunun kendi seçimine ek, açık panoya kopyalama (yerel; ağa gitmez).
    /// Explicit clipboard copy, in addition to the text box's own selection; local only, never sent anywhere.
    /// </summary>
    private async void OnCopyBarcodeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { BarcodeBody: { } text }
            && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text).ConfigureAwait(true);
    }

    private async void OnCopyRecognizedTextClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel { RecognizeTextBody: { } text }
            && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text).ConfigureAwait(true);
        }
    }
}
