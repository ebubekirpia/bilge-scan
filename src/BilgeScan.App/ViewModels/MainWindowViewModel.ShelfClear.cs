using BilgeScan.App.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Raf araçları (P007B): "Temizle" (sayfa sayısı ve kaydedilmemiş değişiklik bilgisiyle onay; Ctrl+Z ile geri alınır) ve
/// "Son taranan grubu seç". Temizleme yalnızca belgedeki sayfaları çıkarır; kaydedilmiş harici dosyalara DOKUNULMAZ.
/// Shelf tools: Clear (confirmed, undoable) and Select last scanned group. Saved external files are never touched.
/// </summary>
public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isClearConfirmOpen;

    [ObservableProperty]
    private string _clearBodyText = string.Empty;

    private bool CanClearShelf => HasPages && CanEditPages && !IsAnyDialogOpen && !IsWelcomeVisible;

    /// <summary>Raftaki tüm sayfaları (onayla) belgeden çıkarır; Ctrl+Z geri alır.</summary>
    [RelayCommand(CanExecute = nameof(CanClearShelf))]
    private void ClearShelf()
    {
        var loc = Localizer.Instance;
        ClearBodyText = loc.Format(
            IsDocumentDirty ? "Clear_Body_Dirty_Format" : "Clear_Body_Saved_Format", Pages.Count);
        IsClearConfirmOpen = true;
    }

    [RelayCommand]
    private void ConfirmClear()
    {
        IsClearConfirmOpen = false;
        DeletePages(Pages.ToList()); // tek geri alma adımı / one undo step
    }

    [RelayCommand]
    private void CancelClear() => IsClearConfirmOpen = false;

    private bool CanSelectLastGroup => HasPages && Groups.Any(g => g.Pages.Count > 0) && !IsAnyDialogOpen;

    /// <summary>Son taranan (en son eklenen) grubun sayfalarını topluca seçer.</summary>
    [RelayCommand(CanExecute = nameof(CanSelectLastGroup))]
    private void SelectLastGroup()
    {
        var last = Groups.LastOrDefault(g => g.Pages.Count > 0);
        if (last is null)
        {
            return;
        }

        SelectedPages.Clear();
        foreach (var page in last.Pages)
        {
            SelectedPages.Add(page);
        }

        CurrentPage = last.Pages[0];
    }
}
