using Avalonia.Media.Imaging;
using BilgeScan.App.Localization;
using BilgeScan.Core.Documents;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Büyük odak düzenleyici (P007B): tek bir sayfayı geniş alanda döndür, kırp, eğriliği düzelt, parlaklık/kontrast, gri/siyah-beyaz,
/// otomatik iyileştir; yakınlaştır, geri al/yinele, özgün ile karşılaştır, uygula/vazgeç. MEVCUT görüntü motorunu kullanır
/// (<see cref="IImageEnhancer"/>); fotoğraf düzenleyici değildir. Önizleme küçültülmüş kopyada hesaplanır; "Uygula" tam
/// çözünürlükte YENİ bir sayfa dosyası üretir ve belgeye tek bir geri alınabilir adımda yerleştirir (özgün dosyaya dokunulmaz).
/// Focus editor for one page using the existing image engine; preview on a reduced copy, apply writes a new page file in
/// one undoable step.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const int EditorPreviewMaxSide = 1600;
    private static readonly TimeSpan _editorDebounce = TimeSpan.FromMilliseconds(140);

    private sealed record EditorState(int Brightness, int Contrast, EnhanceColorMode Mode, bool Deskew, bool AutoCrop,
        CropBox? Box, int Turns, bool BackgroundCleanup, DocumentQuad? Perspective, PrivacyRegion[] Privacy, double RotationDegrees);

    private readonly List<EditorState> _editorHistory = [];
    private int _editorHistoryIndex = -1;
    private bool _editorRestoring;
    private Bitmap? _editorOriginal;
    private Bitmap? _editorEdited;
    private CancellationTokenSource? _editorRenderCts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen), nameof(IsEditorPrivacyOverlayVisible))]
    private bool _isEditorOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorTitle), nameof(IsEditorPixelToolsEnabled), nameof(IsEditorVectorNote), nameof(IsEditorRectangularGeometryEnabled), nameof(IsEditorRegularToolsEnabled), nameof(IsDocumentCornerOverlayVisible), nameof(IsEditorPrivacyOverlayVisible))]
    private PageItemViewModel? _editorPage;

    [ObservableProperty]
    private double _editorBrightness;

    [ObservableProperty]
    private double _editorContrast;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditorKeep), nameof(IsEditorGray), nameof(IsEditorBw))]
    private EnhanceColorMode _editorMode;

    [ObservableProperty]
    private bool _editorDeskew;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditorDeskewEnabled), nameof(CanApplyEditorPreview))]
    private double _editorFreeAngle;

    [ObservableProperty]
    private bool _editorAutoCrop;

    [ObservableProperty]
    private bool _editorBackgroundCleanup;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditorCrop))]
    private CropBox? _editorCropBox;

    [ObservableProperty]
    private bool _isEditorCropMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorQuarterTurned), nameof(IsEditorDeskewEnabled))]
    private int _editorTurns;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorZoomText))]
    private double _editorZoom = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorPreview), nameof(IsEditorOverlayVisible), nameof(IsDocumentCornerOverlayVisible), nameof(IsEditorPrivacyOverlayVisible))]
    private bool _editorShowOriginal;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplyEditorPreview), nameof(IsEditorPrivacyOverlayVisible))]
    private bool _isEditorRendering;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDocumentQuad), nameof(IsEditorRectangularGeometryEnabled), nameof(IsEditorDeskewEnabled), nameof(CanApplyEditorPreview))]
    private DocumentQuad? _editorDocumentQuad;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorPreview), nameof(IsEditorOverlayVisible), nameof(IsDocumentCornerOverlayVisible), nameof(IsEditorPrivacyOverlayVisible))]
    [NotifyPropertyChangedFor(nameof(CanApplyEditorPreview))]
    private bool _isEditingDocumentCorners;

    [ObservableProperty]
    private string? _documentDetectionMessage;

    public bool HasDocumentQuad => EditorDocumentQuad is not null;
    public bool CanApplyEditorPreview => !IsEditingDocumentCorners && (!HasDocumentQuad && !HasEditorPrivacy && EditorFreeAngle == 0 || (!IsEditorRendering && _editorEdited is not null && !EditorShowOriginal));
    public bool IsEditorRectangularGeometryEnabled => IsEditorPixelToolsEnabled && !HasDocumentQuad && !IsEditorPrivacySession;
    public bool IsDocumentCornerOverlayVisible => IsEditingDocumentCorners && !EditorShowOriginal && IsEditorPixelToolsEnabled;

    [RelayCommand]
    private async Task DetectEditorDocument()
    {
        if (IsEditorPrivacySession || !IsEditorOpen || !IsEditorPixelToolsEnabled || EditorPage is not { } page || _documents?.Enhancer is not { } enhancer)
            return;
        DocumentQuad? detected;
        try
        {
            detected = await enhancer.DetectDocumentAsync(page.ImagePath, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is EnhanceFailedException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            detected = null;
        }
        if (!IsEditorOpen || !ReferenceEquals(EditorPage, page)) return;

        _editorRestoring = true;
        EditorFreeAngle = 0;
        EditorDeskew = false;
        EditorAutoCrop = false;
        EditorCropBox = null;
        IsEditorCropMode = false;
        EditorDocumentQuad = detected is { IsValid: true } ? detected
            : new DocumentQuad(new(.05, .05), new(.95, .05), new(.95, .95), new(.05, .95));
        IsEditingDocumentCorners = true;
        DocumentDetectionMessage = Localizer.Instance[detected is { IsValid: true } ? "Editor_DocumentFound" : "Editor_DocumentManual"];
        _editorRestoring = false;
        CommitEditorHistory();
    }

    [RelayCommand]
    private async Task ToggleDocumentPreview()
    {
        if (!HasDocumentQuad) return;
        if (!IsEditingDocumentCorners)
        {
            IsEditingDocumentCorners = true;
            return;
        }
        IsEditorRendering = true;
        SwapEditedPreview(null);
        IsEditingDocumentCorners = false;
        await RefreshEditorPreviewAsync();
        if (IsEditorOpen && HasDocumentQuad && _editorEdited is null)
        {
            IsEditingDocumentCorners = true;
            DocumentDetectionMessage = Localizer.Instance["Editor_DocumentPreviewFailed"];
        }
    }

    [RelayCommand]
    private void ResetDocumentQuad()
    {
        EditorDocumentQuad = null;
        IsEditingDocumentCorners = false;
        DocumentDetectionMessage = null;
        CommitEditorHistory();
        _ = RefreshEditorPreviewAsync();
    }

    public bool IsEditorKeep => EditorMode == EnhanceColorMode.Keep;

    public bool IsEditorGray => EditorMode == EnhanceColorMode.Grayscale;

    public bool IsEditorBw => EditorMode == EnhanceColorMode.BlackWhite;

    public bool HasEditorCrop => EditorCropBox is not null;

    public bool CanEditorUndo => _editorHistoryIndex > 0;

    public bool CanEditorRedo => _editorHistoryIndex >= 0 && _editorHistoryIndex < _editorHistory.Count - 1;

    public string EditorTitle => EditorPage is null
        ? string.Empty
        : Localizer.Instance.Format("Editor_Title_Format", EditorPage.Number);

    public string EditorZoomText => EditorZoom.ToString("P0", Localizer.Instance.Culture);

    /// <summary>Vektör PDF sayfasında piksel araçları yoktur; yalnızca döndürme. / vector pages: rotation only.</summary>
    public bool IsEditorPixelToolsEnabled => EditorPage is { VectorPdfPath: null };

    public bool IsEditorVectorNote => EditorPage is { VectorPdfPath: not null };

    /// <summary>Sayfa (şu anki çeyrek tur dahil) yan duruyorsa eğrilik düzeltme uygulanmaz.</summary>
    public bool EditorQuarterTurned => EditorPage is { } p && (((p.Rotation / 90) + EditorTurns) % 2 != 0);

    public bool IsEditorDeskewEnabled => IsEditorRectangularGeometryEnabled && !EditorQuarterTurned && EditorFreeAngle == 0;

    public bool IsEditorOverlayVisible => IsEditorPixelToolsEnabled && !IsEditorPrivacySession && !EditorShowOriginal && !HasDocumentQuad && EditorPreview is not null;

    /// <summary>Gösterilen görüntü: karşılaştırmada özgün, aksi halde düzenlenmiş önizleme.</summary>
    public Bitmap? EditorPreview => EditorShowOriginal || IsEditingDocumentCorners ? _editorOriginal : _editorEdited ?? _editorOriginal;

    /// <summary>Çeyrek tur sonrası görüntü açısı (derece) / displayed rotation in degrees.</summary>
    public double EditorRotationAngle => EditorPage is null ? 0 : ((EditorPage.Rotation / 90) + EditorTurns) % 4 * 90.0;

    private bool CanOpenEditor => IsEditorAvailable && CurrentPage is not null && CanEditPages && !IsAnyDialogOpen;

    private bool CanOpenSinglePageEditor => CanOpenEditor && EditTargets.Count == 1;

    [RelayCommand(CanExecute = nameof(CanOpenSinglePageEditor))]
    private void OpenSinglePageEditor()
    {
        if (CanOpenSinglePageEditor) OpenEditor(EditTargets[0]);
    }

    /// <summary>Çift tıklama düzenleyiciyi açabilir mi? / can the editor be opened?</summary>
    public bool IsEditorAvailable => _documents?.Enhancer is not null;

    /// <summary>Verilen (yoksa o anki) sayfayı büyük odak düzenleyicide açar.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenEditor))]
    private void OpenEditor(PageItemViewModel? page)
    {
        var target = page ?? CurrentPage;
        if (target is null || !Pages.Contains(target) || !IsEditorAvailable)
        {
            return;
        }

        _editorRestoring = true;
        ResetEditorFields();
        EditorPage = target;
        _editorRestoring = false;
        _editorOriginal?.Dispose();
        _editorOriginal = DecodePreview(target);
        _editorEdited?.Dispose();
        _editorEdited = null;
        _editorHistory.Clear();
        _editorHistoryIndex = -1;
        CommitEditorHistory();
        OnPropertyChanged(nameof(EditorPreview));
        OnPropertyChanged(nameof(IsEditorOverlayVisible));
        OnPropertyChanged(nameof(EditorRotationAngle));
        IsEditorOpen = true;
    }

    private void ResetEditorFields()
    {
        ResetPrivacyFields();
        EditorBrightness = 0;
        EditorContrast = 0;
        EditorMode = EnhanceColorMode.Keep;
        EditorFreeAngle = 0;
        EditorDeskew = false;
        EditorAutoCrop = false;
        EditorBackgroundCleanup = false;
        EditorDocumentQuad = null;
        IsEditingDocumentCorners = false;
        DocumentDetectionMessage = null;
        EditorCropBox = null;
        IsEditorCropMode = false;
        EditorTurns = 0;
        EditorZoom = 1;
        EditorShowOriginal = false;
    }

    private EditorState CaptureEditorState() => new((int)Math.Round(EditorBrightness), (int)Math.Round(EditorContrast),
        EditorMode, EditorDeskew, EditorAutoCrop, EditorCropBox, EditorTurns, EditorBackgroundCleanup, EditorDocumentQuad, _privacyRegions, EditorFreeAngle);

    private void RestoreEditorState(EditorState s)
    {
        _editorRestoring = true;
        EditorBrightness = s.Brightness;
        EditorContrast = s.Contrast;
        EditorMode = s.Mode;
        EditorFreeAngle = s.RotationDegrees;
        EditorDeskew = s.Deskew;
        EditorAutoCrop = s.AutoCrop;
        EditorBackgroundCleanup = s.BackgroundCleanup;
        EditorDocumentQuad = s.Perspective;
        IsEditingDocumentCorners = s.Perspective is not null;
        DocumentDetectionMessage = null;
        EditorCropBox = s.Box;
        EditorTurns = s.Turns;
        RestorePrivacyRegions(s.Privacy);
        _editorRestoring = false;
        OnPropertyChanged(nameof(EditorRotationAngle));
        _ = RefreshEditorPreviewAsync();
    }

    /// <summary>Anlamlı bir düzenleme adımını geçmişe yazar (kaydırıcı bırakılınca, düğme basınca). Aynı durumu yazmaz.</summary>
    [RelayCommand]
    private void CommitEditorHistory()
    {
        var state = CaptureEditorState();
        if (_editorHistoryIndex >= 0 && _editorHistory[_editorHistoryIndex] == state)
        {
            return;
        }

        if (_editorHistoryIndex < _editorHistory.Count - 1)
        {
            _editorHistory.RemoveRange(_editorHistoryIndex + 1, _editorHistory.Count - _editorHistoryIndex - 1);
        }

        _editorHistory.Add(state);
        _editorHistoryIndex = _editorHistory.Count - 1;
        NotifyEditorHistory();
    }

    private void NotifyEditorHistory()
    {
        OnPropertyChanged(nameof(CanEditorUndo));
        OnPropertyChanged(nameof(CanEditorRedo));
        EditorUndoCommand.NotifyCanExecuteChanged();
        EditorRedoCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanEditorUndo))]
    private void EditorUndo()
    {
        if (_editorHistoryIndex > 0)
        {
            _editorHistoryIndex--;
            RestoreEditorState(_editorHistory[_editorHistoryIndex]);
            NotifyEditorHistory();
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditorRedo))]
    private void EditorRedo()
    {
        if (_editorHistoryIndex < _editorHistory.Count - 1)
        {
            _editorHistoryIndex++;
            RestoreEditorState(_editorHistory[_editorHistoryIndex]);
            NotifyEditorHistory();
        }
    }

    [RelayCommand]
    private void EditorRotateLeft() => EditorRotate(-1);

    [RelayCommand]
    private void EditorRotateRight() => EditorRotate(1);

    private void EditorRotate(int quarterTurns)
    {
        EditorTurns = (((EditorTurns + quarterTurns) % 4) + 4) % 4;
        OnPropertyChanged(nameof(EditorRotationAngle));
        if (EditorQuarterTurned && EditorDeskew)
        {
            EditorDeskew = false; // yan sayfada eğrilik düzeltilmez
        }

        CommitEditorHistory();
        _ = RefreshEditorPreviewAsync();
    }

    [RelayCommand]
    private void ToggleEditorCrop()
    {
        if (!IsEditorRectangularGeometryEnabled)
        {
            return;
        }

        IsEditorCropMode = !IsEditorCropMode;
        if (IsEditorCropMode && EditorCropBox is null)
        {
            EditorCropBox = new CropBox(0.05, 0.05, 0.95, 0.95);
            CommitEditorHistory();
        }
    }

    [RelayCommand]
    private void ResetEditorCrop()
    {
        EditorCropBox = null;
        IsEditorCropMode = false;
        CommitEditorHistory();
    }

    [RelayCommand]
    private void SetEditorMode(EnhanceColorMode mode) => EditorMode = mode;

    /// <summary>Otomatik iyileştir: eğrilik + zemin kırpma + hafif kontrast. Elle kırpma sıfırlanır.</summary>
    [RelayCommand]
    private void EditorAutoEnhance()
    {
        if (!IsEditorPixelToolsEnabled)
        {
            return;
        }

        _editorRestoring = true;
        EditorDocumentQuad = null;
        IsEditingDocumentCorners = false;
        DocumentDetectionMessage = null;
        EditorFreeAngle = 0;
        EditorDeskew = IsEditorDeskewEnabled;
        EditorAutoCrop = true;
        EditorCropBox = null;
        IsEditorCropMode = false;
        EditorContrast = Math.Max(EditorContrast, 15);
        _editorRestoring = false;
        CommitEditorHistory();
        _ = RefreshEditorPreviewAsync();
    }

    [RelayCommand]
    private void ResetEditor()
    {
        _editorRestoring = true;
        ResetPrivacyFields();
        EditorBrightness = 0;
        EditorContrast = 0;
        EditorMode = EnhanceColorMode.Keep;
        EditorFreeAngle = 0;
        EditorDeskew = false;
        EditorAutoCrop = false;
        EditorBackgroundCleanup = false;
        EditorDocumentQuad = null;
        IsEditingDocumentCorners = false;
        DocumentDetectionMessage = null;
        EditorCropBox = null;
        IsEditorCropMode = false;
        EditorTurns = 0;
        _editorRestoring = false;
        OnPropertyChanged(nameof(EditorRotationAngle));
        CommitEditorHistory();
        _ = RefreshEditorPreviewAsync();
    }

    [RelayCommand]
    private void EditorZoomIn() => EditorZoom = Math.Min(8, Math.Round(EditorZoom * 1.25, 3));

    [RelayCommand]
    private void EditorZoomOut() => EditorZoom = Math.Max(1, Math.Round(EditorZoom / 1.25, 3));

    [RelayCommand]
    private void EditorZoomFit() => EditorZoom = 1;

    partial void OnEditorFreeAngleChanged(double value)
    {
        if (_editorRestoring) return;
        if (!double.IsFinite(value) || value < -45 || value > 45)
        {
            EditorFreeAngle = double.IsFinite(value) ? Math.Clamp(value, -45, 45) : 0;
            return;
        }
        // Do not commit a separate history step when disabling automatic deskew.
        _editorRestoring = true;
        if (value != 0) EditorDeskew = false;
        EditorCropBox = null;
        IsEditorCropMode = false;
        _editorRestoring = false;
        EditorInputChanged(commit: false);
    }

    [RelayCommand]
    private void ResetEditorFreeAngle()
    {
        EditorFreeAngle = 0;
        CommitEditorHistory();
    }

    partial void OnEditorBrightnessChanged(double value) => EditorInputChanged(commit: false);

    partial void OnEditorContrastChanged(double value) => EditorInputChanged(commit: false);

    partial void OnEditorModeChanged(EnhanceColorMode value) => EditorInputChanged(commit: true);
    partial void OnEditorBackgroundCleanupChanged(bool value) => EditorInputChanged(commit: true);

    partial void OnEditorDeskewChanged(bool value)
    {
        if (!_editorRestoring)
        {
            EditorCropBox = null; // kadraj değişti; eski kırpma çerçevesi anlamsız
        }

        EditorInputChanged(commit: true);
    }

    partial void OnEditorAutoCropChanged(bool value)
    {
        if (!_editorRestoring)
        {
            EditorCropBox = null;
        }

        EditorInputChanged(commit: true);
    }

    partial void OnEditorShowOriginalChanged(bool value) { OnPropertyChanged(nameof(EditorPreview)); OnPropertyChanged(nameof(CanApplyEditorPreview)); }

    private void EditorInputChanged(bool commit)
    {
        if (_editorRestoring || !IsEditorOpen && EditorPage is null)
        {
            return;
        }

        if (commit)
        {
            CommitEditorHistory();
        }

        _ = RefreshEditorPreviewAsync();
    }

    /// <summary>Kırpma çerçevesi sürüklemesi bitince çağrılır / called when a crop drag ends.</summary>
    public void CompleteEditorCrop(CropBox? box)
    {
        EditorCropBox = box?.Normalize();
        CommitEditorHistory();
    }

    private EnhanceOptions BuildEditorOptions(bool includeBox)
    {
        if (!IsEditorPixelToolsEnabled)
        {
            return new EnhanceOptions();
        }

        if (HasEditorPrivacy) return new EnhanceOptions(Privacy: _privacyRegions);
        return new EnhanceOptions((int)Math.Round(EditorBrightness), (int)Math.Round(EditorContrast), EditorMode,
            EditorDeskew && IsEditorDeskewEnabled, EditorAutoCrop, 0, includeBox ? EditorCropBox : null,
            EditorBackgroundCleanup, EditorDocumentQuad, RotationDegrees: IsEditorRectangularGeometryEnabled ? EditorFreeAngle : 0).Normalize();
    }

    /// <summary>Önizlemeyi (kısa bekleme ile birleştirerek) küçültülmüş kopyada yeniden hesaplar.</summary>
    private async Task RefreshEditorPreviewAsync()
    {
        _editorRenderCts?.Cancel();
        _editorRenderCts?.Dispose();
        var cts = _editorRenderCts = new CancellationTokenSource();
        var page = EditorPage;
        var enhancer = _documents?.Enhancer;
        if (page is null || enhancer is null || !IsEditorOpen && _editorOriginal is null)
        {
            return;
        }

        var options = BuildEditorOptions(includeBox: false);
        IsEditorRendering = true;
        try
        {
            await Task.Delay(_editorDebounce, cts.Token).ConfigureAwait(true);
            if (options.IsNoOp)
            {
                SwapEditedPreview(null);
                return;
            }

            IsEditorRendering = true;
            var image = await enhancer.PreviewAsync(page.ImagePath, page.Dpi, options, EditorPreviewMaxSide, cts.Token)
                .ConfigureAwait(true);
            Bitmap? bitmap = null;
            try
            {
                if (!cts.IsCancellationRequested)
                {
                    using var stream = File.OpenRead(image.Path);
                    bitmap = new Bitmap(stream);
                }
            }
            finally
            {
                _deletePageFile?.Invoke(image.Path);
            }

            if (cts.IsCancellationRequested || !IsEditorOpen)
            {
                bitmap?.Dispose();
                return;
            }

            SwapEditedPreview(bitmap);
        }
        catch (OperationCanceledException)
        {
            // yeni bir düzenleme geldi; önizleme yeniden hesaplanır
        }
        catch (Exception ex) when (ex is EnhanceFailedException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (ReferenceEquals(_editorRenderCts, cts) && !cts.IsCancellationRequested) SwapEditedPreview(null);
        }
        finally
        {
            if (ReferenceEquals(_editorRenderCts, cts))
            {
                IsEditorRendering = false;
            }
        }
    }

    private void SwapEditedPreview(Bitmap? bitmap)
    {
        var old = _editorEdited;
        _editorEdited = bitmap;
        OnPropertyChanged(nameof(CanApplyEditorPreview));
        OnPropertyChanged(nameof(EditorPreview));
        OnPropertyChanged(nameof(IsEditorOverlayVisible));
        old?.Dispose();
    }

    /// <summary>Vazgeç: hiçbir şey değişmez. / Cancel: nothing changes.</summary>
    [RelayCommand]
    private void CancelEditor() => CloseEditor();

    private void CloseEditor()
    {
        _editorRenderCts?.Cancel();
        IsEditorOpen = false;
        _editorEdited?.Dispose();
        _editorEdited = null;
        _editorOriginal?.Dispose();
        _editorOriginal = null;
        EditorPage = null;
        OnPropertyChanged(nameof(EditorPreview));
        IsEditorRendering = false;
    }

    /// <summary>
    /// Uygula: yalnızca döndürme varsa sayfa döndürülür; piksel işlemi varsa tam çözünürlükte YENİ bir dosya üretilir ve eski
    /// sayfanın yerine, tek geri alınabilir adımda konur. Hata/iptalde belge değişmez.
    /// </summary>
    [RelayCommand]
    private async Task ApplyEditor()
    {
        if (!CanApplyEditorPreview) return;
        var page = EditorPage;
        if (page is null || _documents?.Enhancer is not { } enhancer || !Pages.Contains(page))
        {
            CloseEditor();
            return;
        }

        var options = BuildEditorOptions(includeBox: true);
        var turns = EditorTurns;
        CloseEditor();
        var loc = Localizer.Instance;
        if (options.IsNoOp)
        {
            if (turns % 4 != 0)
            {
                RotatePages([page], turns);
            }

            return;
        }

        EnhancedImage? image = null;
        var error = await RunBusyAsync(loc["Busy_Enhancing"], async (progress, ct) =>
        {
            try
            {
                image = await enhancer.EnhanceAsync(page.ImagePath, page.Dpi, options, ct).ConfigureAwait(false);
                progress.Report(new TransferProgress(1, 1));
            }
            catch (EnhanceFailedException)
            {
                throw new ExportFailedException(ExportErrorKind.Unknown, null);
            }
        }).ConfigureAwait(true);

        var produced = new List<(PageItemViewModel Old, EnhancedImage Image)>();
        if (image is not null)
        {
            produced.Add((page, image));
        }

        if (error is not null)
        {
            DiscardProduced(produced);
            SetScanMessage(error == ExportErrorKind.Cancelled ? loc["Enhance_Cancelled"] : loc["Enhance_Failed"],
                error == ExportErrorKind.Cancelled ? loc["Enhance_Kept"] : loc["Enhance_FailedBody"],
                isError: error != ExportErrorKind.Cancelled);
            return;
        }

        if (produced.Count == 0 || ReplacePages(produced, turns, trackOriginal: options.BackgroundCleanup || options.Perspective is not null) is null)
        {
            DiscardProduced(produced);
            return;
        }

        SetScanMessage(loc.Format("Enhance_Done_Format", 1), loc["Edit_UndoHint"], isError: false);
    }
}
