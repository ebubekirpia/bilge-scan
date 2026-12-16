using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Stüdyo Çalışma Alanı: belge rafı, sayfa seçimi, tarama çubuğu, hızlı işlem çubuğu, kaydetme kapsamı,
/// karşılamaya güvenli dönüş (OI-19) ve merkezi kısayollar. Henüz geliştirilmemiş motorlar (tarama P002,
/// sayfa düzenleme P003, PDF/görüntü/yazdırma P004, OCR P005) devre dışıdır ve çalışıyormuş gibi gösterilmez.
/// Studio workspace: shelf, selection, scan dock, quick action bar, save scope, safe return to the welcome
/// screen (OI-19) and central shortcuts. Engines not built yet stay disabled and never pretend to work.
/// </summary>
public sealed partial class MainWindowViewModel
{
    public const string PageEditPhase = "P003";
    public const string ExportPhase = "P004";
    public const string OcrPhase = "P005";

    /// <summary>Raf satırındaki bir hücrenin küçük resim dışındaki genişliği / extra width per shelf cell.</summary>
    public const double ShelfCellExtra = 14;

    /// <summary>Raf listesinin yatay iç boşluğu / horizontal padding of the shelf list.</summary>
    public const double ShelfListPadding = 26;

    public const double GridThumbWidth = 68;
    public const double GridThumbHeight = 96;
    public const double GridCellWidth = 86;

    private static readonly HashSet<string> _stateProperties =
    [
        nameof(IsWelcomeVisible), nameof(IsOnboardingVisible), nameof(IsSettingsOpen), nameof(IsAboutOpen),
        nameof(IsSupportOpen), nameof(IsNewDocumentConfirmOpen), nameof(IsDiscardConfirmOpen),
        nameof(IsScanInProgress), nameof(IsCancellingScan), nameof(IsGridVisible), nameof(IsScanSettingsOpen), nameof(HasPages),
        nameof(CurrentPage), nameof(SaveScope), nameof(IsExitConfirmOpen), nameof(HasScanMessage), nameof(IsBusy),
        nameof(IsOverwriteConfirmOpen), nameof(IsPrintDialogOpen), nameof(IsPasswordPromptOpen), nameof(IsEnhanceDialogOpen), nameof(IsBlankConfirmOpen),
        nameof(IsRecoveryOpen), nameof(IsLossConfirmOpen), nameof(IsClearConfirmOpen), nameof(IsEditorOpen),
        nameof(IsManualDuplexOpen), nameof(IsRecognizeTextOpen), nameof(IsImageCombineOpen), nameof(IsTableOpen), nameof(IsPageSplitOpen), nameof(IsBarcodeOpen), nameof(IsOcrLanguagesOpen),
    ];

    private readonly DocumentState _document = new();
    private PageItemViewModel? _selectionAnchor;
    private double _shelfViewportWidth = AppSettings.DefaultThumbnailPanelWidth;
    private double _gridViewportWidth = 900;
    private bool _isScanInProgress;
    private int _nextGroupNumber = 1;
    private string? _documentName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThumbWidth), nameof(ThumbHeight), nameof(IsThumbSmall), nameof(IsThumbMedium),
        nameof(IsThumbLarge))]
    private ShelfThumbnailSize _thumbnailSize;

    /// <summary>Tüm sayfalar ızgarası / all-pages grid.</summary>
    [ObservableProperty]
    private bool _isGridVisible;

    /// <summary>Tarama ayarları kartı (F6) / scan settings card.</summary>
    [ObservableProperty]
    private bool _isScanSettingsOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScopeText), nameof(IsScopeAll), nameof(IsScopeSelected), nameof(IsScopeGroup))]
    private SaveScope _saveScope = SaveScope.AllPages;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isNewDocumentConfirmOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isDiscardConfirmOpen;

    [ObservableProperty]
    private string? _goToPageText;

    [ObservableProperty]
    private int _shelfColumns = 3;

    // ---------------------------------------------------------------- Kurulum / setup

    private void InitializeWorkspace()
    {
#pragma warning disable MVVMTK0034 // Kurulumda ayar kaydı tetiklenmesin / no persist during setup
        _thumbnailSize = _settings.ThumbnailSize;
#pragma warning restore MVVMTK0034
        var u = _unavailable;
        // P004: kaydetme, resim, yazdırma, ayrı belge, ayraç ve bölme gerçek; hizmet yoksa (ör. desteklenmeyen
        // platform) aşama etiketiyle devre dışı kalır. PDF sıkıştırma ve OCR P005.
        var export = IsPdfExportAvailable;
        SavePdfAction = new ToolbarItemViewModel("save-pdf", "SavePdf", "Ws_SavePdf", "Ws_SavePdfTip",
            export ? SavePdfCommand : u, export ? null : ExportPhase, true);
        SaveImageAction = new ToolbarItemViewModel("save-image", "SaveImage", "Ws_SaveImage", "Ws_SaveImageTip",
            export ? SaveImagesCommand : u, export ? null : ExportPhase);
        PrintAction = new ToolbarItemViewModel("print", "Print", "Ws_Print", "Ws_PrintTip",
            IsPrintAvailable ? PrintCommand : u, IsPrintAvailable ? null : ExportPhase);
        var ocr = export && IsOcrAvailable;
        OcrAction = new ToolbarItemViewModel("ocr", "Ocr", "Ws_More_Ocr", "Ws_More_OcrTip",
            ocr ? SaveSearchablePdfCommand : u, ocr ? null : OcrPhase);
        var compress = IsPdfExportAvailable && IsImportAvailable;
        CompressAction = new ToolbarItemViewModel("compress", "SavePdf", "Ws_More_Compress", "Ws_More_CompressTip",
            compress ? CompressPdfCommand : u, compress ? null : ExportPhase);
        SplitPdfAction = new ToolbarItemViewModel("split-pdf", "SavePdf", "Ws_More_Split", "Ws_More_SplitTip",
            export ? SplitPdfCommand : u, export ? null : ExportPhase);
        EditAction = new ToolbarItemViewModel("edit", "Sliders", "Editor_Open", "Editor_Open_Tip", OpenEditorCommand);
        RotateAction = new ToolbarItemViewModel("rotate", "RotateCw", "Ws_Rotate", "Edit_RotateRightTip", RotateRightCommand);
        RotateLeftAction = new ToolbarItemViewModel("rotate-left", "RotateCcw", "Edit_RotateLeft", "Edit_RotateLeftTip",
            RotateLeftCommand);
        DeleteAction = new ToolbarItemViewModel("delete", "Delete", "Ws_Delete", "Edit_DeleteTip", DeletePagesCommand);
        SplitOffAction = new ToolbarItemViewModel("split-off", "FileOutput", "Ws_SplitOff", "Ws_SplitOffTip",
            export ? SplitOffCommand : u, export ? null : ExportPhase);
        SeparatorAction = new ToolbarItemViewModel("separator", "Separator", "Ws_Separator", "Ws_SeparatorTip",
            export ? ToggleSeparatorCommand : u, export ? null : ExportPhase);

        SelectedPages.CollectionChanged += OnSelectionChanged;
        Groups.CollectionChanged += (_, _) =>
        {
            if (!_suspendPageEvents)
            {
                RebuildShelfRows();
            }
        };
        PropertyChanged += OnStatePropertyChanged;
        ScanPanel.PropertyChanged += (_, _) =>
        {
            NotifyProfileState();
            NotifyQuickState();
        };
        ScanPanel.Devices.CollectionChanged += (_, _) => NotifyQuickState();
    }

    private void OnStatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is { } name && _stateProperties.Contains(name))
        {
            RefreshCommandStates();
        }

        if (e.PropertyName is nameof(IsWelcomeVisible) or nameof(HasScanMessage) or nameof(ScanMessageTitle))
        {
            OnPropertyChanged(nameof(HasWelcomeMessage));
        }

        if (e.PropertyName is nameof(HasPages) or nameof(IsWelcomeVisible) or nameof(IsScanInProgress))
        {
            OnPropertyChanged(nameof(HasContinueStrip));
        }

        if (e.PropertyName is nameof(IsWelcomeVisible) && IsWelcomeVisible)
        {
            // Karşılamaya dönerken açık katmanlar kapanır; belge ve sayfalar korunur.
            // Returning home closes floating layers only; the document and its pages are kept.
            IsGridVisible = false;
            IsScanSettingsOpen = false;
        }
    }

    /// <summary>Tüm kısayol ve düğme komutlarının etkinliğini yeniler / refreshes command availability.</summary>
    private void RefreshCommandStates()
    {
        foreach (var command in new IRelayCommand[]
                 {
                     NewScanCommand, ImportFilesCommand, RefreshScannersCommand, PrimaryScanCommand, DeviceScanCommand,
                     ToggleScanSettingsCommand, ToggleThumbnailPanelCommand, SavePdfCommand, SaveSearchablePdfCommand, OpenEnhanceCommand, FindBlankPagesCommand, GoHomeCommand,
                     EscapeCommand, ContinueDocumentCommand, NextPageCommand, PreviousPageCommand, ZoomInCommand,
                     ZoomOutCommand, ActualSizeCommand, FitPageCommand, FitWidthCommand, ToggleGridCommand,
                     GoToPageCommand, SetSaveScopeCommand, StartScanCommand, CancelScanCommand,
                     RotateRightCommand, RotateLeftCommand, Rotate180Command, DeletePagesCommand, RestoreOriginalPageCommand, SelectAllCommand,
                     MoveToStartCommand, MoveToEndCommand, MoveBackwardCommand, MoveForwardCommand, ReverseAllCommand, ReverseSelectionCommand, UndoCommand,
                     RedoCommand, SaveImagesCommand, SplitOffCommand, SplitPdfCommand, PrintCommand, CancelBusyCommand,
                     ToggleSeparatorCommand, SaveThenNewCommand, SaveAndExitCommand, CompressPdfCommand, ClearShelfCommand, ShareByWebmailCommand, SelectLastGroupCommand, MergePdfsCommand, SplitPdfFileCommand, ImagesToPdfCommand, OpenEditorCommand, OpenSinglePageEditorCommand, ShareByEmailCommand, OpenPagesToolCommand, OpenOcrToolCommand,
                     OpenManualDuplexCommand, ApplyManualDuplexCommand, SaveIdCardPdfCommand, OpenImageCombineCommand, SaveCombinedCommand, OpenPageSplitCommand,
                     RecognizeTextCommand, SaveRecognizedTextCommand, SaveRecognizedWordCommand,
                     OpenTableCommand, SaveTableXlsxCommand, SaveTableCsvCommand,
                     ExportSettingsBackupCommand, OpenSettingsBackupCommand, OpenOcrLanguagesFromSettingsCommand,
                 })
        {
            command.NotifyCanExecuteChanged();
        }

        OnPropertyChanged(nameof(BrandToolTip));
        OnPropertyChanged(nameof(IsImageExportEnabled));
    }

    // ---------------------------------------------------------------- Eylemler / actions

    public ToolbarItemViewModel SavePdfAction { get; private set; } = null!;

    public ToolbarItemViewModel SaveImageAction { get; private set; } = null!;

    public ToolbarItemViewModel PrintAction { get; private set; } = null!;

    public ToolbarItemViewModel OcrAction { get; private set; } = null!;

    public ToolbarItemViewModel CompressAction { get; private set; } = null!;

    public ToolbarItemViewModel SplitPdfAction { get; private set; } = null!;

    public ToolbarItemViewModel EditAction { get; private set; } = null!;

    public ToolbarItemViewModel RotateAction { get; private set; } = null!;

    public ToolbarItemViewModel RotateLeftAction { get; private set; } = null!;

    public ToolbarItemViewModel DeleteAction { get; private set; } = null!;

    public ToolbarItemViewModel SplitOffAction { get; private set; } = null!;

    public ToolbarItemViewModel SeparatorAction { get; private set; } = null!;

    /// <summary>Çalışma alanındaki tüm eylemler (aşama bilgisiyle) / every workspace action with its phase.</summary>
    public IReadOnlyList<ToolbarItemViewModel> WorkspaceActions =>
    [
        SavePdfAction, SaveImageAction, PrintAction, OcrAction, CompressAction, SplitPdfAction,
        EditAction, RotateAction, RotateLeftAction, DeleteAction, SplitOffAction, SeparatorAction,
    ];


    /// <summary>Tarama başlatılabilir mi (hizmet var ve cihaz seçili)? / can a scan be started?</summary>
    public bool IsScanAvailable => _scanner is not null && ScanPanel.SelectedDevice is not null;

    // ---------------------------------------------------------------- Belge / document

    public ObservableCollection<ScanGroupViewModel> Groups { get; } = [];

    public ObservableCollection<ShelfRow> ShelfRows { get; } = [];

    public ObservableCollection<ShelfPageRow> GridRows { get; } = [];

    /// <summary>Belgede kaydedilmemiş değişiklik var mı? / does the document have unsaved changes?</summary>
    public bool IsDocumentDirty => _document.IsDirty;

    /// <summary>Belge adı; P004'te kaydedilen dosyanın adı olur / document name, the saved file name from P004.</summary>
    public string DocumentTitle => _documentName ?? Localizer.Instance["Ws_Untitled"];

    public string DocumentSubtitle => HasPages
        ? Localizer.Instance.Format("Ws_DocSub_Format", PageCountText,
            Localizer.Instance[IsDocumentDirty ? "Ws_NotSaved" : "Ws_Saved"])
        : Localizer.Instance["Ws_NoPages"];

    public int SelectedCount => SelectedPages.Count;

    public bool HasSelection => SelectedPages.Count > 0;

    public string SelectedCountText => Localizer.Instance.Format("Ws_Selected_Format", SelectedPages.Count);

    /// <summary>Hızlı işlem çubuğu başlığı: "64 sayfa · 3 seçili" / quick bar title.</summary>
    public string QuickTitle => HasSelection
        ? Localizer.Instance.Format("Ws_PagesSel_Format", Pages.Count, SelectedPages.Count)
        : Localizer.Instance.Format("Ws_Pages_Format", Pages.Count);

    public string QuickState => Localizer.Instance[IsDocumentDirty ? "Stat_Unsaved" : "Stat_Saved"];

    public string ShelfCountText => Pages.Count.ToString(Localizer.Instance.Culture);

    public string ScanButtonText => Localizer.Instance[HasPages ? "Ws_AddPages" : "Ws_Scan"];

    public string ProfileChipText
    {
        get
        {
            // Hızlı profil etiketi çözünürlüğü zaten içerir ("Belge · 300 DPI") / quick profile labels include the DPI
            if (SelectedSavedProfile is { } saved)
            {
                // Kayıtlı profil seçiliyse adı gösterilir; elle değişmişse "*" eklenir / the saved profile's name
                return Localizer.Instance.Format("Ws_ProfileChip_Format",
                    IsSelectedProfileModified ? saved.Name + "*" : saved.Name,
                    Localizer.Instance.Format("Dpi_Format", ScanPanel.CurrentSettings.Dpi));
            }

            var selected = Welcome.Profiles.FirstOrDefault(p => p.IsSelected);
            return selected?.Label ?? Localizer.Instance.Format("Ws_ProfileChip_Format",
                Localizer.Instance["Ws_Profile_Custom"],
                Localizer.Instance.Format("Dpi_Format", ScanPanel.CurrentSettings.Dpi));
        }
    }

    public string ScannerPillToolTip => ScanPanel.SelectedDevice?.DisplayName is { } name
        ? Localizer.Instance.Format("Ws_ProfileChip_Format", Localizer.Instance["Ws_PickScanner"], name)
        : Localizer.Instance[ScannerStatusKey];

    public string AdvancedToolTip => Localizer.Instance.Format("NotAvailable_Format",
        Localizer.Instance["Ws_Advanced"], OcrAction.PlannedPhase);

#pragma warning disable CA1822 // Bağlama için örnek özelliği / instance property for binding
    public string DragHintToolTip => Localizer.Instance["Edit_DragHintTip"];
#pragma warning restore CA1822

    public string BrandToolTip => Localizer.Instance[IsBusyScanning ? "Ws_HomeBusyTip" : "Ws_HomeTip"];

    /// <summary>Karşılama satırı: "Adsız belge · 64 sayfa · kaydedilmedi" / welcome continue row.</summary>
    public string ContinueDocumentText => IsDocumentDirty
        ? Localizer.Instance.Format("Welcome_Continue_Format", DocumentTitle, Pages.Count)
        : Localizer.Instance.Format("Ws_DocSub_Format", DocumentTitle, PageCountText);

    public string ConfirmBodyText => Localizer.Instance.Format("Confirm_Body_Format", DocumentTitle, Pages.Count);

    public string DiscardBodyText => Localizer.Instance.Format("Discard_Body_Format", Pages.Count, DocumentTitle);

    public bool IsConfirmOpen => IsNewDocumentConfirmOpen || IsDiscardConfirmOpen || IsExitConfirmOpen
                                 || IsOverwriteConfirmOpen || IsPrintDialogOpen || IsPasswordPromptOpen || IsEnhanceDialogOpen || IsBlankConfirmOpen || IsRecoveryOpen
                                 || IsLossConfirmOpen || IsClearConfirmOpen || IsEditorOpen || IsManualDuplexOpen || IsRecognizeTextOpen || IsImageCombineOpen
                                 || IsTableOpen || IsPageSplitOpen || IsBarcodeOpen || IsOcrLanguagesOpen;

    /// <summary>Tarama sürüyor mu (P002 bağlar)? / is a scan running (wired in P002)?</summary>
    public bool IsScanInProgress
    {
        get => _isScanInProgress;
        private set => SetProperty(ref _isScanInProgress, value);
    }

    private bool IsBusyScanning => IsScanInProgress || Welcome.IsScanAnimating;

    /// <summary>
    /// Tarama akışı (<see cref="StartScanAsync"/>) çağırır; testler de etkin tarama kurallarını doğrulamak için kullanır.
    /// Set by the scan flow; tests use it to verify the active-scan rules.
    /// </summary>
    internal void SetScanInProgress(bool value) => IsScanInProgress = value;

    /// <summary>
    /// Kaydetme sonucunu uygular (P004 motorları çağırır). Başarısızlık veya iptal belgeyi ve "kaydedilmedi"
    /// durumunu korur; yalnızca tüm sayfaların başarılı kaydı belgeyi kaydedilmiş yapar.
    /// Applies a save result (called by P004 engines); failure/cancel keep the document unsaved; only a
    /// successful all-pages save marks it saved.
    /// </summary>
    internal void CompleteSave(SaveScope scope, SaveOutcome outcome)
    {
        _document.ApplySaveResult(scope, outcome);
        NotifyDocumentText();
    }

    private void NotifyDocumentText()
    {
        OnPropertyChanged(nameof(IsDocumentDirty));
        OnPropertyChanged(nameof(HasContinueStrip));
        OnPropertyChanged(nameof(DocumentSubtitle));
        OnPropertyChanged(nameof(QuickState));
        OnPropertyChanged(nameof(QuickTitle));
        OnPropertyChanged(nameof(ContinueDocumentText));
        OnPropertyChanged(nameof(ConfirmBodyText));
        OnPropertyChanged(nameof(DiscardBodyText));
        OnPropertyChanged(nameof(ShelfCountText));
        OnPropertyChanged(nameof(ScanButtonText));
        OnPropertyChanged(nameof(DocumentTitle));
        OnPropertyChanged(nameof(ScannerPillToolTip));
        OnPropertyChanged(nameof(AdvancedToolTip));
        OnPropertyChanged(nameof(DragHintToolTip));
        OnPropertyChanged(nameof(PageTotalText));
    }

    // ---------------------------------------------------------------- Raf / shelf

    public double ThumbWidth => ThumbnailSize switch
    {
        ShelfThumbnailSize.Small => 46,
        ShelfThumbnailSize.Large => 92,
        _ => 62,
    };

    public double ThumbHeight => Math.Round(ThumbWidth * 1.414);

    public bool IsThumbSmall => ThumbnailSize == ShelfThumbnailSize.Small;

    public bool IsThumbMedium => ThumbnailSize == ShelfThumbnailSize.Medium;

    public bool IsThumbLarge => ThumbnailSize == ShelfThumbnailSize.Large;

    /// <summary>F7 — Belge rafını aç/kapat (ayar kalıcıdır) / toggle the document shelf (persisted).</summary>
    [RelayCommand(CanExecute = nameof(CanUseWorkspaceShortcuts))]
    private void ToggleThumbnailPanel() => IsThumbnailPanelVisible = !IsThumbnailPanelVisible;

    [RelayCommand]
    private void SetThumbnailSize(ShelfThumbnailSize size) => ThumbnailSize = size;

    partial void OnThumbnailSizeChanged(ShelfThumbnailSize value)
    {
        Persist(_settings with { ThumbnailSize = value });
        RebuildShelfRows();
    }

    /// <summary>Görünüm, raf genişliği değişince çağırır / called by the view when the shelf width changes.</summary>
    public void SetShelfViewport(double width)
    {
        _shelfViewportWidth = width;
        var columns = Math.Max(1, (int)Math.Floor((width - ShelfListPadding) / (ThumbWidth + ShelfCellExtra)));
        if (columns != ShelfColumns)
        {
            ShelfColumns = columns;
            RebuildShelfRows();
        }
    }

    /// <summary>Kullanıcı ayırıcıyı sürükleyince son raf payı hatırlanır / persists the last dragged shelf ratio.</summary>
    public void UpdateShelfRatio(double ratio)
    {
        if (double.IsFinite(ratio) && ratio > 0)
        {
            Persist((_settings with { ThumbnailPanelRatio = ratio }).Normalize(Platform));
        }
    }

    /// <summary>Kullanıcı rafı yeniden boyutlandırınca genişlik kaydedilir / persists the shelf width.</summary>
    public void UpdateShelfWidth(double width)
    {
        if (width > 0)
        {
            Persist((_settings with { ThumbnailPanelWidth = width }).Normalize(Platform));
        }
    }

    /// <summary>
    /// Raf satırlarını yeniden kurar. Satırlar sanallaştırılmış listede gösterilir; yalnızca görünen satırların
    /// denetimleri oluşturulur. Rebuilds the virtualised shelf rows.
    /// </summary>
    internal void RebuildShelfRows()
    {
        if (_settings is null)
        {
            return;
        }

        var columns = Math.Max(1, (int)Math.Floor((_shelfViewportWidth - ShelfListPadding) / (ThumbWidth + ShelfCellExtra)));
        ShelfColumns = columns;
        ShelfRows.Clear();
        // P007B: tüm sayfalar tek, kesintisiz numaralı rafta; tarama grupları arka planda korunur (başlık satırı yok)
        foreach (var chunk in Pages.Chunk(columns))
        {
            ShelfRows.Add(new ShelfPageRow(chunk.Select(p => new ShelfCell(p, ThumbWidth, ThumbHeight)).ToList(), columns));
        }

        if (IsGridVisible)
        {
            RebuildGridRows();
        }
    }

    /// <summary>Raf satırları içinde verilen sayfayı içeren satırın sırası / index of the row holding a page.</summary>
    public int ShelfRowIndexOf(PageItemViewModel page)
    {
        for (var i = 0; i < ShelfRows.Count; i++)
        {
            if (ShelfRows[i] is ShelfPageRow row && row.Cells.Any(c => ReferenceEquals(c.Page, page)))
            {
                return i;
            }
        }

        return -1;
    }

    // ---------------------------------------------------------------- Izgara / grid

    [RelayCommand(CanExecute = nameof(CanUseWorkspaceWithPages))]
    private void ToggleGrid() => IsGridVisible = !IsGridVisible;

    partial void OnIsGridVisibleChanged(bool value)
    {
        if (value)
        {
            RebuildGridRows();
        }
        else
        {
            GridRows.Clear();
        }
    }

    public void SetGridViewport(double width)
    {
        _gridViewportWidth = width;
        if (IsGridVisible)
        {
            RebuildGridRows();
        }
    }

    private void RebuildGridRows()
    {
        var columns = Math.Max(1, (int)Math.Floor(_gridViewportWidth / GridCellWidth));
        if (GridRows.Count > 0 && GridRows[0].Columns == columns && GridRows.Sum(r => r.Cells.Count) == Pages.Count)
        {
            return;
        }

        GridRows.Clear();
        foreach (var chunk in Pages.Chunk(columns))
        {
            GridRows.Add(new ShelfPageRow(chunk.Select(p => new ShelfCell(p, GridThumbWidth, GridThumbHeight)).ToList(), columns));
        }
    }

    /// <summary>Izgarada bir sayfaya tıklanınca o sayfa açılır / opening a page from the grid.</summary>
    public void OpenFromGrid(PageItemViewModel page, bool toggle, bool extend)
    {
        ActivatePage(page, toggle, extend);
        if (!toggle && !extend)
        {
            IsGridVisible = false;
        }
    }

    // ---------------------------------------------------------------- Seçim / selection

    /// <summary>
    /// Sayfa tıklaması: düz tık sayfayı açar ve seçimi temizler; Ctrl tık seçime ekler/çıkarır; Shift tık
    /// aralık seçer. Plain click opens the page and clears the selection; Ctrl toggles; Shift selects a range.
    /// </summary>
    public void ActivatePage(PageItemViewModel page, bool toggle, bool extend)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (extend)
        {
            var anchor = _selectionAnchor ?? CurrentPage ?? page;
            var from = Pages.IndexOf(anchor);
            var to = Pages.IndexOf(page);
            if (from < 0)
            {
                from = to;
            }

            if (!toggle)
            {
                SelectedPages.Clear();
            }

            for (var i = Math.Min(from, to); i <= Math.Max(from, to); i++)
            {
                if (!SelectedPages.Contains(Pages[i]))
                {
                    SelectedPages.Add(Pages[i]);
                }
            }

            _selectionAnchor = anchor;
        }
        else if (toggle)
        {
            if (!SelectedPages.Remove(page))
            {
                SelectedPages.Add(page);
            }

            _selectionAnchor = page;
        }
        else
        {
            SelectedPages.Clear();
            _selectionAnchor = page;
        }

        CurrentPage = page;
    }

    [RelayCommand]
    private void ClearSelection() => SelectedPages.Clear();

    private void OnSelectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var page in Pages)
        {
            page.IsSelected = SelectedPages.Contains(page);
        }

        if (SelectedPages.Count == 0 && SaveScope == SaveScope.SelectedPages)
        {
            SaveScope = SaveScope.AllPages;
        }

        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectedCountText));
        OnPropertyChanged(nameof(QuickTitle));
        OnPropertyChanged(nameof(ScopeText));
        OnPropertyChanged(nameof(ScopeSelectedText));
        SetSaveScopeCommand.NotifyCanExecuteChanged();
        OpenManualDuplexCommand.NotifyCanExecuteChanged();
        SaveIdCardPdfCommand.NotifyCanExecuteChanged();
        OpenImageCombineCommand.NotifyCanExecuteChanged();
        OpenPageSplitCommand.NotifyCanExecuteChanged();
        RecognizeBarcodesCommand.NotifyCanExecuteChanged();
        OpenOcrLanguagesCommand.NotifyCanExecuteChanged();
        ReverseSelectionCommand.NotifyCanExecuteChanged();
        OpenTableCommand.NotifyCanExecuteChanged();
        RecognizeTextCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(EditTargets));
    }

    /// <summary>"Git": yazılan sayfa numarasına gider / go to the typed page number.</summary>
    [RelayCommand(CanExecute = nameof(CanUseWorkspaceWithPages))]
    private void GoToPage()
    {
        if (int.TryParse(GoToPageText, System.Globalization.NumberStyles.Integer, Localizer.Instance.Culture, out var n)
            && n >= 1 && n <= Pages.Count)
        {
            ActivatePage(Pages[n - 1], toggle: false, extend: false);
        }

        GoToPageText = CurrentPage?.Number.ToString(Localizer.Instance.Culture);
    }

    // ---------------------------------------------------------------- Kaydetme kapsamı / save scope

    public bool IsScopeAll => SaveScope == SaveScope.AllPages;

    public bool IsScopeSelected => SaveScope == SaveScope.SelectedPages;

    public bool IsScopeGroup => SaveScope == SaveScope.SelectedGroup;

    public string ScopeText => SaveScope switch
    {
        SaveScope.SelectedPages => Localizer.Instance.Format("Ws_ScopeShortSelected_Format", SelectedPages.Count),
        SaveScope.SelectedGroup => CurrentPage?.Group?.Title ?? Localizer.Instance["Ws_ScopeShortAll"],
        _ => Localizer.Instance["Ws_ScopeShortAll"],
    };

    public string ScopeSelectedText => $"{Localizer.Instance["Ws_ScopeSelected"]} ({SelectedPages.Count})";

    public string ScopeGroupText =>
        Localizer.Instance.Format("Ws_ScopeGroup_Format", CurrentPage?.Group?.Title ?? "—");

    [RelayCommand(CanExecute = nameof(CanSetSaveScope))]
    private void SetSaveScope(SaveScope scope) => SaveScope = scope;

    private bool CanSetSaveScope(SaveScope scope) => scope switch
    {
        SaveScope.SelectedPages => HasSelection,
        SaveScope.SelectedGroup => CurrentPage?.Group is not null && Groups.Count > 1,
        _ => HasPages,
    };

    // ---------------------------------------------------------------- Tarama ayarları / scan settings

    /// <summary>F6 — Tarama ayarları kartı / scan settings card.</summary>
    [RelayCommand(CanExecute = nameof(CanUseWorkspaceShortcuts))]
    private void ToggleScanSettings() => IsScanSettingsOpen = !IsScanSettingsOpen;

    /// <summary>
    /// F2 — Karşılamada yeni tarama; çalışma alanında tara/sayfa ekle (P002'ye kadar devre dışı).
    /// F2 — new scan on the welcome screen; scan/add pages in the workspace (disabled until P002).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanPrimaryScan))]
    private void PrimaryScan()
    {
        if (IsWelcomeVisible)
        {
            NewScan();
        }
        else
        {
            StartScanCommand.Execute(null);
        }
    }

    private bool CanPrimaryScan => IsWelcomeVisible ? CanUseWelcomeShortcuts : CanStartScan;

    // ---------------------------------------------------------------- Karşılamaya dönüş (OI-19) / return home

    /// <summary>
    /// F9 / baykuş: karşılamaya döner; belge ve sayfalar korunur. Tarama sürerken çalışmaz.
    /// F9 / owl: back to the welcome screen keeping the document; blocked while scanning.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanGoHome))]
    private void GoHome() => IsWelcomeVisible = true;

    private bool CanGoHome => !IsWelcomeVisible && !IsAnyDialogOpen && !IsBusyScanning && !IsBusy;

    /// <summary>Karşılamada "Belgeye devam et" / "Continue document" on the welcome screen.</summary>
    [RelayCommand(CanExecute = nameof(CanContinueDocument))]
    private void ContinueDocument()
    {
        _pendingImport = null;
        IsNewDocumentConfirmOpen = false;
        IsDiscardConfirmOpen = false;
        IsWelcomeVisible = false;
    }

    private bool CanContinueDocument => IsWelcomeVisible && HasPages && !IsOnboardingVisible
                                        && !IsSettingsOpen && !IsAboutOpen && !IsSupportOpen && !IsBusyScanning && !IsBusy;

    /// <summary>Kaydedilmemiş belge sorusunda "Vazgeç" / "Cancel" in the unsaved-document question.</summary>
    [RelayCommand]
    private void CancelNewDocument()
    {
        IsNewDocumentConfirmOpen = false;
        IsDiscardConfirmOpen = false;
        _pendingImport = null;
    }

    /// <summary>"Kaydetmeden kapat…" ikinci onayı açar; tek tıkla belge silinmez.</summary>
    [RelayCommand]
    private void RequestDiscard()
    {
        IsNewDocumentConfirmOpen = false;
        IsDiscardConfirmOpen = true;
    }

    /// <summary>İkinci onaydan "Geri dön" / back from the second confirmation.</summary>
    [RelayCommand]
    private void CancelDiscard()
    {
        IsDiscardConfirmOpen = false;
        IsNewDocumentConfirmOpen = true;
    }

    /// <summary>
    /// "Evet, kaydetmeden kapat": belge kapatılır, boş çalışma alanı açılır ve (tarayıcı hazırsa) istenen yeni
    /// tarama başlar. Yalnızca iki ayrı onaydan sonra.
    /// Closes the document, opens an empty workspace and starts the requested scan; only after two confirmations.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsDiscardConfirmOpen))]
    private void ConfirmDiscard()
    {
        IsDiscardConfirmOpen = false;
        IsNewDocumentConfirmOpen = false;
        CloseDocument();
        _ = ContinuePendingAsync();
    }

    public string SaveThenNewToolTip => IsPdfExportAvailable
        ? Localizer.Instance["Confirm_SaveThenNew"]
        : Localizer.Instance.Format("NotAvailable_Format", Localizer.Instance["Confirm_SaveThenNew"], ExportPhase);

    partial void OnIsDiscardConfirmOpenChanged(bool value) => ConfirmDiscardCommand.NotifyCanExecuteChanged();

    // ---------------------------------------------------------------- Esc

    /// <summary>
    /// Esc: en üstteki katmanı kapatır (onay → iletişim kutusu → ayar kartı → ızgara → seçim). Belgeyi asla silmez.
    /// Esc closes the topmost layer (confirm → dialog → settings card → grid → selection); never deletes.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanEscape))]
    private void Escape()
    {
        if (IsPasswordPromptOpen)
        {
            // İçe aktarma sürerken yalnızca bu dosyanın parola isteği kapanır; diğer dosyalar etkilenmez.
            // Closes only this file's password request while import keeps running; other files are unaffected.
            CancelPasswordPrompt();
        }
        else if (IsBusy && !IsAnyDialogOpen)
        {
            // Esc süren kaydetme/içe aktarma/yazdırmayı güvenle durdurur / cancels the running document operation
            CancelBusy();
        }
        else if (IsRecoveryOpen)
        {
            LaterRecovery();
        }
        else if (IsOverwriteConfirmOpen)
        {
            CancelOverwrite();
        }
        else if (IsPrintDialogOpen)
        {
            CancelPrint();
        }
        else if (IsEditorOpen)
        {
            CancelEditor();
        }
        else if (IsManualDuplexOpen)
        {
            CancelManualDuplex();
        }
        else if (IsOcrLanguagesOpen)
        {
            CloseOcrLanguages();
        }
        else if (IsBarcodeOpen)
        {
            CloseBarcode();
        }
        else if (IsPageSplitOpen)
        {
            ClosePageSplit();
        }
        else if (IsImageCombineOpen)
        {
            CloseImageCombine();
        }
        else if (IsEnhanceDialogOpen)
        {
            CancelEnhance();
        }
        else if (IsBlankConfirmOpen)
        {
            CancelBlankPages();
        }
        else if (IsLossConfirmOpen)
        {
            CancelLoss();
        }
        else if (IsClearConfirmOpen)
        {
            IsClearConfirmOpen = false;
        }
        else if (IsRecognizeTextOpen)
        {
            CloseRecognizeText();
        }
        else if (IsTableOpen)
        {
            CloseTable();
        }
        else if (IsScanInProgress && !IsAnyDialogOpen)
        {
            // Esc taramayı güvenle durdurur; alınan sayfalar korunur / Esc cancels the scan, pages are kept
            CancelScan();
        }
        else if (IsExitConfirmOpen)
        {
            IsExitConfirmOpen = false;
        }
        else if (IsDiscardConfirmOpen)
        {
            CancelDiscard();
        }
        else if (IsNewDocumentConfirmOpen)
        {
            CancelNewDocument();
        }
        else if (IsSettingsOpen || IsAboutOpen || IsSupportOpen)
        {
            CloseDialog();
        }
        else if (IsScanSettingsOpen)
        {
            IsScanSettingsOpen = false;
        }
        else if (IsGridVisible)
        {
            IsGridVisible = false;
        }
        else if (HasScanMessage)
        {
            DismissScanMessage();
        }
        else if (HasSelection && !IsWelcomeVisible)
        {
            SelectedPages.Clear();
        }
    }

    private bool CanEscape => IsBusy || IsScanInProgress || IsAnyDialogOpen || IsScanSettingsOpen || IsGridVisible
                              || HasScanMessage || (HasSelection && !IsWelcomeVisible);

    // ---------------------------------------------------------------- Kısayollar / shortcuts

    private bool CanUseWorkspaceShortcuts => !IsWelcomeVisible && !IsAnyDialogOpen;

    private bool CanUseWorkspaceWithPages => CanUseWorkspaceShortcuts && HasPages;

    /// <summary>Merkezi kısayol tablosundaki eyleme karşılık gelen komut / command for a shortcut action.</summary>
    public ICommand CommandFor(ShortcutAction action) => action switch
    {
        ShortcutAction.Scan => PrimaryScanCommand,
        ShortcutAction.ImportFiles => ImportFilesCommand,
        ShortcutAction.RefreshScanners => RefreshScannersCommand,
        ShortcutAction.ScanSettings => ToggleScanSettingsCommand,
        ShortcutAction.Shelf => ToggleThumbnailPanelCommand,
        ShortcutAction.SavePdf => SavePdfCommand,
        ShortcutAction.Home => GoHomeCommand,
        ShortcutAction.Cancel => EscapeCommand,
        ShortcutAction.PreviousPage => PreviousPageCommand,
        ShortcutAction.NextPage => NextPageCommand,
        ShortcutAction.Undo => UndoCommand,
        ShortcutAction.Redo => RedoCommand,
        ShortcutAction.DeletePages => DeletePagesCommand,
        ShortcutAction.SelectAll => SelectAllCommand,
        ShortcutAction.RotateRight => RotateRightCommand,
        ShortcutAction.RotateLeft => RotateLeftCommand,
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    // ---------------------------------------------------------------- Belgeyi kapatma / closing the document

    private void CloseDocument()
    {
        ClearHistory();
        ClearPages();
        _document.Reset();
        _documentName = null;
        IsDemoContent = false;
        NotifyDocumentText();
    }

    /// <summary>Yeni tarama grubu oluşturur (P002 tarama motoru ve demo yükleyici kullanır).</summary>
    private ScanGroupViewModel CreateGroup(string? label = null)
    {
        var group = new ScanGroupViewModel(_nextGroupNumber++, RebuildShelfRows, label);
        Groups.Add(group);
        return group;
    }

    private void AddPage(ScanGroupViewModel group, PageItemViewModel page)
    {
        _knownPages.Add(page);
        page.Group = group;
        group.Pages.Add(page);
        Pages.Add(page);
    }

    private static Bitmap DecodeThumbnail(string path)
    {
        using var stream = File.OpenRead(path);
        return Bitmap.DecodeToWidth(stream, ThumbnailSizing.Current);
    }
}

/// <summary>Raf veya ızgaradaki tek hücre / one cell on the shelf or grid.</summary>
public sealed record ShelfCell(PageItemViewModel Page, double ThumbWidth, double ThumbHeight);
