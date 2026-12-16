using System.Collections.ObjectModel;
using BilgeScan.Core.Documents;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// P019C: bir sayfanın düzenlenebilir tablo ızgarası. Otomatik tanıma başarılıysa ızgara tanınan hücrelerle
/// doldurulur; değilse (<see cref="LimitationText"/> doludur) kullanıcının elle oluşturabileceği küçük, boş bir
/// ızgarayla başlar — hiçbir satır/sütun uydurulmaz.
/// A page's editable table grid. When automatic recognition succeeds the grid is pre-filled; otherwise
/// (<see cref="LimitationText"/> is set) it starts as a small, empty grid the user can build by hand — nothing
/// is fabricated.
/// </summary>
public sealed partial class TablePageViewModel : ObservableObject
{
    public required string PageLabel { get; init; }

    public TableRecognitionStatus Status { get; init; }

    [ObservableProperty]
    private string? _limitationText;

    public ObservableCollection<ObservableCollection<TableCellViewModel>> Rows { get; } = [];

    public int ColumnCount => Rows.Count > 0 ? Rows[0].Count : 0;
}

/// <summary>Tablodaki tek, düzenlenebilir bir hücre / a single, editable table cell.</summary>
public sealed partial class TableCellViewModel : ObservableObject
{
    [ObservableProperty]
    private string _value = string.Empty;
}
