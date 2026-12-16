using System.Collections.ObjectModel;
using BilgeScan.App.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// P018C1: elle çift taraflı (duplex) birleştirme. Tek taraflı ADF'de önce ön yüzler, sonra arka yüzler ayrı ayrı
/// taranır; bu araç iki mevcut kaynaktan (bir tarama grubu veya geçerli seçim) sayfaları ön/arka olarak sırayla
/// serpiştirir. Yalnızca eşit sayıda sayfa desteklenir (ilk sürüm); sayı tutmazsa kullanıcı elle düzeltir, hiçbir
/// sayfa atlanmaz/doldurulmaz. Önizleme ile kontrol edilip tek geri alınabilir adımda uygulanır; otomatik tarama
/// veya kaydetme başlatmaz, ilişkisiz gruplara dokunmaz, sayfa kopyalamaz/rasterize etmez — özgün dosya, bağlantı,
/// meta veri, DPI ve sayfa kimliği korunur.
/// Manual duplex assembly for single-sided ADF scans: interleaves two existing sources (a scan group or the
/// current selection) as fronts/backs, with an optional reversed back-pass order and a 180° back rotation. Equal
/// counts only in this revision — a mismatch is explained and left for the user to correct by hand; no page is
/// ever skipped or padded. Preview first, apply in one undoable step; never starts a scan or autosave/export,
/// never touches unrelated groups, and never copies or rasterises a page.
/// </summary>
public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isManualDuplexOpen;

    [ObservableProperty]
    private DuplexSourceOption? _duplexFrontSource;

    [ObservableProperty]
    private DuplexSourceOption? _duplexBackSource;

    [ObservableProperty]
    private bool _duplexReverseBackOrder;

    [ObservableProperty]
    private bool _duplexRotateBack180;

    public ObservableCollection<DuplexSourceOption> DuplexSourceOptions { get; } = [];

    /// <summary>En az iki ayrı kaynak (grup veya geçerli seçim) yoksa araç anlamsızdır / needs two distinct sources.</summary>
    private int DuplexAvailableSourceCount => Groups.Count + (SelectedPages.Count > 0 ? 1 : 0);

    private bool CanOpenManualDuplex => CanEditPages && !IsAnyDialogOpen && DuplexAvailableSourceCount >= 2;

    /// <summary>Araç çubuğu "Diğer" menüsü / the workspace "More" menu.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenManualDuplex))]
    private void OpenManualDuplex()
    {
        RebuildDuplexSourceOptions();
        DuplexFrontSource = DuplexSourceOptions.ElementAtOrDefault(0);
        DuplexBackSource = DuplexSourceOptions.ElementAtOrDefault(1);
        DuplexReverseBackOrder = false;
        DuplexRotateBack180 = false;
        IsManualDuplexOpen = true;
        NotifyDuplexState();
    }

    /// <summary>Vazgeç: hiçbir şey değişmez / cancel: nothing changes.</summary>
    [RelayCommand]
    private void CancelManualDuplex() => IsManualDuplexOpen = false;

    private void RebuildDuplexSourceOptions()
    {
        DuplexSourceOptions.Clear();
        foreach (var group in Groups)
        {
            DuplexSourceOptions.Add(new DuplexSourceOption(() => group.Title, [.. group.Pages], group));
        }

        if (SelectedPages.Count > 0)
        {
            var selected = Pages.Where(SelectedPages.Contains).ToList();
            DuplexSourceOptions.Add(new DuplexSourceOption(
                () => Localizer.Instance.Format("Duplex_SelectionOption_Format", selected.Count), selected, null));
        }
    }

    /// <summary>Dil değişince diyalogdaki kaynak başlıklarını yeniler / refreshes source titles on language change.</summary>
    private void RefreshDuplexSourceTitles()
    {
        foreach (var option in DuplexSourceOptions)
        {
            option.Refresh();
        }
    }

    public int DuplexFrontCount => DuplexFrontSource?.Pages.Count ?? 0;

    public int DuplexBackCount => DuplexBackSource?.Pages.Count ?? 0;

    /// <summary>Aynı kaynak hem ön hem arka için seçildi mi (yinelenen seçim reddi) / same source picked twice.</summary>
    public bool DuplexIsSameSource => DuplexFrontSource is not null && ReferenceEquals(DuplexFrontSource, DuplexBackSource);

    /// <summary>Ön ve arka kaynaklar sayfa paylaşıyor mu (örtüşen seçim) / do the sources share any page.</summary>
    private bool DuplexOverlaps => DuplexFrontSource is { } f && DuplexBackSource is { } b && !ReferenceEquals(f, b)
                                   && f.Pages.Intersect(b.Pages).Any();

    public bool DuplexHasMismatch => DuplexFrontSource is not null && DuplexBackSource is not null && !DuplexIsSameSource
                                     && !DuplexOverlaps && DuplexFrontCount != DuplexBackCount && DuplexFrontCount > 0
                                     && DuplexBackCount > 0;

    /// <summary>Uygula düğmesi neden kapalı: eksik/yinelenen/örtüşen/sayısı tutmayan kaynak / why Apply is disabled.</summary>
    public string DuplexMismatchText
    {
        get
        {
            var loc = Localizer.Instance;
            if (DuplexFrontSource is null || DuplexBackSource is null)
            {
                return string.Empty;
            }

            if (DuplexIsSameSource)
            {
                return loc["Duplex_SameSource"];
            }

            if (DuplexOverlaps)
            {
                return loc["Duplex_Overlap"];
            }

            if (DuplexFrontCount == 0 || DuplexBackCount == 0)
            {
                return loc["Duplex_Empty"];
            }

            return DuplexFrontCount != DuplexBackCount
                ? loc.Format("Duplex_MismatchCount_Format", DuplexFrontCount, DuplexBackCount)
                : string.Empty;
        }
    }

    public bool CanApplyManualDuplex => DuplexFrontSource is { Pages.Count: > 0 } front
                                        && DuplexBackSource is { Pages.Count: > 0 } back && !DuplexIsSameSource
                                        && front.Pages.Count == back.Pages.Count && !DuplexOverlaps;

    /// <summary>Uygulamadan önceki serpiştirilmiş önizleme etiketleri / preview labels before applying.</summary>
    public IReadOnlyList<string> DuplexPreviewLabels => BuildDuplexPreview();

    public bool HasDuplexPreview => DuplexPreviewLabels.Count > 0;

    public bool HasDuplexWarning => !string.IsNullOrEmpty(DuplexMismatchText);

    private List<string> BuildDuplexPreview()
    {
        if (DuplexFrontSource is not { Pages.Count: > 0 } front || DuplexBackSource is not { Pages.Count: > 0 } back
            || DuplexIsSameSource || DuplexOverlaps || front.Pages.Count != back.Pages.Count)
        {
            return [];
        }

        var loc = Localizer.Instance;
        var backs = DuplexReverseBackOrder ? Enumerable.Reverse(back.Pages).ToList() : back.Pages.ToList();
        var labels = new List<string>(front.Pages.Count * 2);
        for (var i = 0; i < front.Pages.Count; i++)
        {
            labels.Add(loc.Format("Duplex_PreviewFront_Format", front.Pages[i].Number));
            labels.Add(loc.Format(DuplexRotateBack180 ? "Duplex_PreviewBackRotated_Format" : "Duplex_PreviewBack_Format",
                backs[i].Number));
        }

        return labels;
    }

    partial void OnDuplexFrontSourceChanged(DuplexSourceOption? value) => NotifyDuplexState();

    partial void OnDuplexBackSourceChanged(DuplexSourceOption? value) => NotifyDuplexState();

    partial void OnDuplexReverseBackOrderChanged(bool value) => NotifyDuplexState();

    partial void OnDuplexRotateBack180Changed(bool value) => NotifyDuplexState();

    private void NotifyDuplexState()
    {
        OnPropertyChanged(nameof(DuplexFrontCount));
        OnPropertyChanged(nameof(DuplexBackCount));
        OnPropertyChanged(nameof(DuplexIsSameSource));
        OnPropertyChanged(nameof(DuplexHasMismatch));
        OnPropertyChanged(nameof(DuplexMismatchText));
        OnPropertyChanged(nameof(HasDuplexWarning));
        OnPropertyChanged(nameof(DuplexPreviewLabels));
        OnPropertyChanged(nameof(HasDuplexPreview));
        OnPropertyChanged(nameof(CanApplyManualDuplex));
        ApplyManualDuplexCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Ön ve arka sayfaları tek geri alınabilir adımda serpiştirir; hiçbir sayfa kopyalanmaz/rasterize edilmez,
    /// yalnızca sırası değişir (isteğe bağlı 180° arka döndürme hariç). Sonuç, ön yüzlerin ilk sayfasının o anki
    /// grubuna katılır (sürükle-bırak/taşımadaki ilkeyle aynı); arkaların eski konumu boşalır ve boşalan grup,
    /// diğer düzenlemelerde olduğu gibi kaldırılır. İlişkisiz gruplar dokunulmadan kalır.
    /// Interleaves fronts/backs in one undoable step; no page is copied or rasterised, only reordered (aside from
    /// the optional 180° back rotation). The result joins the current group of the fronts' first page (the same
    /// rule drag/move already uses); the backs' old spot empties out and an empty group is dropped, exactly like
    /// every other edit. Unrelated groups are left untouched.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApplyManualDuplex))]
    private void ApplyManualDuplex()
    {
        // Refuse stale or invalid previews rather than silently pairing a subset of their pages.
        if (!IsManualDuplexOpen || !CanApplyManualDuplex || IsScanInProgress || IsBusy
            || DuplexFrontSource is not { } front || DuplexBackSource is not { } back)
        {
            return;
        }

        var frontPages = front.Pages.ToList();
        var backPages = back.Pages.ToList();
        if (frontPages.Any(p => !Pages.Contains(p)) || backPages.Any(p => !Pages.Contains(p))
            || frontPages.Concat(backPages).Distinct().Count() != frontPages.Count + backPages.Count)
        {
            return;
        }

        IsManualDuplexOpen = false;
        // The general editing gate intentionally rejects all open dialogs.
        // Close this confirmation first, then respect the normal workspace gate.
        if (!CanEditPages)
        {
            return;
        }

        var orderedBacks = DuplexReverseBackOrder ? Enumerable.Reverse(backPages).ToList() : backPages;
        var interleaved = new List<PageItemViewModel>(frontPages.Count * 2);
        for (var i = 0; i < frontPages.Count; i++)
        {
            interleaved.Add(frontPages[i]);
            interleaved.Add(orderedBacks[i]);
        }

        var targetGroup = frontPages[0].Group;
        var moving = new HashSet<PageItemViewModel>(frontPages.Concat(backPages));
        var slices = new List<GroupSlice>();
        foreach (var slice in Capture().Slices)
        {
            var kept = slice.Pages.Where(p => !moving.Contains(p)).ToList();
            if (ReferenceEquals(slice.Group, targetGroup))
            {
                var anchorIndex = Array.IndexOf(slice.Pages, frontPages[0]);
                var movedBefore = slice.Pages.Take(anchorIndex).Count(moving.Contains);
                kept.InsertRange(anchorIndex - movedBefore, interleaved);
            }

            slices.Add(new GroupSlice(slice.Group, [.. kept]));
        }

        Action? rotateBack = null;
        if (DuplexRotateBack180)
        {
            var toRotate = backPages;
            rotateBack = () => RotateDuplexBacks(toRotate);
        }

        if (!Commit([.. slices], rotateBack, focus: frontPages[0], keepSelection: false))
        {
            return;
        }

        var loc = Localizer.Instance;
        SetScanMessage(loc.Format("Duplex_Done_Format", interleaved.Count), loc["Edit_UndoHint"], isError: false);
    }

    private static void RotateDuplexBacks(List<PageItemViewModel> backPages)
    {
        foreach (var page in backPages)
        {
            page.Rotate(2);
        }
    }
}

/// <summary>
/// Elle duplex diyaloğundaki tek bir kaynak: bir tarama grubu veya diyalog açıldığındaki geçerli seçim. Grup null
/// ise kaynak bir seçimdir (birden çok gruba yayılabilir).
/// A single source in the manual-duplex dialog: a scan group, or the selection at the time the dialog opened.
/// A null group means the source is a selection (it may span more than one group).
/// </summary>
public sealed class DuplexSourceOption : ObservableObject
{
    private readonly Func<string> _title;

    public DuplexSourceOption(Func<string> title, IReadOnlyList<PageItemViewModel> pages, ScanGroupViewModel? group)
    {
        _title = title;
        Pages = pages;
        Group = group;
    }

    public string Title => _title();

    public IReadOnlyList<PageItemViewModel> Pages { get; }

    public ScanGroupViewModel? Group { get; }

    /// <summary>Dil değişince başlığı yeniden okutur / re-reads the title text after a language change.</summary>
    public void Refresh() => OnPropertyChanged(nameof(Title));

    public override string ToString() => Title;
}
