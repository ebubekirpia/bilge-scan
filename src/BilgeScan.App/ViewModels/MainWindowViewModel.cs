using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia.Media.Imaging;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Personalization;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Core.Viewing;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Ana pencerenin ViewModel'i: araç çubuğu, sayfalar, önizleme, paneller, iletişim kutuları ve durum çubuğu.
/// Main window view model: toolbar, pages, preview, panels, dialogs and status bar.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable, IPdfPasswordPrompt
{
    /// <summary>
    /// Önizleme görüntüsü en fazla bu genişlikte çözülür (bellek sınırı). Ekranda yakınlaştırma
    /// orijinal piksel boyutuna göre hesaplanır.
    /// Preview bitmaps are decoded to at most this width (memory cap).
    /// </summary>
    public const int PreviewMaxDecodeWidth = 3000;

    private const double ScrollBarAllowance = 16;

    /// <summary>PİA logosuna tıklanınca açılan adres / opened when the PİA logo is clicked.</summary>
    public static readonly Uri PiaWebsite = new("https://piateknoloji.net");

    /// <summary>
    /// Beta geri bildirim adresi (P008A; üyelik gerekmez). Proje sahibinin kararı: projedeki tüm e-posta adresleri ebubekir@piateknoloji.net.
    /// Beta feedback address (no account needed); confirmed by the owner before release.
    /// </summary>
    public const string FeedbackAddress = "ebubekir@piateknoloji.net";

    /// <summary>
    /// Geri bildirim e-posta taslağı: yalnızca sürüm ve Windows sürümü önceden yazılır; belge, dosya, OCR içeriği veya kişisel
    /// bilgi eklenmez. Feedback mailto: only app and OS versions are prefilled; no documents, files or personal data.
    /// </summary>
    public Uri FeedbackUri
    {
        get
        {
            var loc = Localizer.Instance;
            var subject = loc.Format("Feedback_Subject", Info.Version);
            var body = loc.Format("Feedback_Body", Info.Version, Environment.OSVersion.VersionString);
            return new Uri($"mailto:{FeedbackAddress}?subject={Uri.EscapeDataString(subject)}&body={Uri.EscapeDataString(body)}");
        }
    }

    public const string ImportPhase = "P004";
    public const string ScannerPhase = "P002";

    private readonly Action<AppSettings> _saveSettings;
    private readonly Func<AppSettings, bool>? _saveRestoredSettings;
    private readonly Func<Uri, Task<bool>>? _openUri;
    private readonly RelayCommand _unavailable = new(() => { }, () => false);
    private AppSettings _settings;
    private double _viewportWidth;
    private double _viewportHeight;
    private bool _disposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayWidth), nameof(DisplayHeight), nameof(PageIndicatorText), nameof(SelectionText),
        nameof(CurrentPageNumberText))]
    [NotifyCanExecuteChangedFor(nameof(NextPageCommand), nameof(PreviousPageCommand))]
    private PageItemViewModel? _currentPage;

    [ObservableProperty]
    private Bitmap? _previewImage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFitPageMode), nameof(IsFitWidthMode))]
    private ZoomMode _zoomMode = ZoomMode.FitPage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayWidth), nameof(DisplayHeight), nameof(ZoomText))]
    private double _zoomScale = 1.0;

    [ObservableProperty]
    private bool _isThumbnailPanelVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen))]
    [NotifyCanExecuteChangedFor(nameof(NewScanCommand), nameof(ImportFilesCommand), nameof(RefreshScannersCommand))]
    private bool _isSettingsOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen))]
    [NotifyCanExecuteChangedFor(nameof(NewScanCommand), nameof(ImportFilesCommand), nameof(RefreshScannersCommand))]
    private bool _isAboutOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen))]
    [NotifyCanExecuteChangedFor(nameof(NewScanCommand), nameof(ImportFilesCommand), nameof(RefreshScannersCommand))]
    private bool _isSupportOpen;

    [ObservableProperty]
    private bool _isDemoContent;

    [ObservableProperty]
    private OptionItem _selectedThemeOption;

    [ObservableProperty]
    private OptionItem _selectedLanguageOption;

    [ObservableProperty]
    private string? _thirdPartyNotices;

    /// <summary>Karşılama ekranı görünür mü? / Is the welcome screen showing?</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NewScanCommand), nameof(ImportFilesCommand), nameof(RefreshScannersCommand))]
    private bool _isWelcomeVisible = true;

    /// <summary>İlk açılıştaki "Tanışalım mı?" kartı / first-run "Shall we get acquainted?" card.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NewScanCommand), nameof(ImportFilesCommand), nameof(RefreshScannersCommand))]
    private bool _isOnboardingVisible;

    [ObservableProperty]
    private string? _onboardingName;

    /// <summary>Ayarlar penceresindeki hitap adı alanı / display-name field in Settings.</summary>
    [ObservableProperty]
    private string? _editableDisplayName;

    public MainWindowViewModel(AppSettings settings, Action<AppSettings> saveSettings, AppInfo info, PlatformKind platform,
        TimeProvider? clock = null, Func<Uri, Task<bool>>? openUri = null, IScannerService? scanner = null,
        Action<string>? deletePageFile = null, DocumentServices? documents = null, Func<AppSettings, bool>? saveRestoredSettings = null)
    {
        _scanner = scanner;
        _deletePageFile = deletePageFile;
        _documents = documents;
        _clock = clock ?? TimeProvider.System;
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings.Normalize(platform);
        _saveSettings = saveSettings;
        _saveRestoredSettings = saveRestoredSettings;
        _openUri = openUri;
        Info = info;
        Platform = platform;

        _isThumbnailPanelVisible = _settings.IsThumbnailPanelVisible;
        InitializeShortcuts();

        var loc = Localizer.Instance;
        ThemeOptions =
        [
            new OptionItem(ThemePreference.System, () => loc["Theme_System"]),
            new OptionItem(ThemePreference.Light, () => loc["Theme_Light"]),
            new OptionItem(ThemePreference.Dark, () => loc["Theme_Dark"]),
        ];
        LanguageOptions =
        [
            new OptionItem(LanguagePreference.System, () => loc["Language_System"]),
            new OptionItem(LanguagePreference.Turkish, () => loc["Language_Turkish"]),
            new OptionItem(LanguagePreference.English, () => loc["Language_English"]),
        ];
        _selectedThemeOption = ThemeOptions.First(o => Equals(o.Value, _settings.Theme));
        _selectedLanguageOption = LanguageOptions.First(o => Equals(o.Value, _settings.Language));

        ScanPanel = new ScanPanelViewModel(platform, _settings.LastScanSettings!, OnScanSettingsChanged);
        Welcome = new WelcomeViewModel(clock ?? TimeProvider.System, _settings.DisplayName, _settings.LastScanSettings!,
            ApplyQuickProfile);
        _isOnboardingVisible = !_settings.HasCompletedOnboarding;
        // OI-16: açılışta karşılama ekranı (varsayılan) veya doğrudan çalışma alanı; ilk açılış her zaman karşılama
        _isWelcomeVisible = _settings.StartupMode == Core.Settings.StartupMode.Welcome || !_settings.HasCompletedOnboarding;
        _editableDisplayName = _settings.DisplayName;
        Welcome.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(WelcomeViewModel.IsScanAnimating))
            {
                RefreshCommandStates();
            }
            else if (e.PropertyName == nameof(WelcomeViewModel.Profiles) || e.PropertyName is null)
            {
                OnPropertyChanged(nameof(ProfileChipText));
            }
        };

        InitializeWorkspace();
        InitializeStartup();
        InitializeSettingsNav();
        InitializeProfiles();
        InitializeProfileManager();
        ScanPanel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ScanPanelViewModel.SelectedDevice))
            {
                OnSelectedDeviceChanged(ScanPanel.SelectedDevice);
            }
        };
        if (_scanner is null)
        {
            Welcome.SetScannerState(ScannerState.NotAvailable);
        }

        Pages.CollectionChanged += OnPagesChanged;
        SelectedPages.CollectionChanged += (_, _) => OnPropertyChanged(nameof(SelectionText));
        loc.LanguageChanged += OnLanguageChanged;
    }

    public AppInfo Info { get; }

    public PlatformKind Platform { get; }

    public AppSettings Settings => _settings;

    public ScanPanelViewModel ScanPanel { get; }

    public WelcomeViewModel Welcome { get; }

    public ObservableCollection<PageItemViewModel> Pages { get; } = [];

    public ObservableCollection<PageItemViewModel> SelectedPages { get; } = [];

    public IReadOnlyList<OptionItem> ThemeOptions { get; }

    public IReadOnlyList<OptionItem> LanguageOptions { get; }

    public bool HasPages => Pages.Count > 0;

    public bool IsAnyDialogOpen => IsSettingsOpen || IsAboutOpen || IsSupportOpen || IsConfirmOpen;

    private readonly TimeProvider _clock;

    public double ThumbnailPanelWidth => _settings.ThumbnailPanelWidth;

    /// <summary>Raf payı (varsayılan %60) / shelf share of the workspace.</summary>
    public double ThumbnailPanelRatio => _settings.ThumbnailPanelRatio;

    public double DisplayWidth => (CurrentPage?.PixelWidth ?? 0) * ZoomScale;

    public double DisplayHeight => (CurrentPage?.PixelHeight ?? 0) * ZoomScale;

    public string ZoomText => ZoomScale.ToString("P0", Localizer.Instance.Culture);

    public string StatusText => Localizer.Instance[IsDemoContent ? "Status_DemoLoaded" : "Status_Preview"];

    public string PageCountText => Localizer.Instance.Format("Status_Pages_Format", Pages.Count);

    public string SelectionText
    {
        get
        {
            var loc = Localizer.Instance;
            return SelectedPages.Count switch
            {
                0 => loc["Status_NoSelection"],
                1 => loc.Format("Status_Selected_Format", SelectedPages[0].Number),
                _ => loc.Format("Status_Selected_Format", loc.Format("Status_Pages_Format", SelectedPages.Count)),
            };
        }
    }

    public bool IsFitPageMode => ZoomMode == ZoomMode.FitPage;

    public bool IsFitWidthMode => ZoomMode == ZoomMode.FitWidth;

    public string CurrentPageNumberText => CurrentPage?.Number.ToString(Localizer.Instance.Culture) ?? "–";

    public string PageTotalText => $"/ {Pages.Count.ToString(Localizer.Instance.Culture)}";

    public string PageIndicatorText =>
        CurrentPage is null ? string.Empty : $"{CurrentPage.Number} / {Pages.Count}";

    public string VersionText => Info.Version;

    // ---------------------------------------------------------------- Karşılama / welcome

    /// <summary>Kısayollar yalnızca iletişim kutusu, tanışma kartı veya tarama yokken çalışır.</summary>
    private bool CanUseWelcomeShortcuts => IsWelcomeVisible && !IsAnyDialogOpen && !IsOnboardingVisible
                                           && !IsBusyScanning;

    /// <summary>
    /// F2 — Yeni tarama. Açık belgede kaydedilmemiş sayfalar varsa önce sorulur; sayfalar asla sessizce silinmez
    /// (OI-19). Cihaz gerçekten hazırsa karşılama ekranında kalınır: gerçek alım sürerken merkezi cihazda genuine
    /// durum gösterilir; çalışma alanına tarama bitince, en az bir gerçek sayfa alındıysa geçilir (P009B-008). Cihaz hazır
    /// değilse eski davranış korunur: boş çalışma alanı açılır, otomatik tarama başlamaz.
    /// F2 — New scan. If the document has unsaved pages, confirms first. When a real device is ready, the
    /// welcome screen stays up while the genuine acquisition runs; the workspace opens once acquisition finishes with at least one actual page
    /// (P009B-008). Without a ready device, the previous behaviour is kept: an empty workspace opens and
    /// no scan starts.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUseWelcomeShortcuts))]
    private void NewScan()
    {
        if (HasPages && IsDocumentDirty)
        {
            IsNewDocumentConfirmOpen = true;
            return;
        }

        if (HasPages)
        {
            CloseDocument();
        }

        StartNewScanFromWelcome();
    }


    /// <summary>F4 — Tarayıcı listesini yeniler (karşılamada ve çalışma alanında). / Refresh the scanner list.</summary>
    [RelayCommand(CanExecute = nameof(CanRefreshScanners))]
    private Task RefreshScanners() => RefreshDevicesAsync();

    /// <summary>Bu sistemde tarayıcı hizmeti var mı? / is a scanner service available on this system?</summary>
    public bool IsScannerDetectionAvailable => _scanner is not null;

    private bool CanRefreshScanners => IsScannerDetectionAvailable && !IsDetecting && !IsScanInProgress
                                       && !IsAnyDialogOpen && !IsOnboardingVisible;

    public string? ImportToolTip => IsImportAvailable
        ? Localizer.Instance["Import_Tip"]
        : Localizer.Instance.Format("NotAvailable_Format", Localizer.Instance["Welcome_Import"], ImportPhase);

    public string RefreshToolTip => IsScannerDetectionAvailable
        ? Localizer.Instance["Ws_RefreshTip"]
        : Localizer.Instance["Scanner_NotAvailable"];

    public string FooterVersionText => Localizer.Instance.Format("Welcome_Footer_Version_Format", Info.Version);

    /// <summary>
    /// PİA logosu: piateknoloji.net varsayılan tarayıcıda açılır. Bağlantı yoksa uygulama etkilenmez.
    /// PİA logo: opens piateknoloji.net in the default browser. Being offline never affects the app.
    /// </summary>
    [RelayCommand]
    private async Task OpenPiaWebsite()
    {
        if (_openUri is null)
        {
            return;
        }

        try
        {
            await _openUri(PiaWebsite).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                                       or IOException or UnauthorizedAccessException)
        {
            // Tarayıcı açılamazsa sessizce yok sayılır. / Ignored if no browser can be opened.
        }
    }

    /// <summary>Geri bildirim e-postası taslağını varsayılan posta uygulamasında açar / opens a feedback mail draft.</summary>
    [RelayCommand]
    private async Task SendFeedback()
    {
        if (_openUri is null)
        {
            return;
        }

        try
        {
            await _openUri(FeedbackUri).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception
                                       or IOException or UnauthorizedAccessException)
        {
            // Posta uygulaması yoksa adres Hakkında penceresinde görünür / the address is shown in About anyway.
        }
    }

    private void ApplyQuickProfile(QuickProfileKind kind) =>
        ScanPanel.Apply(QuickProfiles.Apply(ScanPanel.CurrentSettings, kind));

    // ---------------------------------------------------------------- Tanışma ve hitap adı / onboarding & name

    /// <summary>"Başlayalım": ad (varsa) yerel ayarlara yazılır. / "Let's begin": saves the optional name locally.</summary>
    [RelayCommand]
    private void CompleteOnboarding() => FinishOnboarding(OnboardingName);

    /// <summary>"Şimdilik atla": ad istenmez, kart bir daha gösterilmez. / Skip: no name, never asked again.</summary>
    [RelayCommand]
    private void SkipOnboarding() => FinishOnboarding(null);

    private void FinishOnboarding(string? name)
    {
        var normalized = DisplayNamePolicy.Normalize(name);
        Persist(_settings with { DisplayName = normalized, HasCompletedOnboarding = true });
        Welcome.DisplayName = normalized;
        EditableDisplayName = normalized;
        OnboardingName = null;
        IsOnboardingVisible = false;
    }

    /// <summary>Ayarlar: adı değiştir. Boş bırakılırsa ad kaldırılır. / Settings: change name; empty removes it.</summary>
    [RelayCommand]
    private void SaveDisplayName() => SetDisplayName(EditableDisplayName);

    /// <summary>Ayarlar: adı tamamen kaldır. / Settings: remove the name entirely.</summary>
    [RelayCommand]
    private void RemoveDisplayName() => SetDisplayName(null);

    private void SetDisplayName(string? name)
    {
        var normalized = DisplayNamePolicy.Normalize(name);
        Persist(_settings with { DisplayName = normalized, HasCompletedOnboarding = true });
        Welcome.DisplayName = normalized;
        EditableDisplayName = normalized;
    }

    // ---------------------------------------------------------------- Panels

    partial void OnIsThumbnailPanelVisibleChanged(bool value) =>
        Persist(_settings with { IsThumbnailPanelVisible = value });

    // ---------------------------------------------------------------- Dialogs

    [RelayCommand]
    private void OpenSettings()
    {
        StartupTrace.Mark("S1-ayarlar-komutu");
        CloseDialog();
        IsSettingsOpen = true;
    }

    [RelayCommand]
    private void OpenAbout()
    {
        CloseDialog();
        ThirdPartyNotices ??= LoadThirdPartyNotices();
        IsAboutOpen = true;
    }

    [RelayCommand]
    private void OpenSupport()
    {
        CloseDialog();
        IsSupportOpen = true;
    }

    /// <summary>İletişim kutularını kapatır; onay soruları "Vazgeç" sayılır (belge korunur).
    /// Closes dialogs; confirmations count as "Cancel" (the document is kept).</summary>
    [RelayCommand]
    private void CloseDialog()
    {
        CancelShortcutCapture();
        CancelSettingsBackupRestore();
        IsSettingsOpen = false;
        IsAboutOpen = false;
        IsSupportOpen = false;
        IsNewDocumentConfirmOpen = false;
        IsDiscardConfirmOpen = false;
        IsExitConfirmOpen = false;
        IsPrintDialogOpen = false;
        IsEnhanceDialogOpen = false;
        if (IsEditorOpen)
        {
            CloseEditor();
        }

        IsBlankConfirmOpen = false;
        _lossAnswer?.TrySetResult(false);
        IsClearConfirmOpen = false;
        IsManualDuplexOpen = false;
        CloseImageCombine();
        ClosePageSplit();
        CloseBarcode();
        CloseOcrLanguages();
        CloseRecognizeText();
        CloseTable();
        _pendingImport = null;
        _overwriteAnswer?.TrySetResult(false);
    }

    partial void OnSelectedThemeOptionChanged(OptionItem value)
    {
        if (value?.Value is ThemePreference theme)
        {
            ThemeManager.Apply(theme);
            Persist(_settings with { Theme = theme });
        }
    }

    partial void OnSelectedLanguageOptionChanged(OptionItem value)
    {
        if (value?.Value is LanguagePreference language)
        {
            Persist(_settings with { Language = language });
            Localizer.Instance.Apply(language);
        }
    }

    private string LoadThirdPartyNotices()
    {
        try
        {
            if (Info.ThirdPartyNoticesPath is { } path && File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Aşağıdaki mesaj gösterilir / fall through to the message below
        }

        return Localizer.Instance["About_ThirdPartyMissing"];
    }

    // ---------------------------------------------------------------- Preview & zoom

    [RelayCommand(CanExecute = nameof(CanUseWorkspaceWithPages))]
    private void ZoomIn() => SetCustomZoom(ZoomCalculator.ZoomIn(ZoomScale));

    [RelayCommand(CanExecute = nameof(CanUseWorkspaceWithPages))]
    private void ZoomOut() => SetCustomZoom(ZoomCalculator.ZoomOut(ZoomScale));

    [RelayCommand(CanExecute = nameof(CanUseWorkspaceWithPages))]
    private void ActualSize() => SetCustomZoom(1.0);

    [RelayCommand(CanExecute = nameof(CanUseWorkspaceWithPages))]
    private void FitPage()
    {
        ZoomMode = ZoomMode.FitPage;
        RecalculateZoom();
    }

    [RelayCommand(CanExecute = nameof(CanUseWorkspaceWithPages))]
    private void FitWidth()
    {
        ZoomMode = ZoomMode.FitWidth;
        RecalculateZoom();
    }

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void NextPage() => ActivatePage(Pages[Pages.IndexOf(CurrentPage!) + 1], toggle: false, extend: false);

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void PreviousPage() => ActivatePage(Pages[Pages.IndexOf(CurrentPage!) - 1], toggle: false, extend: false);

    private bool CanGoNext => CanUseWorkspaceShortcuts && CurrentPage is not null
                                                       && Pages.IndexOf(CurrentPage) < Pages.Count - 1;

    private bool CanGoPrevious => CanUseWorkspaceShortcuts && CurrentPage is not null && Pages.IndexOf(CurrentPage) > 0;

    /// <summary>Önizleme alanının boyutu değişince görünüm çağırır. / Called by the view on resize.</summary>
    public void SetViewport(double width, double height)
    {
        _viewportWidth = width;
        _viewportHeight = height;
        RecalculateZoom();
    }

    private void SetCustomZoom(double scale)
    {
        ZoomMode = ZoomMode.Custom;
        ZoomScale = ZoomCalculator.Clamp(scale);
    }

    private void RecalculateZoom()
    {
        if (CurrentPage is not { } page)
        {
            return;
        }

        ZoomScale = ZoomMode switch
        {
            // Döndürülmüş sayfada görünen boyutlar kullanılır / rotated pages fit by their displayed size
            ZoomMode.FitPage => ZoomCalculator.FitPage(page.DisplayPixelWidth, page.DisplayPixelHeight, _viewportWidth,
                _viewportHeight),
            ZoomMode.FitWidth => ZoomCalculator.FitWidth(page.DisplayPixelWidth, _viewportWidth - ScrollBarAllowance),
            _ => ZoomScale,
        };
    }

    partial void OnCurrentPageChanged(PageItemViewModel? oldValue, PageItemViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsCurrent = false;
        }

        if (newValue is not null)
        {
            newValue.IsCurrent = true;
        }

        GoToPageText = newValue?.Number.ToString(Localizer.Instance.Culture);
        OnPropertyChanged(nameof(PreviewRotation));
        OnPropertyChanged(nameof(ScopeText));
        OnPropertyChanged(nameof(ScopeGroupText));
        var value = newValue;
        var old = PreviewImage;
        PreviewImage = value is null ? null : DecodePreview(value);
        old?.Dispose();
        RecalculateZoom();
    }

    private static Bitmap? DecodePreview(PageItemViewModel page)
    {
        try
        {
            using var stream = File.OpenRead(page.ImagePath);
            return Bitmap.DecodeToWidth(stream, Math.Min(page.PixelWidth, PreviewMaxDecodeWidth));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- Pages

    /// <summary>
    /// YALNIZCA arayüz incelemesi/testleri içindir: sahte sayfaları "DEMO" etiketiyle, isteğe bağlı olarak
    /// tarama gruplarına bölünmüş biçimde yükler. Üretim kodu bu metodu çağırmaz; gerçek sayfalar P002'de
    /// tarayıcıdan gelecektir.
    /// FOR UI REVIEW/TESTS ONLY: loads synthetic pages flagged as demo, optionally split into scan groups.
    /// Production code never calls this.
    /// </summary>
    internal void LoadDemoPages(IReadOnlyList<string> imagePaths, IReadOnlyList<int>? groupSizes = null)
    {
        ArgumentNullException.ThrowIfNull(imagePaths);
        CloseDocument();
        var sizes = groupSizes is { Count: > 0 } ? groupSizes : [imagePaths.Count];
        var index = 0;
        foreach (var size in sizes)
        {
            if (index >= imagePaths.Count)
            {
                break;
            }

            var group = CreateGroup();
            for (var i = 0; i < size && index < imagePaths.Count; i++, index++)
            {
                var path = imagePaths[index];
                // Tam çözünürlüklü görüntü yalnızca boyutu okumak için açılır ve hemen bırakılır.
                // The full image is opened only to read its size and released immediately.
                var (width, height) = ReadPixelSize(path);
                AddPage(group, new PageItemViewModel(path, width, height, DecodeThumbnail(path), isDemo: true) { Dpi = 150 });
            }
        }

        IsDemoContent = Pages.Count > 0;
        CurrentPage = Pages.FirstOrDefault();
        RebuildShelfRows();
    }

    private static (int Width, int Height) ReadPixelSize(string path)
    {
        using var full = new Bitmap(path);
        return (full.PixelSize.Width, full.PixelSize.Height);
    }

    private void ClearPages()
    {
        CurrentPage = null;
        SelectedPages.Clear();
        _selectionAnchor = null;
        IsGridVisible = false;
        foreach (var page in Pages)
        {
            page.Dispose();

            // Belge kapatıldı (iki onaydan sonra): sayfa dosyası diskte birikmez
            DeletePageFiles(page);
        }

        Pages.Clear();
        Groups.Clear();
        _knownPages.Clear();
        _nextGroupNumber = 1;
        SaveScope = SaveScope.AllPages;
    }

    private void OnPagesChanged(object? sender, NotifyCollectionChangedEventArgs? e)
    {
        if (_suspendPageEvents)
        {
            return;
        }

        for (var i = 0; i < Pages.Count; i++)
        {
            Pages[i].Number = i + 1;
        }

        ThumbnailSizing.Update(Pages.Count); // küçük resim bellek bütçesi (OI-38)

        if (Pages.Count > 0)
        {
            _document.MarkChanged(Pages.Count);
        }

        OnPropertyChanged(nameof(HasPages));
        OnPropertyChanged(nameof(PageCountText));
        OnPropertyChanged(nameof(PageIndicatorText));
        OnPropertyChanged(nameof(PageTotalText));
        OnPropertyChanged(nameof(CurrentPageNumberText));
        NotifyDocumentText();
        RefreshCommandStates();
    }

    partial void OnIsDemoContentChanged(bool value) => OnPropertyChanged(nameof(StatusText));

    // ---------------------------------------------------------------- Settings & language

    private void OnScanSettingsChanged(ScanSettings scanSettings)
    {
        // Kasıtlı profil uygulamasının (_applyingProfile) KENDİ ayar değişikliği hariç her ayar değişikliği —
        // manuel, hızlı profil veya cihaz — otomatik kaydetme niyetini anında geçersiz kılar (P018B).
        // Every settings change except a deliberate profile application's own — manual, quick profile or
        // device — invalidates autosave intent immediately.
        if (!_applyingProfile)
        {
            InvalidateAutosaveIntent();
        }

        Persist(_settings with { LastScanSettings = scanSettings });
        Welcome?.SyncScanSettings(scanSettings);
    }

    private void Persist(AppSettings updated)
    {
        if (_restoringSettings)
        {
            return;
        }

        _settings = updated;
        _saveSettings(_settings);
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        foreach (var item in WorkspaceActions)
        {
            item.Refresh();
        }

        foreach (var group in Groups)
        {
            group.RefreshText();
        }

        foreach (var row in ShortcutRows)
        {
            row.Refresh();
        }

        foreach (var option in ThemeOptions.Concat(LanguageOptions).Concat(StartupOptions).Concat(SettingsCategoryOptions))
        {
            option.Refresh();
        }

        foreach (var page in Pages)
        {
            page.RefreshText();
        }

        ScanPanel.RefreshText();
        Welcome.RefreshText();
        foreach (var item in AdditionalOcrLanguages) item.Refresh();
        OnPropertyChanged(nameof(CurrentOcrLanguageText));
        OnPropertyChanged(nameof(OcrLanguageStatus));
        OnPropertyChanged(nameof(OcrLanguageActionText));
        if (IsManualDuplexOpen)
        {
            RefreshDuplexSourceTitles();
        }
        OnPropertyChanged(nameof(ImportToolTip));
        OnPropertyChanged(nameof(RefreshToolTip));
        OnPropertyChanged(nameof(FooterVersionText));
        OnPropertyChanged(nameof(ZoomText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(PageCountText));
        OnPropertyChanged(nameof(SelectionText));
        OnPropertyChanged(nameof(SelectedCountText));
        OnPropertyChanged(nameof(ScopeText));
        OnPropertyChanged(nameof(ScopeSelectedText));
        OnPropertyChanged(nameof(ScopeGroupText));
        OnPropertyChanged(nameof(ProfileChipText));
        NotifyAutomationState();
        OnPropertyChanged(nameof(BrandToolTip));
        OnPropertyChanged(nameof(SaveThenNewToolTip));
        OnPropertyChanged(nameof(ScannedCountText));
        OnPropertyChanged(nameof(ScanningTitle));
        OnPropertyChanged(nameof(ExitBodyText));
        NotifyDocumentText();
        NotifyScannerText();
        ScanPanel.ApplyCapabilities(ScanPanel.Capabilities);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Localizer.Instance.LanguageChanged -= OnLanguageChanged;
        _scanCts?.Cancel();
        _detectCts?.Cancel();
        StopJournal();
        ClearHistory();
        ClearPages();
        PreviewImage?.Dispose();
    }
}
