using System.Collections.ObjectModel;
using BilgeScan.App.Localization;
using BilgeScan.Core.Personalization;
using BilgeScan.Core.Scanning;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Karşılama ekranının görüntü durumu: saate göre selamlama, tarayıcı durumu ve hızlı profiller.
/// Komutlar (F2/F3/F4 vb.) iletişim kutusu durumunu bilen <see cref="MainWindowViewModel"/> içindedir.
/// Display state of the welcome screen: time-based greeting, scanner status and quick profiles.
/// Commands (F2/F3/F4, …) live in <see cref="MainWindowViewModel"/>, which knows about dialogs.
/// </summary>
public sealed partial class WelcomeViewModel : ObservableObject
{
    private readonly TimeProvider _clock;
    private readonly Action<QuickProfileKind> _profileSelected;
    private ScanSettings _scanSettings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GreetingText))]
    private string? _displayName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GreetingText))]
    private GreetingPeriod _period;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusTitle), nameof(StatusDetail), nameof(HasStatusDetail), nameof(NewScanSubtitle),
        nameof(IsStatusReady), nameof(IsStatusBusy), nameof(IsStatusNotFound), nameof(IsStatusScanning),
        nameof(IsScanAnimating), nameof(IsScannerReady), nameof(ProfileNote))]
    private ScannerState _scanner = ScannerState.NotAvailable;

    public WelcomeViewModel(TimeProvider clock, string? displayName, ScanSettings scanSettings,
        Action<QuickProfileKind> profileSelected)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(scanSettings);
        _clock = clock;
        _profileSelected = profileSelected;
        _displayName = DisplayNamePolicy.Normalize(displayName);
        _scanSettings = scanSettings;
        _period = Greeting.PeriodFor(_clock.GetLocalNow());

        Profiles = new ObservableCollection<QuickProfileItemViewModel>(
            QuickProfiles.All.Select(kind => new QuickProfileItemViewModel(kind, SelectProfile)));
        UpdateProfiles();
    }

    // ---------------------------------------------------------------- Selamlama / greeting

    /// <summary>"Günaydın" veya "Günaydın, Ebubekir" / "Good morning" or "Good morning, Ebubekir".</summary>
    public string GreetingText
    {
        get
        {
            var loc = Localizer.Instance;
            var greeting = loc["Welcome_Greeting_" + Period];
            return DisplayName is null ? greeting : loc.Format("Welcome_Greeting_Name_Format", greeting, DisplayName);
        }
    }

    /// <summary>Saati yeniden okur (görünüm dakikada bir çağırır). / Re-reads the clock (the view calls it every minute).</summary>
    public void RefreshGreeting() => Period = Greeting.PeriodFor(_clock.GetLocalNow());

    // ---------------------------------------------------------------- Tarayıcı durumu / scanner status

    public bool IsStatusReady => Scanner.Status == ScannerStatus.Ready;

    public bool IsStatusBusy => Scanner.Status == ScannerStatus.Busy;

    public bool IsStatusNotFound => Scanner.Status == ScannerStatus.NotFound;

    public bool IsStatusScanning => Scanner.Status == ScannerStatus.Scanning;

    /// <summary>Tarama ışığı YALNIZCA gerçek tarama sırasında hareket eder. / The scan beam moves ONLY during a real scan.</summary>
    public bool IsScanAnimating => Scanner.IsScanning;

    public bool IsScannerReady => Scanner.Status == ScannerStatus.Ready && Scanner.HasDevice;

    public string StatusTitle
    {
        get
        {
            var loc = Localizer.Instance;
            return Scanner.Status switch
            {
                ScannerStatus.Searching => loc["Scanner_Searching"],
                ScannerStatus.NotFound => loc["Scanner_NotFound"],
                ScannerStatus.Scanning => loc["Scanner_Scanning"],
                ScannerStatus.Ready or ScannerStatus.Busy when Scanner.HasDevice => Scanner.DeviceName!,
                ScannerStatus.Ready => loc["Scanner_Ready"],
                ScannerStatus.Busy => loc["Scanner_Busy"],
                _ => loc["Scanner_NotAvailable"],
            };
        }
    }

    public string StatusDetail
    {
        get
        {
            var loc = Localizer.Instance;
            return Scanner.Status switch
            {
                ScannerStatus.Ready when Scanner.HasDevice => loc["Scanner_Ready"],
                ScannerStatus.Busy when Scanner.HasDevice => loc["Scanner_Busy"],
                // Sürücü gerçek ilerleme vermiyorsa yüzde gösterilmez (D-039) / no fake percentage
                ScannerStatus.Scanning when Scanner.PageFraction > 0 => loc.Format("Scanner_Scanning_Format",
                    Math.Max(1, Scanner.PageNumber), Math.Clamp(Scanner.PageFraction, 0, 1)),
                ScannerStatus.Scanning => loc.Format("Scanner_ScanningPage_Format", Math.Max(1, Scanner.PageNumber)),
                _ => string.Empty,
            };
        }
    }

    public bool HasStatusDetail => StatusDetail.Length > 0;

    /// <summary>Yeni tarama kartının alt satırı / subtitle of the new-scan card.</summary>
    public string NewScanSubtitle
    {
        get
        {
            var loc = Localizer.Instance;
            return Scanner.Status switch
            {
                ScannerStatus.Searching => loc["Scanner_Searching"],
                ScannerStatus.Ready when Scanner.HasDevice => loc.Format("Scanner_Starts_Format", Scanner.DeviceName),
                ScannerStatus.NotFound => loc["Scanner_NotFound_Hint"],
                ScannerStatus.Busy => loc["Scanner_Busy_Hint"],
                ScannerStatus.Scanning => loc["Scanner_Scanning_Hint"],
                _ => loc["Welcome_NewScan_OpensWorkspace"],
            };
        }
    }

    /// <summary>
    /// Gerçek tarayıcı hizmeti durumu bildirdiğinde çağrılır (P002). P001'de durum hep
    /// <see cref="ScannerStatus.NotAvailable"/> kalır; sahte cihaz gösterilmez.
    /// Called when the real scanner service reports a state (P002). Stays NotAvailable in P001; no fake devices.
    /// </summary>
    public void SetScannerState(ScannerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Scanner = state;
    }

    partial void OnScannerChanged(ScannerState value) => UpdateProfiles();

    // ---------------------------------------------------------------- Hızlı profiller / quick profiles

    public ObservableCollection<QuickProfileItemViewModel> Profiles { get; }

    /// <summary>
    /// Çift taraflı desteği cihazdan öğrenilir. P002 öncesi bilinmez; bu yüzden seçenek etkin gösterilmez.
    /// Duplex support comes from the device. Unknown before P002, so the option is never shown as active.
    /// </summary>
    public bool? DuplexSupported { get; private set; }

    public string ProfileNote => Localizer.Instance[DuplexSupported switch
    {
        false => "Welcome_Duplex_Unsupported",
        true => "Welcome_Duplex_Supported",
        null => "Welcome_Duplex_Unknown",
    }];

    /// <summary>Cihaz özellikleri bilindiğinde çağrılır (P002). / Called once device capabilities are known.</summary>
    public void SetDuplexSupport(bool? supported)
    {
        DuplexSupported = supported;
        OnPropertyChanged(nameof(DuplexSupported));
        OnPropertyChanged(nameof(ProfileNote));
        UpdateProfiles();
    }

    /// <summary>Tarama ayarları başka yerden değişince seçili profili günceller. / Syncs selection with settings.</summary>
    public void SyncScanSettings(ScanSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _scanSettings = settings;
        UpdateProfiles();
    }

    private void SelectProfile(QuickProfileKind kind) => _profileSelected(kind);

    private void UpdateProfiles()
    {
        var resolution = QuickProfiles.MatchResolution(_scanSettings);
        foreach (var item in Profiles)
        {
            if (item.Kind == QuickProfileKind.Duplex)
            {
                item.IsAvailable = DuplexSupported is true;
                item.IsSelected = item.IsAvailable && _scanSettings.PaperSource == PaperSourceKind.Duplex;
                item.ToolTip = DuplexSupported is true ? null : ProfileNote;
            }
            else
            {
                item.IsAvailable = true;
                item.IsSelected = item.Kind == resolution;
                item.ToolTip = null;
            }
        }
    }

    // ---------------------------------------------------------------- Dil / language

    public void RefreshText()
    {
        OnPropertyChanged(nameof(GreetingText));
        OnPropertyChanged(nameof(StatusTitle));
        OnPropertyChanged(nameof(StatusDetail));
        OnPropertyChanged(nameof(HasStatusDetail));
        OnPropertyChanged(nameof(NewScanSubtitle));
        OnPropertyChanged(nameof(ProfileNote));
        foreach (var item in Profiles)
        {
            item.RefreshText();
        }

        UpdateProfiles();
    }
}

/// <summary>Hızlı profil düğmesi / quick profile chip.</summary>
public sealed partial class QuickProfileItemViewModel : ObservableObject
{
    private readonly Action<QuickProfileKind> _select;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SelectCommand))]
    private bool _isAvailable;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private string? _toolTip;

    public QuickProfileItemViewModel(QuickProfileKind kind, Action<QuickProfileKind> select)
    {
        Kind = kind;
        _select = select;
        SelectCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => _select(Kind), () => IsAvailable);
    }

    public QuickProfileKind Kind { get; }

    public string Label => Localizer.Instance["Welcome_Profile_" + Kind];

    public CommunityToolkit.Mvvm.Input.RelayCommand SelectCommand { get; }

    public void RefreshText() => OnPropertyChanged(nameof(Label));
}
