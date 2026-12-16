using System.Collections.ObjectModel;
using BilgeScan.App.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Bir tarama işleminin sayfaları ("Tarama 1", "Tarama 2" …). Gruplar ayrı dosya DEĞİLDİR; hepsi tek belgedir.
/// Kullanıcı isterse sonradan ayrı belgeye dönüştürür (P004).
/// Pages from one scan run ("Scan 1", "Scan 2" …). Groups are NOT separate files; together they form one document.
/// </summary>
public sealed partial class ScanGroupViewModel : ObservableObject
{
    private readonly Action _changed;

    [ObservableProperty]
    private bool _isExpanded = true;

    public ScanGroupViewModel(int number, Action changed, string? label = null)
    {
        Number = number;
        _changed = changed;
        Label = label;
    }

    public int Number { get; }

    /// <summary>İçe aktarılan grubun dosya adı (taramada null) / file name of an imported group.</summary>
    public string? Label { get; }

    public ObservableCollection<PageItemViewModel> Pages { get; } = [];

    public string Title => Label is { } label
        ? Localizer.Instance.Format("Ws_ImportGroupTitle_Format", Number, label)
        : Localizer.Instance.Format("Ws_GroupTitle_Format", Number);

    public string Summary => Localizer.Instance.Format("Ws_GroupSum_Format", Pages.Count);

    /// <summary>Grubu aç/kapat / expand or collapse the group.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void Toggle() => IsExpanded = !IsExpanded;

    partial void OnIsExpandedChanged(bool value) => _changed();

    public void RefreshText()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Summary));
    }
}

/// <summary>
/// Sanallaştırılmış raf listesinin satırı: ya bir grup başlığı ya da bir sıra küçük resim. Liste satır satır
/// sanallaştırılır; ekranda görünmeyen satırların denetimleri oluşturulmaz.
/// A row of the virtualised shelf list: a group header or one row of thumbnails.
/// </summary>
public abstract class ShelfRow;

public sealed class ShelfGroupRow(ScanGroupViewModel group) : ShelfRow
{
    public ScanGroupViewModel Group { get; } = group;
}

public sealed class ShelfPageRow(IReadOnlyList<ShelfCell> cells, int columns) : ShelfRow
{
    public IReadOnlyList<ShelfCell> Cells { get; } = cells;

    public int Columns { get; } = columns;
}
