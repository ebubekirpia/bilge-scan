using Avalonia.Media.Imaging;
using BilgeScan.App.Localization;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Scanning;
using BilgeScan.Infrastructure.Export;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Gerçek tarama akışı (P002): cihaz algılama (F4), son kullanılan cihaz, yetenek tabanlı ayarlar, F2 ile tarama,
/// Esc/İptal, sayfaların canlı olarak rafa eklenmesi, her taramanın ayrı grup olması ve hata yönetimi.
/// Kurallar: aynı anda tek tarama; arayüz donmaz (tarama ve küçük resim üretimi arka planda); iptal veya hatada
/// alınmış sayfalar korunur; sürücü gerçek ilerleme vermiyorsa yüzde gösterilmez (D-039); sahte cihaz/sayfa yok.
/// Real scan flow (P002). One scan at a time; the UI never blocks; received pages survive cancel and errors.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Cihaz listeleme süre sınırları / per-driver discovery timeouts.</summary>
    private static readonly TimeSpan _localDiscoveryTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _networkDiscoveryTimeout = TimeSpan.FromSeconds(8);

    private readonly IScannerService? _scanner;
    private readonly Action<string>? _deletePageFile;
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _detectCts;
    private ScanGroupViewModel? _currentScanGroup;

    /// <summary>
    /// P018A: bu taramanın başında seçili profilden alınan anlık görüntü; tarama sürerken profil değişse de (değişemez
    /// zaten) veya kullanıcı ayarları elle değiştirse de bu taramanın sayfalarını etkilemeye devam eder.
    /// Snapshot of the active profile's auto-processing options taken once at scan start — not re-read mid-scan, so a
    /// later profile/manual change can never leak into pages already decided by this scan.
    /// </summary>
    private EnhanceOptions? _scanAutoEnhance;
    private bool _scanAutoBlank;
    private readonly List<PageItemViewModel> _autoBlankCandidates = [];
    private int _autoEnhanceFailed;
    private bool _autoProcessingUnavailable;

    /// <summary>
    /// Otomatik kaydetme için tarama BAŞLARKEN alınan anlık görüntü (P018B); tarama sürerken profil/ayar değişse
    /// bile bu tarama bu seçeneklerle değerlendirilir. Snapshot of autosave options taken when the scan starts;
    /// later profile or setting changes never retroactively affect this run.
    /// </summary>
    private AutosavePending? _pendingAutosave;

    private sealed record AutosavePending(AutosaveOptions Options, PdfExportOptions PdfOptions, int JpegQuality);

    /// <summary>Tarayıcılar aranıyor mu? / is discovery running?</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadyTitle), nameof(ReadyBody), nameof(ScannerPillText))]
    private bool _isDetecting;

    /// <summary>Bu taramada alınan sayfa sayısı / pages received in the current scan.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScannedCountText))]
    private int _scannedCount;

    /// <summary>Sürücü gerçek ilerleme bildirdi mi? Bildirmediyse belirsiz çubuk. / real progress known?</summary>
    [ObservableProperty]
    private bool _hasRealProgress;

    [ObservableProperty]
    private double _scanProgressValue;

    /// <summary>Tarama sonucu/hata bandı / scan result or error banner.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScanMessage))]
    private string? _scanMessageTitle;

    [ObservableProperty]
    private string? _scanMessageBody;

    [ObservableProperty]
    private bool _isScanMessageError;

    /// <summary>Uygulamadan çıkış onayı (kaydedilmemiş sayfalar) / exit confirmation.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen), nameof(ExitBodyText))]
    private bool _isExitConfirmOpen;

    /// <summary>Kullanıcı çıkışı onayladığında pencere kapanır / raised when the user confirms exit.</summary>
    public event EventHandler? ExitConfirmed;

    public bool HasScanMessage => ScanMessageTitle is not null;

    /// <summary>Etkin taramada iptal istendi mi? / was cancellation requested for the running scan?</summary>
    public bool ScanCancelRequested => _scanCts?.IsCancellationRequested == true;

    /// <summary>
    /// İptal istendi, sürücü henüz durmadı. Bazı WIA sürücüleri (ör. Brother DCP-1510) iptali kafa geçişi bitene
    /// kadar uygulamaz; bu sürede kullanıcıya isteğin alındığı gösterilir.
    /// Cancel requested but the driver has not stopped yet (some WIA drivers finish the head pass first).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScanningTitle))]
    private bool _isCancellingScan;

    /// <summary>Tarama çubuğu başlığı / scan dock title.</summary>
    public string ScanningTitle => Localizer.Instance[IsCancellingScan ? "Ws_Cancelling" : "Ws_Scanning"];

    public string ScannedCountText => Localizer.Instance.Format("Ws_ScannedCount_Format", ScannedCount);

    /// <summary>Son bilinen tarayıcı durumu / last known scanner status.</summary>
    public ScannerStatus DeviceStatus => Welcome.Scanner.Status;

    private string ScannerStatusKey => DeviceStatus switch
    {
        _ when _scanner is null => "Scanner_NotAvailable",
        ScannerStatus.Searching => "Ws_Searching",
        ScannerStatus.NotFound => "Ws_NotFoundTitle",
        _ => "Ws_NoScanner",
    };

    /// <summary>Tarama çubuğundaki cihaz hapı / device pill in the scan dock.</summary>
    public string ScannerPillText => ScanPanel.SelectedDevice?.DisplayName ?? Localizer.Instance[ScannerStatusKey];

    public bool IsScannerPillReady => ScanPanel.SelectedDevice is not null && !IsDetecting;

    public bool IsScannerPillSearching => IsDetecting;

    public bool CanPickScanner => ScanPanel.Devices.Count > 0 && !IsScanInProgress;

    /// <summary>Boş çalışma alanı başlığı / empty workspace title.</summary>
    public string ReadyTitle => Localizer.Instance[
        IsScanInProgress ? (IsCancellingScan ? "Ws_Cancelling" : "Ws_Scanning")
        : _scanner is null || (!IsDetecting && ScanPanel.SelectedDevice is null && DeviceStatus == ScannerStatus.NotFound)
            ? "Ws_NotFoundTitle"
            : "Ws_ReadyTitle"];

    public string ReadyBody
    {
        get
        {
            var loc = Localizer.Instance;
            if (_scanner is null)
            {
                return loc["Ws_NotAvailableBody"];
            }

            if (IsScanInProgress)
            {
                // İlk sayfa gelene kadar boş sahne "hazır" demez / the empty stage never says "ready" mid-scan
                return IsCancellingScan
                    ? loc["Ws_CancellingBody"]
                    : loc.Format("Ws_ScanningBody_Format", ScanPanel.SelectedDevice?.Name ?? string.Empty);
            }

            if (IsDetecting)
            {
                return loc["Ws_Searching"];
            }

            if (ScanPanel.SelectedDevice is not { } device)
            {
                return loc["Ws_NotFoundBody"];
            }

            // Yalnızca cihazın gerçekten sunduğu kaynak önerilir (ör. Brother DCP-1510: yalnızca cam)
            var caps = ScanPanel.Capabilities;
            var glass = caps is null || caps.Supports(PaperSourceKind.Flatbed);
            var feeder = caps is null || caps.Supports(PaperSourceKind.Feeder) || caps.Supports(PaperSourceKind.Duplex);
            return loc.Format(glass && !feeder ? "Ws_ReadyDeviceGlass_Format"
                : feeder && !glass ? "Ws_ReadyDeviceFeeder_Format"
                : "Ws_ReadyDevice_Format", device.Name);
        }
    }

    public string ScanToolTip
    {
        get
        {
            var loc = Localizer.Instance;
            if (_scanner is null)
            {
                return loc["Scanner_NotAvailable"];
            }

            if (IsScanInProgress)
            {
                return loc["Ws_ScanBusyTip"];
            }

            return ScanPanel.SelectedDevice is null ? loc["Ws_ScanNoDeviceTip"] : loc["Ws_ScanTip"];
        }
    }

    public string ExitBodyText => Localizer.Instance.Format("Exit_Body_Format", Pages.Count(p => !p.IsDemo), DocumentTitle);

    // ---------------------------------------------------------------- Cihaz algılama / discovery

    /// <summary>
    /// Uygulama açılınca ve F4 ile çağrılır. Tüm sürücüler paralel taranır; son kullanılan cihaz bulunursa seçilir.
    /// Called at startup and on F4. All drivers are queried in parallel; the last-used device is preselected.
    /// </summary>
    public async Task RefreshDevicesAsync()
    {
        if (_scanner is null)
        {
            Welcome.SetScannerState(ScannerState.NotAvailable);
            return;
        }

        if (IsDetecting || IsScanInProgress)
        {
            return;
        }

        _detectCts?.Dispose();
        _detectCts = new CancellationTokenSource();
        var token = _detectCts.Token;
        IsDetecting = true;
        Welcome.SetScannerState(new ScannerState(ScannerStatus.Searching));
        NotifyScannerText();
        try
        {
            var tasks = _scanner.SupportedDrivers.Where(ScanDiscoveryOptions.IsDriverEnabled).Select(d => ListDriverAsync(_scanner, d, token)).ToList();
            var lists = await Task.WhenAll(tasks).ConfigureAwait(true);
            var devices = lists.SelectMany(l => l).ToList();
            var last = _settings.LastScanSettings;

            // Otomatik keşif bir kullanıcı eylemi DEĞİLDİR: son kullanılan cihazı geri yüklemek otomatik
            // kaydetme niyetini bozmaz (P018B bulgusu #2 — "açılış keşfi uygulanmamış bir profili kazara
            // kurmamalı" ile aynı mantık, ters yönde: keşif kendiliğinden hiçbir niyeti de BOZMAMALI).
            // Discovery is not a user action: restoring the last-used device never breaks autosave intent.
            _applyingProfile = true;
            try
            {
                ScanPanel.SetDevices(devices, last?.DeviceId, last?.Driver);
                if (ScanPanel.SelectedDevice is { } selected)
                {
                    Welcome.SetScannerState(new ScannerState(ScannerStatus.Ready, selected.DisplayName));
                    await LoadCapabilitiesAsync(selected, token).ConfigureAwait(true);
                }
                else
                {
                    ScanPanel.ApplyCapabilities(null);
                    Welcome.SetDuplexSupport(null);
                    Welcome.SetScannerState(new ScannerState(ScannerStatus.NotFound));
                }
            }
            finally
            {
                _applyingProfile = false;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Kapanışta iptal / cancelled on shutdown
        }
        finally
        {
            IsDetecting = false;
            NotifyScannerText();
        }
    }

    private static async Task<IReadOnlyList<ScanDeviceInfo>> ListDriverAsync(
        IScannerService scanner, ScanDriverKind driver, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(driver == ScanDriverKind.Escl ? _networkDiscoveryTimeout : _localDiscoveryTimeout);
        try
        {
            // ayrı iş parçacığında başlar: tarayıcı sürücüsünün eşzamanlı ön işleri arayüzü bekletmez
            return await Task.Run(() => scanner.GetDevicesAsync(driver, timeout.Token), timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ScanFailedException or OperationCanceledException)
        {
            // Bir sürücünün hatası diğerlerini engellemez / one driver failing never blocks the others
            token.ThrowIfCancellationRequested();
            return [];
        }
    }

    private async Task LoadCapabilitiesAsync(ScanDeviceInfo device, CancellationToken token)
    {
        if (_scanner is null)
        {
            return;
        }

        ScanDeviceCapabilities? caps = null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(_localDiscoveryTimeout);
            caps = await _scanner.GetCapabilitiesAsync(device, timeout.Token).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is ScanFailedException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();

            // Yetenek okunamadı: bilinmiyor; hiçbir seçenek "destekleniyor" diye işaretlenmez
        }

        if (ScanPanel.SelectedDevice == device)
        {
            ScanPanel.ApplyCapabilities(caps);
            Welcome.SetDuplexSupport(caps?.Supports(PaperSourceKind.Duplex));
            OnPropertyChanged(nameof(ReadyBody));
        }
    }

    /// <summary>Kullanıcı başka cihaz seçince yetenekler yeniden okunur / reload capabilities on device change.</summary>
    private void OnSelectedDeviceChanged(ScanDeviceInfo? device)
    {
        NotifyScannerText();
        if (device is null || IsDetecting)
        {
            return;
        }

        Welcome.SetScannerState(new ScannerState(ScannerStatus.Ready, device.DisplayName));
        _ = LoadCapabilitiesAsync(device, CancellationToken.None);
    }

    private void NotifyScannerText()
    {
        OnPropertyChanged(nameof(ScannerPillText));
        OnPropertyChanged(nameof(ScannerPillToolTip));
        OnPropertyChanged(nameof(IsScannerPillReady));
        OnPropertyChanged(nameof(IsScannerPillSearching));
        OnPropertyChanged(nameof(CanPickScanner));
        OnPropertyChanged(nameof(ReadyTitle));
        OnPropertyChanged(nameof(ReadyBody));
        OnPropertyChanged(nameof(ScanToolTip));
        OnPropertyChanged(nameof(IsScanAvailable));
        OnPropertyChanged(nameof(DeviceStatus));
        OnPropertyChanged(nameof(DeviceScanLabel));
        OnPropertyChanged(nameof(DeviceScanToolTip));
        RefreshCommandStates();
    }

    // ---------------------------------------------------------------- Tarama / scanning

    /// <summary>
    /// Cihaz gerçekten hazır mı (çalışma alanı/karşılama ayrımı olmadan)? Karşılama kökenli taramanın
    /// karşılamada kalıp kalmayacağına karar vermek için kullanılır (P009B-008).
    /// Is a real device ready, independent of which screen is showing? Used to decide whether a
    /// welcome-origin scan stays on the welcome screen.
    /// </summary>
    private bool IsScanReady => IsScanAvailable && !IsScanInProgress && !IsDetecting && !IsBusy;

    private bool CanStartScan => IsScanReady && CanUseWorkspaceShortcuts;

    /// <summary>F2 / Tara / Sayfa ekle: gerçek taramayı başlatır / starts a real scan.</summary>
    [RelayCommand(CanExecute = nameof(CanStartScan))]
    private Task StartScan() => StartScanAsync();

    /// <summary>Karşılamadan gelen yeni tarama isteği: cihaz hazırsa taramayı hemen başlatır.</summary>
    private void StartScanIfReady()
    {
        if (CanStartScan)
        {
            _ = StartScanAsync();
        }
    }

    /// <summary>Shared welcome-origin scan, including the confirmed new-document path.</summary>
    private void StartNewScanFromWelcome()
    {
        if (IsScanReady)
        {
            _ = StartScanAsync();
        }
        else
        {
            IsWelcomeVisible = false;
        }
    }

    /// <summary>Esc / İptal: taramayı güvenle durdurur; alınmış sayfalar korunur.</summary>
    [RelayCommand(CanExecute = nameof(CanCancelScan))]
    private void CancelScan()
    {
        if (!IsScanInProgress || IsCancellingScan || _scanCts is null)
        {
            return;
        }

        IsCancellingScan = true;
        _scanCts.Cancel();
        NotifyScannerText();
    }

    private bool CanCancelScan => IsScanInProgress && !IsCancellingScan;

    // One physical-looking control: idle starts a new scan, acquisition requests cancellation.
    private bool CanUseDeviceScan => IsWelcomeVisible && (IsScanInProgress ? CanCancelScan : CanUseWelcomeShortcuts);

    [RelayCommand(CanExecute = nameof(CanUseDeviceScan))]
    private void DeviceScan()
    {
        if (!CanUseDeviceScan)
        {
            return;
        }

        if (IsScanInProgress)
        {
            CancelScan();
        }
        else
        {
            NewScan();
        }
    }

    // P009C-008R1: boşta etiket "Yeni tarama" yerine "Taramayı başlat"; yalnızca görünür metin, tarama/iptal
    // komutları ve DeviceScanToolTip'in Welcome_NewScan metni değişmez / idle label reads "Start scanning"
    // instead of "New scan"; only the visible text changes — the scan/cancel commands and
    // DeviceScanToolTip's Welcome_NewScan text are untouched.
    public string DeviceScanLabel => Localizer.Instance[IsCancellingScan ? "Ws_Cancelling" :
        IsScanInProgress ? "Ws_Cancel" : "Welcome_StartScan"];

    public string DeviceScanToolTip => IsScanInProgress
        ? Localizer.Instance["Ws_CancelScanTip"]
        : Localizer.Instance["Welcome_NewScan"];

    internal async Task StartScanAsync()
    {
        if (_scanner is null || ScanPanel.SelectedDevice is null || IsScanInProgress)
        {
            return;
        }

        var settings = ScanPanel.CurrentSettings;
        var device = ScanPanel.SelectedDevice;
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        var token = _scanCts.Token;
        // Yeni tarama geri alma geçmişini kapatır; önceki sayfalar korunur (D-054)
        ClearHistory();
        _currentScanGroup = null;

        // P018A: yalnızca ŞU AN tam olarak uygulanmış (elle değiştirilmemiş) bir profil seçiliyse onun otomatik
        // eğrilik/kırpma/boş-sayfa ayarları bu taramaya uygulanır; hızlı profil veya elle değişiklik asla başka
        // bir profilin işlemesini miras almaz. Only a profile that is currently applied exactly as saved (not
        // hand-modified / quick-overridden) contributes its auto-processing to this scan.
        var activeProfile = SelectedSavedProfile is { } sp && !IsSelectedProfileModified ? sp : null;
        _scanAutoEnhance = activeProfile is null ? null : AutoEnhanceOptionsFor(activeProfile);
        _scanAutoBlank = activeProfile?.AutoBlankDetect == true;
        _autoBlankCandidates.Clear();
        _autoEnhanceFailed = 0;
        _autoProcessingUnavailable = false;

        // P018B: otomatik kaydetme ayarları da aynı F2 başlangıcında, bağımsız olarak anlık görüntülenir.
        _pendingAutosave = CaptureAutosaveSnapshot();
        ScannedCount = 0;
        HasRealProgress = false;
        ScanProgressValue = 0;
        DismissScanMessage();
        IsScanSettingsOpen = false;
        IsGridVisible = false;
        IsCancellingScan = false;
        SetScanInProgress(true);
        Welcome.SetScannerState(new ScannerState(ScannerStatus.Scanning, device.DisplayName, 1));
        NotifyScannerText();

        // Ignore callbacks queued after completion or from a previous scan.
        var progress = new Progress<ScanProgress>(p =>
        {
            if (IsScanInProgress && _scanCts?.Token == token)
            {
                OnScanProgress(p);
            }
        });
        ScanErrorKind? error = null;
        try
        {
            await foreach (var page in _scanner.ScanAsync(settings, progress, token).ConfigureAwait(true))
            {
                await AddScannedPageAsync(page, token).ConfigureAwait(true);
            }
        }
        catch (ScanFailedException ex)
        {
            error = ex.Kind;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            error = ScanErrorKind.Cancelled;
        }
        finally
        {
            if (token.IsCancellationRequested && error is null)
            {
                error = ScanErrorKind.Cancelled;
            }

            IsCancellingScan = false;
            SetScanInProgress(false);
            Welcome.SetScannerState(new ScannerState(ScannerStatus.Ready, device.DisplayName));
            NotifyScannerText();
        }

        // Keep the scanner scene visible throughout acquisition; preserve partial pages on cancellation/error.
        if (ScannedCount > 0)
        {
            IsWelcomeVisible = false;
        }

        ShowScanResult(error);
        if (_autoEnhanceFailed > 0)
        {
            var note = Localizer.Instance.Format("Profile_AutoEnhanceFailed_Format", _autoEnhanceFailed);
            ScanMessageBody = ScanMessageBody is { Length: > 0 } body ? body + " " + note : note;
        }

        // P018A-R1: profil otomatik işleme istedi ama iyileştirici (hâlâ) yoksa bu sessizce yutulmaz; dürüstçe
        // bildirilir — hiçbir sayfa işlenmemiş gibi davranılmaz, ham sayfalar olduğu gibi kalır.
        if (_autoProcessingUnavailable)
        {
            var note = Localizer.Instance["Profile_AutoEnhanceUnavailable"];
            ScanMessageBody = ScanMessageBody is { Length: > 0 } body ? body + " " + note : note;
        }

        OfferAutoBlankCandidates();

        // Yalnızca bu taramanın tamamı hatasız/iptalsiz bittiyse ve en az bir sayfa geldiyse otomatik kaydedilir;
        // yalnızca bu taramada alınan grubun sayfaları yazılır, önceki/içe aktarılan sayfalar asla. Bu noktada
        // akıllı tarama (eğrilik/kırpma) halihazırda her sayfa için tamamlanmış durumdadır (bkz. AddScannedPageAsync),
        // bu yüzden otomatik kaydetme her zaman son İŞLENMİŞ sayfaları yazar.
        // Only a fully successful scan with at least one page triggers autosave, and only this scan's own group.
        // Smart-scan processing has already completed per page by this point (see AddScannedPageAsync), so autosave
        // always exports the final PROCESSED pages.
        if (error is null && ScannedCount > 0 && _pendingAutosave is { } pending && _currentScanGroup is { } group)
        {
            if (IsBlankConfirmOpen)
            {
                // P018AB-R1: boş-sayfa onayı açıkken otomatik kaydetme ASLA yarışmaz — kullanıcı onayı silme
                // yapabilir (geri alınabilir) ve bu, dışa aktarımla aynı anda çalışırsa tutarsız bir çıktı
                // doğurabilir. Bu taramada otomatik kaydetme atlanır; kullanıcı elle kaydeder.
                // Autosave never races the blank-page confirmation — confirming it can delete pages (undoable),
                // and running that at the same time as an export could produce an inconsistent output. Autosave
                // is skipped for this scan; the user saves manually afterward.
                var note = Localizer.Instance["Autosave_SkippedBlankReview"];
                ScanMessageBody = ScanMessageBody is { Length: > 0 } body ? body + " " + note : note;
            }
            else
            {
                // Bu taramanın görünür uyarıları (bulunamayan boş aday düzeltmesi yok, otomatik işleme
                // başarısız/yok vb.) otomatik kaydetmenin kendi durum mesajıyla EZİLMEZ — ikisi birlikte
                // gösterilir (P018AB-R1 düzeltmesi).
                // This scan's visible warnings are never overwritten by autosave's own status message — both
                // are shown together (P018AB-R1 fix).
                await RunAutosaveAsync(pending, group, ScanMessageBody).ConfigureAwait(true);
            }
        }

        _pendingAutosave = null;
    }

    /// <summary>
    /// P018A: bu taramada otomatik bulunan boş sayfa adaylarını, var olan boş-sayfa onay penceresiyle (silmez,
    /// yalnızca gözden geçirip seçmeyi sağlar) kullanıcıya gösterir. Önceki gruplara ve bu taramadan kalkmış
    /// (silinmiş/değiştirilmiş) sayfalara dokunmaz.
    /// Surfaces this scan's auto-detected blank candidates via the existing (non-destructive) blank-page review
    /// dialog; never touches earlier groups or pages no longer in the document.
    /// </summary>
    private void OfferAutoBlankCandidates()
    {
        var pages = _autoBlankCandidates.Where(Pages.Contains).ToList();
        _autoBlankCandidates.Clear();
        if (pages.Count == 0 || IsAnyDialogOpen)
        {
            return;
        }

        var loc = Localizer.Instance;
        _blankPages = pages;
        var numbers = string.Join(", ", pages.Select(p => Pages.IndexOf(p) + 1));
        BlankBodyText = loc.Format("Blank_Body_Format", pages.Count, numbers);
        IsBlankConfirmOpen = true;
    }

    /// <summary>Profilin otomatik eğrilik/kırpma seçenekleri; hiçbiri açık değilse null (işlem yapılmaz).</summary>
    private static EnhanceOptions? AutoEnhanceOptionsFor(ScanProfile profile)
    {
        if (!profile.AutoDeskew && !profile.AutoCrop)
        {
            return null;
        }

        var options = new EnhanceOptions(Deskew: profile.AutoDeskew, AutoCrop: profile.AutoCrop).Normalize();
        return options.IsNoOp ? null : options;
    }

    /// <summary>
    /// P018A: tek bir yeni taranan sayfaya bu taramanın anlık görüntüsündeki (bkz. <see cref="_scanAutoEnhance"/>)
    /// otomatik işlemleri uygular. Sıralıdır (bir sonraki sayfa alınmadan önce biter), UI thread'ini bloke etmez
    /// (iyileştirici kendi arka plan görevini kullanır) ve iptal ile kesintisiz durur. Boş sayfa kontrolü, iyileştirme
    /// uygulanmadan ÖNCEki özgün görüntü üzerinde ve elle akıştan AYRI, tutucu bir yolla (IsBlankCandidateAsync)
    /// yapılır. Hata olursa ham sayfa dokunulmamış kalır (yıkıcı değildir); profil otomatik işleme istedi ama
    /// iyileştirici yoksa durum sessizce yutulmaz, dürüstçe bildirilir. Sonucu tanımlamak için ASLA CurrentPage/odak
    /// kullanılmaz — <see cref="ReplacePages"/>'in döndürdüğü eşleme doğrudan kullanılır (R1 düzeltmesi).
    /// Özgün (ham) görüntünün kalıcı başvurusu <see cref="PageItemViewModel.OriginalImagePath"/> alanında, geri
    /// alma geçmişinden bağımsız olarak taşınır; kaynak dosyaya asla yazılmaz.
    /// Applies this scan's snapshotted auto-processing to one newly scanned page: sequential, off the UI thread,
    /// cancellable, and never destructive — on failure the raw page is left untouched, a missing enhancer is
    /// reported honestly, and the replacement result is identified from the map <see cref="ReplacePages"/> returns
    /// rather than CurrentPage/focus (the R1 fix). The raw file's durable reference survives independently of undo.
    /// </summary>
    private async Task ApplySmartScanAsync(PageItemViewModel page, bool rawJournaled, CancellationToken token)
    {
        if (page.VectorPdfPath is not null || (!_scanAutoBlank && _scanAutoEnhance is null))
        {
            return;
        }

        if (_documents?.Enhancer is not { } enhancer)
        {
            _autoProcessingUnavailable = true;
            return;
        }

        var isBlank = false;
        if (_scanAutoBlank)
        {
            try
            {
                isBlank = await enhancer.IsBlankCandidateAsync(page.ImagePath, token).ConfigureAwait(true);
            }
            catch (EnhanceFailedException)
            {
                // Okunamayan sayfa "boş" sayılmaz / an unreadable page is never treated as blank
                isBlank = false;
            }
        }

        var finalPage = page;
        if (_scanAutoEnhance is { } options && Pages.Contains(page) && !rawJournaled)
        {
            // P018AB-R1: ham sayfanın kalıcı kaydı başarısız oldu — düzeltme hiç denenmez, ham sayfa olduğu
            // gibi kalır ve durum dürüstçe bildirilir (boş-aday tespiti zararsız olduğundan zaten tamamlandı).
            // The raw page's durable commit failed — correction is never attempted, the raw page is kept
            // as-is, and the limitation is reported honestly (blank-candidate detection is nondestructive and
            // already ran above).
            _autoEnhanceFailed++;
        }
        else if (_scanAutoEnhance is { } enhanceOptions && Pages.Contains(page))
        {
            try
            {
                // P018A-R2: sonuç, kayıtta açıkça bağlanmadan kurtarma yedek taramasında bağımsız bir sayfa olarak
                // ASLA fark edilmeyecek bir dosyaya yazılır (çökme güvenliği, bkz. EnhanceForAutoCorrectionAsync).
                var image = await enhancer.EnhanceForAutoCorrectionAsync(page.ImagePath, page.Dpi, enhanceOptions, token)
                    .ConfigureAwait(true);
                if (!Pages.Contains(page))
                {
                    // Sayfa beklerken (silindi/değişti): üretilen dosya hemen temizlenir, orijinale dokunulmaz
                    _deletePageFile?.Invoke(image.Path);
                }
                else
                {
                    var produced = new List<(PageItemViewModel Old, EnhancedImage Image)> { (page, image) };
                    if (ReplacePages(produced, trackOriginal: true) is { } map && map.TryGetValue(page, out var replaced))
                    {
                        // Çökme/elektrik kesintisi penceresini en aza indirir: bir sonraki periyodik yazımı
                        // beklemeden, düzeltilmiş sayfa ve özgün başvurusu hemen günlüğe (kurtarma kaydına) yazılır.
                        // Shrinks the crash/power-loss window: journals the corrected page and its original
                        // reference right away instead of waiting for the next periodic tick.
                        if (FlushJournal())
                        {
                            finalPage = replaced;
                        }
                        else
                        {
                            // P018A-R2: kalıcı kayıt başarısız oldu — düzeltme "güvenle kaydedildi" sayılamaz; bu
                            // adım sessizce geri alınır, ham sayfa korunur ve durum dürüstçe bildirilir (fail closed).
                            // The durable write failed — the correction cannot be treated as safely committed; the
                            // step is silently reverted, the raw page is kept, and the limitation is reported honestly.
                            RevertLastUnjournaledStep();
                            _autoEnhanceFailed++;
                        }
                    }
                }
            }
            catch (EnhanceFailedException)
            {
                _autoEnhanceFailed++;
                // Hata: ham sayfa olduğu gibi kalır, yıkıcı bir şey yapılmaz / failure leaves the raw page untouched
            }
        }

        if (isBlank && Pages.Contains(finalPage))
        {
            finalPage.IsBlankCandidate = true;
            _autoBlankCandidates.Add(finalPage);
        }
    }

    /// <summary>
    /// Yalnızca bir profil AÇIKÇA ve DAHA SONRA hiçbir manuel/hızlı/cihaz değişikliğiyle bozulmadan uygulandıysa
    /// (<see cref="_activeAutosaveProfileId"/>) ve onun otomatik kaydetmesi açıksa anlık görüntüyü döndürür; aksi
    /// halde null. Ayarların bir profille sadece TESADÜFEN eşleşmesi (<c>MatchesCurrent</c>) burada KULLANILMAZ —
    /// bu, hızlı bir profilin kayıtlı bir profille aynı ayarlara sahip olduğu durumda otomatik kaydetmeyi yanlışlıkla
    /// tetikler. Profil silinmişse <see cref="ProfileById"/> null döner ve anlık görüntü de null olur.
    /// Returns a snapshot only when a profile was EXPLICITLY applied and nothing manual/quick/device-related has
    /// broken that intent since (<see cref="_activeAutosaveProfileId"/>), and its autosave is on; otherwise null.
    /// Settings merely COINCIDING with a profile (structural equality) is deliberately NOT used here — that would
    /// wrongly arm autosave whenever a quick profile happens to match a saved profile's settings. A deleted
    /// profile resolves to null via <see cref="ProfileById"/>, so the snapshot is null too.
    /// </summary>
    private AutosavePending? CaptureAutosaveSnapshot()
    {
        if (_activeAutosaveProfileId is not { } id || ProfileById(id) is not { } profile)
        {
            return null;
        }

        // Savunma derinliği (P018AB-R1): niyet bayrağı doğru tutulsa bile, ayarların profille TAM eşleşmediği
        // veya seçili cihazın artık mevcut olmadığı herhangi bir durumda otomatik kaydetme sessizce devre dışı
        // kalır — niyet bayrağının tek başına güvenilir olmasına bel bağlanmaz.
        // Defense in depth: even if the intent flag were somehow wrong, autosave stays disabled whenever the
        // settings don't exactly match the profile anymore or the selected device isn't actually available —
        // the intent flag alone is never trusted as the sole guard.
        if (!MatchesCurrent(profile) || ScanPanel.SelectedDevice is null)
        {
            return null;
        }

        var autosave = profile.Autosave.Normalize();
        if (!autosave.Enabled)
        {
            return null;
        }

        var pdfOptions = new PdfExportOptions(PdfProfiles.Normalize(profile.PdfQuality),
            profile.Ocr && OcrSupported(Settings.PdfOcrLanguage) ? new OcrOptions(Settings.PdfOcrLanguage) : null);
        return new AutosavePending(autosave, pdfOptions, JpegHighQuality);
    }

    /// <summary>
    /// Birleştirir: önceki görünür uyarı (varsa) yeni gövdenin ÖNÜNE eklenir, hiçbiri diğerini silmez.
    /// Merges: an earlier visible warning (if any) is prepended to the new body — neither one erases the other.
    /// </summary>
    private static string? MergeScanMessageBody(string? priorWarning, string? body) => priorWarning switch
    {
        { Length: > 0 } w => body is { Length: > 0 } b ? w + " " + b : w,
        _ => body,
    };

    private async Task RunAutosaveAsync(AutosavePending pending, ScanGroupViewModel group, string? priorWarning)
    {
        var loc = Localizer.Instance;
        if (_documents?.Exporter is not { } exporter)
        {
            // Dürüst durum: dışa aktarıcı yoksa sessizce atlanmaz, kullanıcıya söylenir (D018B bulgusu #4).
            // Honest status: a missing exporter is never silently skipped — the user is told.
            SetScanMessage(loc.Format("Autosave_Failed_Format", group.Title),
                MergeScanMessageBody(priorWarning, loc["Autosave_NoExporter"]), isError: true);
            return;
        }

        var pages = group.Pages.Select(p => p.ToExportPage()).ToList();
        if (pages.Count == 0)
        {
            return;
        }

        var now = _clock.GetLocalNow();
        AutosaveResult? result = null;
        var error = await RunBusyAsync(loc["Busy_Autosaving"], async (progress, ct) =>
            result = await AutosaveService.SaveAsync(exporter, pages, pending.Options, pending.PdfOptions,
                pending.JpegQuality, now, progress, ct).ConfigureAwait(false)).ConfigureAwait(true);

        if (error is not null)
        {
            // İptal de dürüstçe bildirilir: taranan sayfalar yayınlanmadan önce otomatik kaydetme durdurulduysa
            // sessizce "başarılı" gibi görünmez (P018AB-R1 düzeltmesi).
            // Cancellation is reported honestly too: if autosave stopped before the pages were published, it
            // never silently reads as success (P018AB-R1 fix).
            if (error == ExportErrorKind.Cancelled)
            {
                SetScanMessage(loc.Format("Autosave_Cancelled_Format", group.Title), priorWarning, isError: false);
            }
            else
            {
                SetScanMessage(loc.Format("Autosave_Failed_Format", group.Title),
                    MergeScanMessageBody(priorWarning, loc["Export_Err_" + error]), isError: true);
            }

            return;
        }

        // Belge/grup ASLA "tamamen kaydedildi" işaretlenmez; kısmi yayınlarda dürüstçe kaç dosyanın yazıldığı
        // ve kaçının eksik kaldığı söylenir — ne sahte başarı ne sessiz tekrar deneme.
        // The document/group is never marked "fully saved"; a partial publish honestly states how many files
        // were written and how many are missing — no false success, no silent retry.
        if (result!.IsPartial)
        {
            SetScanMessage(loc.Format("Autosave_Partial_Format", group.Title, result.SavedPaths.Count, result.TotalExpected),
                MergeScanMessageBody(priorWarning, loc.Format("Autosave_Partial_Body_Format", result.RemainingCount)),
                isError: true);
            return;
        }

        // Birden çok dosya yazıldıysa (ör. JPEG/PNG/TIFF sayfa başına) tek bir dosya adı göstermek yanıltıcıdır;
        // sayı ve klasör dürüstçe gösterilir — belge "tek dosya" gibi görünmez.
        // When multiple files were written (e.g. per-page JPEG/PNG/TIFF), naming just one file would mislead;
        // the count and folder are shown honestly instead — the document never reads as a single file.
        var body = result.SavedPaths.Count > 1
            ? loc.Format("Autosave_Done_Count_Format", result.SavedPaths.Count, Path.GetDirectoryName(result.Path))
            : Path.GetFileName(result.Path);
        ShowOutput(loc.Format("Autosave_Done_Format", group.Title), MergeScanMessageBody(priorWarning, body)!,
            result.Path);
    }

    private void OnScanProgress(ScanProgress p)
    {
        if (p.PageFraction > 0)
        {
            HasRealProgress = true;
            ScanProgressValue = Math.Clamp(p.PageFraction, 0, 1);
        }

        if (ScanPanel.SelectedDevice is { } device)
        {
            Welcome.SetScannerState(new ScannerState(ScannerStatus.Scanning, device.DisplayName, p.PageNumber,
                HasRealProgress ? ScanProgressValue : 0));
        }
    }

    /// <summary>
    /// Taranan sayfayı rafa ekler. Küçük resim arka planda üretilir; tam görüntü yalnızca diskte kalır.
    /// Adds a scanned page; the thumbnail is decoded off the UI thread, the full image stays on disk.
    /// </summary>
    private async Task AddScannedPageAsync(ScannedPage page, CancellationToken token)
    {
        var path = page.ImagePath;
        var thumb = await Task.Run(() => TryDecodeThumbnail(path)).ConfigureAwait(true);
        _currentScanGroup ??= CreateGroup();
        var item = new PageItemViewModel(path, page.PixelWidth, page.PixelHeight, thumb, isDemo: false) { Dpi = page.Dpi };
        AddPage(_currentScanGroup, item);
        AppendAcquiredPageToHistory(_currentScanGroup, item);
        ScannedCount++;


        HasRealProgress = false;
        ScanProgressValue = 0;
        IsDemoContent = Pages.Any(p => p.IsDemo);
        CurrentPage = item;
        RebuildShelfRows();

        // P018A-R2: ham sayfa, düzeltme denemesinden ÖNCE günlüğe yazılır (en iyi çaba): çökme güvenliği için kayıt
        // doğru üstverili ham sayfayı olabildiğince erken anar; başarısız olursa periyodik zamanlayıcı dener.
        // Dönüş değeri BURADA da dikkate alınır (P018AB-R1 düzeltmesi): ham kayıt gerçekten başarısız olduysa,
        // düzeltme hiç denenmez — aksi halde düzeltilmiş sonuç, kurtarmada hâlâ eski/tutarsız bir ham sayfaya
        // bağlanabilirdi.
        // Flushes the raw page before attempting a correction (best-effort): for crash safety the record mentions
        // the correctly-described raw page as early as possible; on failure the periodic timer retries. The result
        // is also honored here (P018AB-R1 fix): if the raw commit genuinely failed, correction is never attempted —
        // otherwise the corrected result could still end up linked to a stale/inconsistent raw page on recovery.
        var rawJournaled = FlushJournal() && Journal is not null && !_disposed && !Pages.Any(p => p.IsDemo);

        // P018A: yalnızca şimdi alınan ham/raster sayfa işlenir; önceki gruplar ve içe aktarılan/vektör sayfalar
        // bu akıştan tamamen bağımsızdır (burada hiç çağrılmazlar).
        await ApplySmartScanAsync(item, rawJournaled, token).ConfigureAwait(true);
    }

    private static Bitmap? TryDecodeThumbnail(string path)
    {
        try
        {
            return DecodeThumbnail(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException)
        {
            return null;
        }
    }

    private void ShowScanResult(ScanErrorKind? error)
    {
        var loc = Localizer.Instance;
        var count = ScannedCount;
        switch (error)
        {
            case null when count > 0:
                SetScanMessage(loc.Format("Scan_Done_Format", count), null, isError: false);
                break;
            case null:
                SetScanMessage(loc["Scan_NoPages"], loc["Scan_NoPages_Body"], isError: true);
                break;
            case ScanErrorKind.Cancelled:
                // Bu taramadan sayfa yoksa "0 sayfa korundu" yazılmaz; önceki sayfalara zaten dokunulmaz.
                SetScanMessage(count > 0 ? loc.Format("Scan_Cancelled_Format", count) : loc["Scan_Cancelled"], null,
                    isError: false);
                break;
            default:
                var kept = count > 0 ? loc.Format("ScanErr_Kept_Format", count) + " " : string.Empty;

                // Sürücü güvenilir devam sunmuyor: kullanıcıdan kâğıt sırasını kontrol etmesi istenir (D-039)
                var advice = count > 0 && error is ScanErrorKind.PaperJam or ScanErrorKind.FeederEmpty
                    or ScanErrorKind.DeviceOffline or ScanErrorKind.DriverError or ScanErrorKind.CoverOpen
                    ? loc["ScanErr_CheckOrder"]
                    : loc["ScanErr_Retry"];
                SetScanMessage(loc["ScanErr_" + error], kept + advice, isError: true);
                break;
        }
    }

    private void SetScanMessage(string title, string? body, bool isError)
    {
        LastOutputPath = null;
        ScanMessageBody = body;
        IsScanMessageError = isError;
        ScanMessageTitle = title;
    }

    [RelayCommand]
    private void DismissScanMessage()
    {
        LastOutputPath = null;
        ScanMessageTitle = null;
        ScanMessageBody = null;
    }

    // ---------------------------------------------------------------- Çıkış / exit

    /// <summary>
    /// Pencere kapanırken çağrılır. Kaydedilmemiş gerçek sayfa varsa kapanış durdurulur ve onay istenir.
    /// Called when the window closes; unsaved real pages require confirmation.
    /// </summary>
    /// <returns>Kapanış devam edebilir mi? / may the window close now?</returns>
    public bool RequestExit()
    {
        if (IsBusy)
        {
            // Süren kaydetme/içe aktarma önce güvenle durdurulur; yarım dosya kalmaz / stop the operation first
            CancelBusy();
            return false;
        }

        if (!IsDocumentDirty || Pages.All(p => p.IsDemo))
        {
            _scanCts?.Cancel();
            return true;
        }

        CloseDialog();
        IsExitConfirmOpen = true;
        return false;
    }

    [RelayCommand]
    private void ConfirmExit()
    {
        IsExitConfirmOpen = false;
        _scanCts?.Cancel();
        ExitConfirmed?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void CancelExit() => IsExitConfirmOpen = false;
}
