using BilgeScan.App.Localization;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Sayfa yönetimi (P003): döndürme, silme, taşıma/sıralama ve geri al/yinele.
/// <list type="bullet">
/// <item>Belge sırası her zaman grupların ardışık birleşimidir; taşınan sayfa hedef sayfanın grubuna katılır,
/// boş kalan grup kaldırılır. Gruplar ayrı dosya değildir.</item>
/// <item>Döndürme tahribatsızdır (sayfa dosyası değişmez, D-053).</item>
/// <item>Her düzenleme önce yeni düzeni hesaplar, sonra tek seferde uygular; hata olursa önceki düzen geri yüklenir,
/// belge yarım kalmaz.</item>
/// <item>Geri alma geçmişi belge düzeninin anlık görüntüsüdür (en çok <see cref="MaxHistorySteps"/> adım). Silinen
/// sayfanın dosyası geri alınabildiği sürece diskte kalır; geçmişten düşünce silinir. Geçmişte bekleyen sayfaların
/// küçük resmi bellekten bırakılır; bekleyen dosyaların toplamı <see cref="MaxRetainedDeletedBytes"/> ile sınırlıdır.</item>
/// <item>Yeni tarama geçmişi kapatır (D-054); tarama sürerken düzenleme yapılamaz.</item>
/// </list>
/// Page management: rotate, delete, move and undo/redo with a bounded snapshot history.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Geri alma geçmişindeki en çok adım / maximum undo steps.</summary>
    public const int MaxHistorySteps = 50;

    /// <summary>Yalnızca geri alma için bekletilen dosyaların disk sınırı / disk budget for undo-only files.</summary>
    public const long MaxRetainedDeletedBytes = 1L << 30;

    private readonly List<DocumentSnapshot> _undo = [];
    private readonly List<DocumentSnapshot> _redo = [];
    private readonly HashSet<PageItemViewModel> _knownPages = [];
    private bool _suspendPageEvents;

    /// <summary>Yalnızca testler: düzenlemeyi uygularken hata oluşturur / tests only: fail while applying an edit.</summary>
    internal Action? EditFailureInjection { get; set; }

    /// <summary>Önizlenen sayfanın döndürmesi (derece) / rotation of the previewed page.</summary>
    public double PreviewRotation => CurrentPage?.Rotation ?? 0;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>Geri alma geçmişindeki adım sayısı / undo steps available.</summary>
    public int UndoDepth => _undo.Count;

    /// <summary>Yalnızca geri alma için bekleyen (belgede olmayan) sayfa sayısı / pages kept only for undo.</summary>
    public int RetainedPageCount => _knownPages.Count - Pages.Count;

    /// <summary>
    /// İşlemin uygulanacağı sayfalar: seçim varsa seçili sayfalar (belge sırasıyla), yoksa önizlenen sayfa.
    /// Targets: the selection in document order, otherwise the previewed page.
    /// </summary>
    public IReadOnlyList<PageItemViewModel> EditTargets => SelectedPages.Count > 0
        ? Pages.Where(SelectedPages.Contains).ToList()
        : CurrentPage is { } page ? [page] : [];

    private bool CanEditPages => CanUseWorkspaceWithPages && !IsScanInProgress && !IsBusy;

    private bool CanEditTargets => CanEditPages && (SelectedPages.Count > 0 || CurrentPage is not null);

    // ---------------------------------------------------------------- Komutlar / commands

    /// <summary>Ctrl+R — Sağa 90° döndür / rotate 90° clockwise.</summary>
    [RelayCommand(CanExecute = nameof(CanEditTargets))]
    private void RotateRight() => RotatePages(EditTargets, 1);

    /// <summary>Ctrl+L — Sola 90° döndür / rotate 90° counter-clockwise.</summary>
    [RelayCommand(CanExecute = nameof(CanEditTargets))]
    private void RotateLeft() => RotatePages(EditTargets, -1);

    /// <summary>180° döndür / rotate 180°.</summary>
    [RelayCommand(CanExecute = nameof(CanEditTargets))]
    private void Rotate180() => RotatePages(EditTargets, 2);

    /// <summary>Delete — Seçili sayfaları (yoksa önizlenen sayfayı) sil / delete the targets.</summary>
    [RelayCommand(CanExecute = nameof(CanEditTargets))]
    private void DeletePages() => DeletePages(EditTargets);

    /// <summary>Ctrl+A — Tüm sayfaları seç / select all pages.</summary>
    [RelayCommand(CanExecute = nameof(CanUseWorkspaceWithPages))]
    private void SelectAll()
    {
        foreach (var page in Pages)
        {
            if (!SelectedPages.Contains(page))
            {
                SelectedPages.Add(page);
            }
        }

        CurrentPage ??= Pages.FirstOrDefault();
    }

    [RelayCommand(CanExecute = nameof(CanEditTargets))]
    private void MoveToStart()
    {
        var targets = EditTargets;
        var rest = Pages.Except(targets).ToList();
        if (rest.Count > 0)
        {
            MovePages(targets, rest[0], after: false);
        }
    }

    private bool CanReverseAll => CanEditPages && Pages.Count > 1;
    private bool CanReverseSelection => CanEditPages && SelectedPages.Count > 1;

    [RelayCommand(CanExecute = nameof(CanReverseAll))]
    private void ReverseAll() => ReversePages(Pages.ToArray());

    [RelayCommand(CanExecute = nameof(CanReverseSelection))]
    private void ReverseSelection() => ReversePages(SelectedPages.ToArray());

    // Reverse only the target slots, retaining group sizes and unselected positions.
    public bool ReversePages(IReadOnlyList<PageItemViewModel> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        if (!CanEditPages)
        {
            return false;
        }

        var targets = pages.ToHashSet();
        var ordered = Pages.Where(targets.Contains).ToArray();
        if (ordered.Length < 2)
        {
            return false;
        }

        var index = ordered.Length - 1;
        var slices = Capture().Slices.Select(slice => new GroupSlice(slice.Group,
            slice.Pages.Select(page => targets.Contains(page) ? ordered[index--] : page).ToArray())).ToArray();
        return Commit(slices, rotate: null, focus: CurrentPage, keepSelection: true);
    }

    [RelayCommand(CanExecute = nameof(CanEditTargets))]
    private void MoveToEnd()
    {
        var targets = EditTargets;
        var rest = Pages.Except(targets).ToList();
        if (rest.Count > 0)
        {
            MovePages(targets, rest[^1], after: true);
        }
    }

    /// <summary>Bir öne taşı: hedeflerin önündeki ilk sayfanın önüne / move one position towards the start.</summary>
    [RelayCommand(CanExecute = nameof(CanEditTargets))]
    private void MoveBackward()
    {
        var targets = EditTargets;
        var first = Pages.IndexOf(targets[0]);
        var before = Pages.Take(first).LastOrDefault(p => !targets.Contains(p));
        if (before is not null)
        {
            MovePages(targets, before, after: false);
        }
    }

    /// <summary>Bir geriye taşı / move one position towards the end.</summary>
    [RelayCommand(CanExecute = nameof(CanEditTargets))]
    private void MoveForward()
    {
        var targets = EditTargets;
        var last = Pages.IndexOf(targets[^1]);
        var after = Pages.Skip(last + 1).FirstOrDefault(p => !targets.Contains(p));
        if (after is not null)
        {
            MovePages(targets, after, after: true);
        }
    }

    /// <summary>
    /// Ayraç: hedeflerin sonuncusundan sonra belge bölme noktası ekler/kaldırır (sayfa eklenmez, PDF'e girmez). Geri
    /// alınabilir. Separator toggle after the last target; never a page; undoable.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanToggleSeparator))]
    private void ToggleSeparator()
    {
        if (EditTargets is not [.., var target])
        {
            return;
        }

        Commit(Capture().Slices, rotate: () => target.HasSeparatorAfter = !target.HasSeparatorAfter, focus: CurrentPage,
            keepSelection: true);
        OnPropertyChanged(nameof(HasSeparators));
        SplitPdfCommand.NotifyCanExecuteChanged();
    }

    // Düzenleme sırasında hedef listesi geçici olarak boş olabilir / targets may be briefly empty while editing
    private bool CanToggleSeparator => IsPdfExportAvailable && CanEditTargets && EditTargets is [.., var last]
                                       && !ReferenceEquals(last, Pages.LastOrDefault());

    /// <summary>Belgede ayraç var mı? / are there separators?</summary>
    public bool HasSeparators => Pages.Take(Math.Max(0, Pages.Count - 1)).Any(p => p.HasSeparatorAfter);

    /// <summary>Ctrl+Z — Geri al / undo.</summary>
    [RelayCommand(CanExecute = nameof(CanUndoNow))]
    private void Undo() => StepHistory(_undo, _redo);

    /// <summary>Ctrl+Y — Yinele / redo.</summary>
    [RelayCommand(CanExecute = nameof(CanRedoNow))]
    private void Redo() => StepHistory(_redo, _undo);

    private bool CanUndoNow => CanUseWorkspaceShortcuts && !IsScanInProgress && !IsBusy && CanUndo;

    private bool CanRedoNow => CanUseWorkspaceShortcuts && !IsScanInProgress && !IsBusy && CanRedo;

    // ---------------------------------------------------------------- İşlemler / operations

    /// <summary>Sayfaları saat yönünde çeyrek tur döndürür / rotates pages by clockwise quarter turns.</summary>
    public bool RotatePages(IReadOnlyList<PageItemViewModel> pages, int quarterTurns)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var targets = pages.Where(Pages.Contains).Distinct().ToList();
        if (targets.Count == 0 || quarterTurns % 4 == 0 || !CanEditPages)
        {
            return false;
        }

        return Commit(Capture().Slices, rotate: () =>
        {
            foreach (var page in targets)
            {
                page.Rotate(quarterTurns);
            }
        }, focus: CurrentPage, keepSelection: true);
    }

    /// <summary>
    /// Sayfaları belgeden çıkarır. Dosyalar geri alınabildikleri sürece diskte kalır.
    /// Removes pages; their files stay on disk while the deletion can be undone.
    /// </summary>
    public bool DeletePages(IReadOnlyList<PageItemViewModel> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var targets = pages.Where(Pages.Contains).ToHashSet();
        if (targets.Count == 0 || !CanEditPages)
        {
            return false;
        }

        var firstIndex = Pages.Select((p, i) => (p, i)).First(x => targets.Contains(x.p)).i;
        var slices = Capture().Slices
            .Select(s => new GroupSlice(s.Group, s.Pages.Where(p => !targets.Contains(p)).ToArray()))
            .ToArray();
        var remaining = slices.SelectMany(s => s.Pages).ToList();
        var focus = remaining.Count == 0 ? null : remaining[Math.Min(firstIndex, remaining.Count - 1)];
        if (!Commit(slices, rotate: null, focus, keepSelection: false))
        {
            return false;
        }

        var loc = Localizer.Instance;
        SetScanMessage(loc.Format("Edit_Deleted_Format", targets.Count), loc["Edit_UndoHint"], isError: false);
        return true;
    }

    /// <summary>
    /// Sayfaları hedef sayfanın önüne/arkasına taşır; taşınan sayfalar hedefin grubuna katılır, kendi aralarındaki
    /// sıra korunur. Moves pages before/after the target; they join the target's group and keep their order.
    /// </summary>
    public bool MovePages(IReadOnlyList<PageItemViewModel> pages, PageItemViewModel target, bool after)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(target);
        var moving = Pages.Where(pages.Contains).ToList(); // belge sırası / document order
        if (moving.Count == 0 || moving.Contains(target) || !Pages.Contains(target) || !CanEditPages)
        {
            return false;
        }

        var group = target.Group;
        var slices = new List<GroupSlice>();
        foreach (var slice in Capture().Slices)
        {
            var list = slice.Pages.Where(p => !moving.Contains(p)).ToList();
            if (ReferenceEquals(slice.Group, group))
            {
                var index = list.IndexOf(target) + (after ? 1 : 0);
                list.InsertRange(index, moving);
            }

            slices.Add(new GroupSlice(slice.Group, [.. list]));
        }

        var current = Capture().Slices;
        if (slices.Count == current.Length
            && slices.Zip(current).All(x => ReferenceEquals(x.First.Group, x.Second.Group)
                                            && x.First.Pages.SequenceEqual(x.Second.Pages)))
        {
            return false; // sıra değişmedi / nothing changed
        }

        return Commit([.. slices], rotate: null, focus: CurrentPage, keepSelection: true);
    }

    // ---------------------------------------------------------------- Sürükle-bırak / drag and drop

    private PageItemViewModel? _dropTarget;

    /// <summary>Sürüklenen sayfaların bırakılacağı yeri gösterir (null: gizle) / shows the drop marker.</summary>
    public void ShowDropTarget(PageItemViewModel? page, bool after)
    {
        if (_dropTarget is { } old && (!ReferenceEquals(old, page)))
        {
            old.IsDropBefore = false;
            old.IsDropAfter = false;
        }

        _dropTarget = page;
        if (page is not null)
        {
            page.IsDropBefore = !after;
            page.IsDropAfter = after;
        }
    }

    /// <summary>
    /// Sürüklenen sayfa seçiliyse tüm seçim, değilse yalnızca o sayfa taşınır.
    /// Dragging a selected page moves the whole selection; otherwise just that page.
    /// </summary>
    public bool DropPages(PageItemViewModel dragged, PageItemViewModel target, bool after)
    {
        ArgumentNullException.ThrowIfNull(dragged);
        ShowDropTarget(null, after: false);
        IReadOnlyList<PageItemViewModel> moving = dragged.IsSelected ? Pages.Where(SelectedPages.Contains).ToList() : [dragged];
        return MovePages(moving, target, after);
    }

    /// <summary>
    /// Sağ tık: sayfa seçimin dışındaysa önce o sayfa açılır; seçimin içindeyse seçim korunur.
    /// Right-click on a page outside the selection opens it first; inside the selection keeps it.
    /// </summary>
    public void PrepareContextMenu(PageItemViewModel page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (!page.IsSelected)
        {
            ActivatePage(page, toggle: false, extend: false);
        }
    }

    // ---------------------------------------------------------------- Uygulama / applying

    private bool Commit(GroupSlice[] slices, Action? rotate, PageItemViewModel? focus, bool keepSelection)
    {
        var before = Capture();
        var selection = keepSelection ? SelectedPages.ToList() : [];
        try
        {
            ApplyArrangement(slices);
            rotate?.Invoke();
            EditFailureInjection?.Invoke();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException)
        {
            // Yarım kalan değişiklik geri alınır; belge önceki haliyle kalır / roll back, the document stays intact
            Restore(before);
            var loc = Localizer.Instance;
            SetScanMessage(loc["Edit_Failed"], loc["Edit_Failed_Body"], isError: true);
            return false;
        }

        _undo.Add(before);
        if (_undo.Count > MaxHistorySteps)
        {
            _undo.RemoveAt(0);
        }

        _redo.Clear();
        AfterEdit(focus, selection);
        return true;
    }

    // Acquisition is not an undoable edit. Earlier auto-correction snapshots must also
    // contain every subsequently acquired raw page in this scan, or undo could remove it.
    private void AppendAcquiredPageToHistory(ScanGroupViewModel group, PageItemViewModel page)
    {
        for (var i = 0; i < _undo.Count; i++)
        {
            var snapshot = _undo[i];
            var slices = snapshot.Slices.Select(s => ReferenceEquals(s.Group, group)
                ? s with { Pages = [.. s.Pages, page] } : s).ToArray();
            if (!slices.Any(s => ReferenceEquals(s.Group, group)))
            {
                slices = [.. slices, new GroupSlice(group, [page])];
            }

            var states = new Dictionary<PageItemViewModel, PageState>(snapshot.States)
            {
                [page] = new PageState(page.Rotation, page.HasSeparatorAfter),
            };
            _undo[i] = new DocumentSnapshot(slices, states);
        }
    }

    /// <summary>
    /// P018A-R2: az önce uygulanan adımı SESSİZCE geri alır — yinelemeye (redo) eklenmez. Yalnızca o adımın kalıcı
    /// kaydı (günlük/kurtarma) başarısız olduğunda çağrılır: çökme güvenliği için ham sayfaya güvenle dönülür ve
    /// üretilen düzeltme dosyası serbest bırakılır (hâlâ başka bilinen bir sayfaca kullanılmıyorsa silinir).
    /// Asla kaydedilmemiş bir duruma "yinele" ile geri dönülebilmesi istenmez.
    /// Silently undoes the step just applied — never pushed to redo. Called only when that step's durable record
    /// (journal/recovery) failed to commit: falls back to the raw page for crash safety and frees the produced
    /// correction file (deleted unless another known page still needs it). A state that was never durably recorded
    /// must never be reachable again through "redo".
    /// </summary>
    private void RevertLastUnjournaledStep()
    {
        if (_undo.Count == 0)
        {
            return;
        }

        var snapshot = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        Restore(snapshot);
        PurgeHistoryPages();
        NotifyHistory();
    }

    private void StepHistory(List<DocumentSnapshot> from, List<DocumentSnapshot> to)
    {
        if (from.Count == 0)
        {
            return;
        }

        var snapshot = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(Capture());
        Restore(snapshot);
        DismissScanMessage();
        var focus = CurrentPage is { } page && Pages.Contains(page) ? page : Pages.FirstOrDefault();
        AfterEdit(focus, SelectedPages.Where(Pages.Contains).ToList());
    }

    private void AfterEdit(PageItemViewModel? focus, List<PageItemViewModel> selection)
    {
        SelectedPages.Clear();
        foreach (var page in selection.Where(Pages.Contains))
        {
            SelectedPages.Add(page);
        }

        if (focus is null || !Pages.Contains(focus))
        {
            focus = Pages.FirstOrDefault();
        }

        if (!ReferenceEquals(CurrentPage, focus))
        {
            CurrentPage = focus;
        }
        else
        {
            // Döndürme önizleme boyutunu değiştirir / rotation changes the preview size
            RecalculateZoom();
            OnPropertyChanged(nameof(DisplayWidth));
            OnPropertyChanged(nameof(DisplayHeight));
        }

        if (Pages.Count > 0)
        {
            _document.MarkChanged(Pages.Count);
        }

        RebuildShelfRows();
        if (Pages.Count == 0)
        {
            IsGridVisible = false;
        }

        PurgeHistoryPages();
        OnPropertyChanged(nameof(PreviewRotation));
        OnPropertyChanged(nameof(HasSeparators));
        NotifyDocumentText();
        NotifyHistory();
    }

    private void NotifyHistory()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(UndoDepth));
        RefreshCommandStates();
    }

    /// <summary>Belgeyi verilen düzene getirir (tek seferde) / brings the document to the given arrangement.</summary>
    private void ApplyArrangement(GroupSlice[] slices)
    {
        _suspendPageEvents = true;
        try
        {
            var kept = slices.Where(s => s.Pages.Length > 0).ToList();
            Groups.Clear();
            Pages.Clear();
            foreach (var slice in kept)
            {
                slice.Group.Pages.Clear();
                foreach (var page in slice.Pages)
                {
                    page.Group = slice.Group;
                    slice.Group.Pages.Add(page);
                    Pages.Add(page);
                }

                Groups.Add(slice.Group);
                slice.Group.RefreshText();
            }
        }
        finally
        {
            _suspendPageEvents = false;
            OnPagesChanged(this, null);
        }

        if (Pages.Count == 0)
        {
            CurrentPage = null;
            SelectedPages.Clear();
        }
    }

    private void Restore(DocumentSnapshot snapshot)
    {
        ApplyArrangement(snapshot.Slices);
        foreach (var (page, state) in snapshot.States)
        {
            page.Rotation = state.Rotation;
            page.HasSeparatorAfter = state.Separator;
        }

        _ = ReloadThumbnailsAsync(Pages.Where(p => p.Thumbnail is null).ToList());
        RebuildShelfRows();
    }

    private DocumentSnapshot Capture() => new(
        Groups.Select(g => new GroupSlice(g, [.. g.Pages])).ToArray(),
        Pages.ToDictionary(p => p, p => new PageState(p.Rotation, p.HasSeparatorAfter)));

    /// <summary>
    /// Ne belgede ne geçmişte kalan sayfaları siler; geçmişte bekleyenlerin küçük resmini bırakır ve disk sınırını
    /// aşan en eski adımları düşürür. Deletes pages no longer reachable; enforces the history disk budget.
    /// </summary>
    private void PurgeHistoryPages()
    {
        var inDocument = Pages.ToHashSet();
        while (true)
        {
            var retained = _undo.Concat(_redo).SelectMany(s => s.Slices).SelectMany(s => s.Pages)
                .Where(p => !inDocument.Contains(p)).ToHashSet();
            var bytes = retained.Where(p => !p.IsDemo).Sum(p => p.FileBytes);
            if (bytes <= MaxRetainedDeletedBytes || _undo.Count + _redo.Count == 0)
            {
                foreach (var page in retained)
                {
                    page.ReleaseThumbnail();
                }

                break;
            }

            // En eski adım düşer / drop the oldest step
            if (_undo.Count > 0)
            {
                _undo.RemoveAt(0);
            }
            else
            {
                _redo.RemoveAt(0);
            }
        }

        var reachable = _undo.Concat(_redo).SelectMany(s => s.Slices).SelectMany(s => s.Pages).ToHashSet();
        reachable.UnionWith(inDocument);

        // Düşürülen adımlardaki sayfaların dosyaları (görüntü ve özgün başvuru) silinir — AMA hâlâ kalan (reachable)
        // bir sayfa aynı dosyayı kullanıyorsa (ör. aynı özgüne başvuran birden çok düzenleme adımı) silinmez.
        // Files of the dropped steps are deleted — UNLESS a still-reachable page needs the same file (e.g. more
        // than one edit step pointing at the same shared original).
        var keep = ReferencedPaths(reachable);
        foreach (var page in _knownPages.Where(p => !reachable.Contains(p)).ToList())
        {
            _knownPages.Remove(page);
            page.Dispose();
            DeletePageFiles(page, keep);
        }
    }

    /// <summary>
    /// Sayfanın oturumdaki dosyalarını siler (demo sayfalar hariç): görüntü, vektör ve özgün başvuru. <paramref name="keep"/>
    /// verilmişse, o kümedeki bir yol başka bilinen bir sayfa tarafından hâlâ kullanıldığı için SİLİNMEZ.
    /// Deletes a page's session files (image, vector, original reference), skipping demo pages. Paths present in
    /// <paramref name="keep"/> are left alone because another known page still needs them.
    /// </summary>
    private void DeletePageFiles(PageItemViewModel page, HashSet<string>? keep = null)
    {
        if (page.IsDemo)
        {
            return;
        }

        void Delete(string? path)
        {
            if (path is not null && keep?.Contains(path) != true)
            {
                _deletePageFile?.Invoke(path);
            }
        }

        Delete(page.ImagePath);
        Delete(page.VectorPdfPath);
        Delete(page.OriginalImagePath);
    }

    /// <summary>
    /// Geri alma geçmişini kapatır (yeni tarama, belge kapatma); yalnızca geçmişte bekleyen sayfa dosyaları silinir.
    /// Closes the undo history; files kept only for undo are deleted.
    /// </summary>
    internal void ClearHistory()
    {
        if (_undo.Count + _redo.Count == 0)
        {
            return;
        }

        _undo.Clear();
        _redo.Clear();
        PurgeHistoryPages();
        NotifyHistory();
    }

    private static async Task ReloadThumbnailsAsync(IReadOnlyList<PageItemViewModel> pages)
    {
        foreach (var page in pages)
        {
            var path = page.ImagePath;
            var thumb = await Task.Run(() => TryDecodeThumbnail(path)).ConfigureAwait(true);
            if (page.Thumbnail is null)
            {
                page.Thumbnail = thumb;
            }
            else
            {
                thumb?.Dispose();
            }
        }
    }

    private sealed record GroupSlice(ScanGroupViewModel Group, PageItemViewModel[] Pages);

    private sealed record PageState(int Rotation, bool Separator);

    private sealed record DocumentSnapshot(GroupSlice[] Slices, Dictionary<PageItemViewModel, PageState> States);
}
