using BilgeScan.App.Localization;
using BilgeScan.Core.Documents;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// P005 görüntü iyileştirme: parlaklık/kontrast, gri/siyah-beyaz, eğrilik düzeltme, kırpma ve boş sayfa bulma.
/// <list type="bullet">
/// <item>Seçili sayfalara veya tüm belgeye uygulanır; sonuç YENİ bir sayfa dosyasıdır, eski sayfa geri alma geçmişinde
/// kalır (Ctrl+Z ile geri gelir). Kullanıcının özgün dosyasına hiçbir zaman dokunulmaz (içe aktarma oturuma kopyalar).</item>
/// <item>Bir sayfa başarısız olursa hiçbir sayfa değişmez; üretilen dosyalar silinir. İptal de aynı şekilde güvenlidir.</item>
/// <item>İçe aktarılmış vektör PDF sayfaları atlanır (vektör korunur). Çeyrek tur döndürülmüş sayfalarda eğrilik atlanır.</item>
/// <item>Boş sayfalar otomatik silinmez: bulunur, listelenir, kullanıcı onaylarsa (geri alınabilir) silinir.</item>
/// </list>
/// Image enhancement (non-destructive, undoable) and blank-page detection with confirmation.
/// </summary>
public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isEnhanceDialogOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isBlankConfirmOpen;

    [ObservableProperty]
    private double _enhanceBrightness;

    [ObservableProperty]
    private double _enhanceContrast;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEnhanceKeep), nameof(IsEnhanceGray), nameof(IsEnhanceBw))]
    private EnhanceColorMode _enhanceMode;

    [ObservableProperty]
    private bool _enhanceDeskew;

    [ObservableProperty]
    private bool _enhanceAutoCrop;

    [ObservableProperty]
    private double _enhanceCropPercent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EnhanceScopeText))]
    private bool _enhanceWholeDocument;

    [ObservableProperty]
    private string? _blankBodyText;

    private List<PageItemViewModel> _blankPages = [];

    public bool IsEnhanceAvailable => _documents?.Enhancer is not null;

    public bool IsEnhanceKeep => EnhanceMode == EnhanceColorMode.Keep;

    public bool IsEnhanceGray => EnhanceMode == EnhanceColorMode.Grayscale;

    public bool IsEnhanceBw => EnhanceMode == EnhanceColorMode.BlackWhite;

    /// <summary>Hedef sayfalar: seçimde seçili, yoksa önizlenen sayfa; "tüm belge" işaretliyse hepsi.</summary>
    private IReadOnlyList<PageItemViewModel> EnhanceTargets => EnhanceWholeDocument ? Pages.ToList() : EditTargets;

    public string EnhanceScopeText => Localizer.Instance.Format(
        EnhanceWholeDocument ? "Enhance_Scope_All" : "Enhance_Scope_Selected", EnhanceTargets.Count);

    /// <summary>Seçili/önizlenen sayfa sayısı; "yalnızca bunlar" seçeneği ancak 1+ ise anlamlı / any current targets?</summary>
    public bool HasEditTargets => EditTargets.Count > 0;

    private bool CanEnhance => IsEnhanceAvailable && CanEditPages && !IsAnyDialogOpen;

    [RelayCommand(CanExecute = nameof(CanEnhance))]
    private void OpenEnhance()
    {
        EnhanceWholeDocument = EditTargets.Count == 0;
        OnPropertyChanged(nameof(EnhanceScopeText));
        OnPropertyChanged(nameof(HasEditTargets));
        IsEnhanceDialogOpen = true;
    }

    [RelayCommand]
    private void CancelEnhance() => IsEnhanceDialogOpen = false;

    [RelayCommand]
    private void ResetEnhance()
    {
        EnhanceBrightness = 0;
        EnhanceContrast = 0;
        EnhanceMode = EnhanceColorMode.Keep;
        EnhanceDeskew = false;
        EnhanceAutoCrop = false;
        EnhanceCropPercent = 0;
    }

    [RelayCommand]
    private void SetEnhanceMode(EnhanceColorMode mode) => EnhanceMode = mode;

    private EnhanceOptions CurrentEnhanceOptions => new EnhanceOptions(
        (int)Math.Round(EnhanceBrightness), (int)Math.Round(EnhanceContrast), EnhanceMode, EnhanceDeskew,
        EnhanceAutoCrop, (int)Math.Round(EnhanceCropPercent)).Normalize();

    public bool CanApplyEnhance => !CurrentEnhanceOptions.IsNoOp && EnhanceTargets.Count > 0;

    partial void OnEnhanceBrightnessChanged(double value) => EnhanceInputsChanged();

    partial void OnEnhanceContrastChanged(double value) => EnhanceInputsChanged();

    partial void OnEnhanceModeChanged(EnhanceColorMode value) => EnhanceInputsChanged();

    partial void OnEnhanceDeskewChanged(bool value) => EnhanceInputsChanged();

    partial void OnEnhanceAutoCropChanged(bool value) => EnhanceInputsChanged();

    partial void OnEnhanceCropPercentChanged(double value) => EnhanceInputsChanged();

    partial void OnEnhanceWholeDocumentChanged(bool value) => EnhanceInputsChanged();

    private void EnhanceInputsChanged()
    {
        OnPropertyChanged(nameof(CanApplyEnhance));
        ApplyEnhanceCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Seçenekleri uygular: önce tüm sayfalar işlenir, sonra tek adımda (geri alınabilir) belgeye yerleştirilir.
    /// Hata veya iptalde belge olduğu gibi kalır ve üretilen dosyalar silinir.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApplyEnhance))]
    private async Task ApplyEnhance()
    {
        var enhancer = _documents!.Enhancer!;
        var loc = Localizer.Instance;
        var options = CurrentEnhanceOptions;
        var targets = EnhanceTargets.ToList();
        IsEnhanceDialogOpen = false;
        var eligible = targets.Where(p => p.VectorPdfPath is null).ToList();
        var skippedVector = targets.Count - eligible.Count;
        if (eligible.Count == 0)
        {
            SetScanMessage(loc["Enhance_NothingTitle"], loc["Enhance_VectorOnly"], isError: true);
            return;
        }

        var produced = new List<(PageItemViewModel Old, EnhancedImage Image)>();
        var skewSkipped = 0;
        var error = await RunBusyAsync(loc["Busy_Enhancing"], async (progress, ct) =>
        {
            try
            {
                for (var i = 0; i < eligible.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var page = eligible[i];
                    var pageOptions = options;
                    if (options.Deskew && page.IsQuarterTurned)
                    {
                        pageOptions = options with { Deskew = false };
                        skewSkipped++;
                    }

                    if (pageOptions.IsNoOp)
                    {
                        progress.Report(new TransferProgress(i + 1, eligible.Count));
                        continue;
                    }

                    var image = await enhancer.EnhanceAsync(page.ImagePath, page.Dpi, pageOptions, ct).ConfigureAwait(false);
                    produced.Add((page, image));
                    progress.Report(new TransferProgress(i + 1, eligible.Count));
                }
            }
            catch (EnhanceFailedException)
            {
                throw new ExportFailedException(ExportErrorKind.Unknown, null);
            }
        }).ConfigureAwait(true);

        if (error is not null)
        {
            DiscardProduced(produced);
            if (error == ExportErrorKind.Cancelled)
            {
                SetScanMessage(loc["Enhance_Cancelled"], loc["Enhance_Kept"], isError: false);
            }
            else
            {
                SetScanMessage(loc["Enhance_Failed"], loc["Enhance_FailedBody"], isError: true);
            }

            return;
        }

        if (produced.Count == 0 || ReplacePages(produced) is null)
        {
            DiscardProduced(produced);
            return;
        }

        var body = loc["Edit_UndoHint"];
        if (skippedVector > 0)
        {
            body += " " + loc.Format("Enhance_SkippedVector", skippedVector);
        }

        if (skewSkipped > 0)
        {
            body += " " + loc.Format("Enhance_SkippedSkew", skewSkipped);
        }

        var deskewed = produced.Count(p => p.Image.DeskewDegrees != 0);
        if (options.Deskew && deskewed == 0)
        {
            body += " " + loc["Enhance_NoSkew"];
        }

        SetScanMessage(loc.Format("Enhance_Done_Format", produced.Count), body, isError: false);
    }

    private void DiscardProduced(List<(PageItemViewModel Old, EnhancedImage Image)> produced)
    {
        foreach (var (_, image) in produced)
        {
            _deletePageFile?.Invoke(image.Path);
        }

        produced.Clear();
    }

    /// <summary>
    /// Eski sayfaları yenileriyle (aynı yer, grup ve döndürme) tek geri alınabilir adımda değiştirir. Başarıyla
    /// değiştirilen her sayfa için eski→yeni eşlemeyi döndürür (çağıran belirli bir sayfanın karşılığını odak/seçim
    /// gibi dolaylı göstergelere güvenmeden doğrudan bulabilir); başarısızlıkta null.
    /// <paramref name="trackOriginal"/> true ise (yalnızca P018A otomatik düzeltmesinden çağrılır) eski sayfanın
    /// (veya zaten varsa onun kendi özgününün) kalıcı başvurusu yeni sayfaya taşınır — elle Düzenle/İyileştir
    /// akışları bunu istemez ama var olan bir özgün başvurusunu her zaman ileri taşır.
    /// Replaces old pages with new ones in one undoable step and returns the old→new map on success (so callers
    /// never need to infer the result page from focus/current-page); null on failure. <paramref name="trackOriginal"/>
    /// is set only by the P018A automatic correction path; manual Editor/Enhance replacements never start tracking
    /// but always carry an existing original reference forward.
    /// </summary>
    private Dictionary<PageItemViewModel, PageItemViewModel>? ReplacePages(
        List<(PageItemViewModel Old, EnhancedImage Image)> produced, int extraQuarterTurns = 0, bool trackOriginal = false)
    {
        var map = new Dictionary<PageItemViewModel, PageItemViewModel>();
        foreach (var (old, image) in produced)
        {
            var thumb = TryDecodeThumbnail(image.Path);
            var hadOriginal = old.OriginalImagePath is not null;
            map[old] = new PageItemViewModel(image.Path, image.Width, image.Height, thumb, isDemo: false)
            {
                Dpi = old.Dpi,
                Rotation = (((old.Rotation / 90) + extraQuarterTurns) % 4 + 4) % 4 * 90,
                HasSeparatorAfter = old.HasSeparatorAfter,
                OriginalImagePath = hadOriginal ? old.OriginalImagePath : trackOriginal ? old.ImagePath : null,
                OriginalPixelWidth = hadOriginal ? old.OriginalPixelWidth : trackOriginal ? old.PixelWidth : 0,
                OriginalPixelHeight = hadOriginal ? old.OriginalPixelHeight : trackOriginal ? old.PixelHeight : 0,
                OriginalDpi = hadOriginal ? old.OriginalDpi : trackOriginal ? old.Dpi : 0,

                // Aday işareti bilgi amaçlıdır (hiçbir şeyi silmez/dışlamaz); sonraki bir düzenleme bu işareti
                // kaybetmemeli, yoksa kullanıcı daha önce bulunmuş bir adayı bir daha göremez / the informational
                // marker must survive a further edit, or the user could silently lose a previously found candidate.
                IsBlankCandidate = old.IsBlankCandidate,
            };
        }

        return CommitPageReplacement(map);
    }

    /// <summary>
    /// Verilen eski→yeni sayfa eşlemesini tek geri alınabilir adımda belgeye uygular. Başarısızlıkta üretilen yeni
    /// sayfalar geri alınır; bir dosya (görüntü VEYA özgün başvuru) hâlâ başka bilinen bir sayfa tarafından
    /// kullanılıyorsa SİLİNMEZ (paylaşılan özgün dosyanın kazara yok edilmesini önler).
    /// Applies an old→new page map in one undoable step. On failure the new pages are rolled back; a file (image
    /// OR original reference) still needed by another known page is never deleted — this is what keeps a shared
    /// original file alive across undo/redo and further edits.
    /// </summary>
    private Dictionary<PageItemViewModel, PageItemViewModel>? CommitPageReplacement(
        Dictionary<PageItemViewModel, PageItemViewModel> map)
    {
        if (map.Count == 0)
        {
            return map;
        }

        var slices = Capture().Slices
            .Select(s => new GroupSlice(s.Group, s.Pages.Select(p => map.GetValueOrDefault(p, p)).ToArray()))
            .ToArray();
        foreach (var page in map.Values)
        {
            _knownPages.Add(page);
        }

        var focus = CurrentPage is { } current ? map.GetValueOrDefault(current, current) : null;
        var selection = SelectedPages.Select(p => map.GetValueOrDefault(p, p)).ToList();
        if (!Commit(slices, rotate: null, focus, keepSelection: false))
        {
            var rolledBack = map.Values.ToHashSet();
            var keep = ReferencedPaths(_knownPages.Where(p => !rolledBack.Contains(p)));
            foreach (var page in map.Values)
            {
                _knownPages.Remove(page);
                page.Dispose();
                DeletePageFiles(page, keep);
            }

            return null;
        }

        SelectedPages.Clear();
        foreach (var page in selection.Where(Pages.Contains))
        {
            SelectedPages.Add(page);
        }

        return map;
    }

    // ---------------------------------------------------------------- Özgünü geri yükle / restore original

    private bool CanRestoreOriginal => CanEditTargets && EditTargets.Any(p => p.HasOriginal);

    /// <summary>
    /// P018A-R1: otomatik eğrilik/kırpma düzeltmesi uygulanmış hedef sayfaları ham (özgün) görüntülerine geri
    /// döndürür; normal geri alınabilir düzenleme adımıdır (Ctrl+Z ile bu işlem de geri alınabilir). Özgün başvurusu
    /// olmayan hedefler dokunulmadan bırakılır.
    /// Restores targets that went through automatic deskew/crop back to their raw capture; an ordinary undoable
    /// edit step. Targets without an original reference are left untouched.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRestoreOriginal))]
    private void RestoreOriginalPage()
    {
        var targets = EditTargets.Where(p => p.HasOriginal).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        var map = new Dictionary<PageItemViewModel, PageItemViewModel>();
        foreach (var old in targets)
        {
            var thumb = TryDecodeThumbnail(old.OriginalImagePath!);
            map[old] = new PageItemViewModel(old.OriginalImagePath!, old.OriginalPixelWidth, old.OriginalPixelHeight,
                thumb, isDemo: false)
            {
                Dpi = old.OriginalDpi > 0 ? old.OriginalDpi : old.Dpi,
                Rotation = old.Rotation,
                HasSeparatorAfter = old.HasSeparatorAfter,
                IsBlankCandidate = old.IsBlankCandidate,
            };
        }

        if (CommitPageReplacement(map) is null)
        {
            return;
        }

        var loc = Localizer.Instance;
        SetScanMessage(loc.Format("Edit_RestoreOriginal_Done_Format", map.Count), loc["Edit_UndoHint"], isError: false);
    }

    /// <summary>Verilen sayfaların kullandığı tüm dosya yollarını (görüntü, vektör, özgün) toplar / referenced paths.</summary>
    private static HashSet<string> ReferencedPaths(IEnumerable<PageItemViewModel> pages)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in pages)
        {
            set.Add(page.ImagePath);
            if (page.VectorPdfPath is { } vector)
            {
                set.Add(vector);
            }

            if (page.OriginalImagePath is { } original)
            {
                set.Add(original);
            }
        }

        return set;
    }

    // ---------------------------------------------------------------- Boş sayfalar / blank pages

    [RelayCommand(CanExecute = nameof(CanEnhance))]
    private async Task FindBlankPages()
    {
        var enhancer = _documents!.Enhancer!;
        var loc = Localizer.Instance;
        var candidates = Pages.Where(p => p.VectorPdfPath is null).ToList();
        var found = new List<PageItemViewModel>();
        var error = await RunBusyAsync(loc["Busy_FindingBlank"], async (progress, ct) =>
        {
            for (var i = 0; i < candidates.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (await enhancer.IsBlankAsync(candidates[i].ImagePath, ct).ConfigureAwait(false))
                    {
                        found.Add(candidates[i]);
                    }
                }
                catch (EnhanceFailedException)
                {
                    // Okunamayan sayfa "boş" sayılmaz / an unreadable page is never treated as blank
                }

                progress.Report(new TransferProgress(i + 1, candidates.Count));
            }
        }).ConfigureAwait(true);

        if (error == ExportErrorKind.Cancelled)
        {
            SetScanMessage(loc["Blank_Cancelled"], null, isError: false);
            return;
        }

        if (error is not null)
        {
            SetScanMessage(loc["Enhance_Failed"], loc["Enhance_FailedBody"], isError: true);
            return;
        }

        if (found.Count == 0)
        {
            SetScanMessage(loc["Blank_NoneTitle"], loc["Blank_NoneBody"], isError: false);
            return;
        }

        _blankPages = found;
        var numbers = string.Join(", ", found.Select(p => Pages.IndexOf(p) + 1));
        BlankBodyText = loc.Format("Blank_Body_Format", found.Count, numbers);
        IsBlankConfirmOpen = true;
    }

    [RelayCommand]
    private void ConfirmBlankPages()
    {
        IsBlankConfirmOpen = false;
        var pages = _blankPages.Where(Pages.Contains).ToList();
        _blankPages = [];
        if (pages.Count > 0)
        {
            DeletePages(pages); // geri alınabilir / undoable
        }
    }

    [RelayCommand]
    private void CancelBlankPages()
    {
        IsBlankConfirmOpen = false;
        _blankPages = [];
    }

    /// <summary>Bulunan boş sayfaları seçer ama silmez (onay penceresinde "Seç") / selects instead of deleting.</summary>
    [RelayCommand]
    private void SelectBlankPages()
    {
        IsBlankConfirmOpen = false;
        SelectedPages.Clear();
        foreach (var page in _blankPages.Where(Pages.Contains))
        {
            SelectedPages.Add(page);
        }

        _blankPages = [];
    }
}
