using System.Collections.ObjectModel;
using BilgeScan.App.Localization;
using BilgeScan.Core.Scanning;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Tarama ayarları ve cihaz seçimi (F6 kartı). Cihaz listesi ve yetenekler gerçek tarayıcı hizmetinden gelir;
/// cihazın desteklemediği seçenekler devre dışı görünür. Ayarlar her değişiklikte kalıcı olarak saklanır.
/// Scan settings and device selection; options the device does not support are disabled.
/// </summary>
public sealed partial class ScanPanelViewModel : ObservableObject
{
    public const string DevicePhase = "P002";
    public const string ProfilePhase = "P003";

    private readonly Action<ScanSettings> _settingsChanged;
    private bool _suppressNotify;

    [ObservableProperty]
    private OptionItem _selectedDriver;

    [ObservableProperty]
    private ScanDeviceInfo? _selectedDevice;

    [ObservableProperty]
    private OptionItem _selectedPaperSource;

    [ObservableProperty]
    private OptionItem _selectedDpi;

    [ObservableProperty]
    private OptionItem _selectedColorMode;

    [ObservableProperty]
    private OptionItem _selectedPaperSize;

    [ObservableProperty]
    private OptionItem _selectedProfile;

    [ObservableProperty] private decimal _customDpi = 300;
    [ObservableProperty] private decimal _customWidthMm = 210;
    [ObservableProperty] private decimal _customHeightMm = 297;
    [ObservableProperty] private double _scanBrightness;
    [ObservableProperty] private double _scanContrast;
    [ObservableProperty] private bool _softwareTone = true;

    public bool IsCustomDpi => SelectedDpi?.Value is 0;
    public bool IsCustomPaper => SelectedPaperSize?.Value is PaperSizeKind.Custom;

    public ScanPanelViewModel(PlatformKind platform, ScanSettings initial, Action<ScanSettings> settingsChanged)
    {
        ArgumentNullException.ThrowIfNull(initial);
        _settingsChanged = settingsChanged;
        var loc = Localizer.Instance;

        Drivers = ScanDriverCatalog.ForPlatform(platform)
            .Select(d => new OptionItem(d, () => loc["Driver_" + d]))
            .ToList();
        PaperSources = ScanOptionsCatalog.PaperSources
            .Select(s => new OptionItem(s, () => loc["Source_" + s], () => loc["Tip_Source_" + s]))
            .ToList();
        DpiOptions = ScanOptionsCatalog.DpiValues
            .Select(v => new OptionItem(v, () => loc.Format("Dpi_Format", v)))
            .Append(new OptionItem(0, () => loc["Scan_CustomDpi"]))
            .ToList();
        ColorModes = ScanOptionsCatalog.ColorModes
            .Select(c => new OptionItem(c, () => loc["Color_" + c]))
            .ToList();
        PaperSizes = ScanOptionsCatalog.PaperSizes
            .Select(p => new OptionItem(p, () => loc["PaperSize_" + p]))
            .ToList();
        Profiles = [new OptionItem("default", () => loc["Profile_Default"])];

        var settings = initial.Normalize(platform);
        _selectedDriver = Find(Drivers, settings.Driver);
        _selectedPaperSource = Find(PaperSources, settings.PaperSource);
        _selectedDpi = Find(DpiOptions, settings.UseCustomDpi ? 0 : settings.Dpi);
        _customDpi = settings.Dpi;
        _customWidthMm = settings.CustomWidthMm;
        _customHeightMm = settings.CustomHeightMm;
        _scanBrightness = settings.Brightness;
        _scanContrast = settings.Contrast;
        _softwareTone = settings.SoftwareTone;
        _selectedColorMode = Find(ColorModes, settings.ColorMode);
        _selectedPaperSize = Find(PaperSizes, settings.PaperSize);
        _selectedProfile = Profiles[0];

        // Yalnızca gerçek tarayıcı hizmetinin bulduğu cihazlar; sahte cihaz yok. / Only real devices.
        Devices = [];
    }

    public IReadOnlyList<OptionItem> Drivers { get; }

    public ObservableCollection<ScanDeviceInfo> Devices { get; }

    public IReadOnlyList<OptionItem> Profiles { get; }

    public IReadOnlyList<OptionItem> PaperSources { get; }

    public IReadOnlyList<OptionItem> DpiOptions { get; }

    public IReadOnlyList<OptionItem> ColorModes { get; }

    public IReadOnlyList<OptionItem> PaperSizes { get; }

    /// <summary>Seçilebilecek cihaz var mı? / are there devices to choose from?</summary>
    [ObservableProperty]
    private bool _isDeviceDetectionAvailable;

    /// <summary>Seçili cihazın bildirdiği yetenekler (bilinmiyorsa null) / capabilities of the selected device.</summary>
    [ObservableProperty]
    private ScanDeviceCapabilities? _capabilities;

    public bool IsProfileSelectionAvailable { get; }

    // Kontroller geçici olarak null seçim gönderebilir; bu durumda listedeki ilk değer kullanılır.
    // Controls may briefly push a null selection; fall back to the first option then.
    public ScanSettings CurrentSettings => new()
    {
        Driver = SelectedDevice?.Driver ?? ValueOr<ScanDriverKind>(SelectedDriver, Drivers),
        DeviceId = SelectedDevice?.Id,
        PaperSource = ValueOr<PaperSourceKind>(SelectedPaperSource, PaperSources),
        Dpi = IsCustomDpi ? (int)Math.Clamp(CustomDpi, 50, 2400) : ValueOr<int>(SelectedDpi, DpiOptions),
        UseCustomDpi = IsCustomDpi,
        CustomWidthMm = Math.Clamp(CustomWidthMm, 10, 1000),
        CustomHeightMm = Math.Clamp(CustomHeightMm, 10, 1000),
        Brightness = (int)Math.Clamp(Math.Round(ScanBrightness), -100, 100),
        Contrast = (int)Math.Clamp(Math.Round(ScanContrast), -100, 100),
        SoftwareTone = SoftwareTone,
        ColorMode = ValueOr<ColorModeKind>(SelectedColorMode, ColorModes),
        PaperSize = ValueOr<PaperSizeKind>(SelectedPaperSize, PaperSizes),
    };

    private static T ValueOr<T>(OptionItem? selected, IReadOnlyList<OptionItem> items) =>
        selected?.Value is T value ? value : (T)items[0].Value;

    public void RefreshText()
    {
        _suppressNotify = true;
        foreach (var item in Drivers.Concat(PaperSources).Concat(DpiOptions).Concat(ColorModes)
                     .Concat(PaperSizes).Concat(Profiles))
        {
            item.Refresh();
        }

        _suppressNotify = false;
    }

    /// <summary>
    /// Ayarları dışarıdan uygular (ör. karşılama ekranındaki hızlı profil); tek bir değişiklik bildirimi gönderir.
    /// Applies settings from outside (e.g. a quick profile on the welcome screen) with a single change notification.
    /// </summary>
    public void Apply(ScanSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _suppressNotify = true;
        SelectedPaperSource = Find(PaperSources, settings.PaperSource);
        CustomDpi = settings.Dpi;
        CustomWidthMm = settings.CustomWidthMm;
        CustomHeightMm = settings.CustomHeightMm;
        ScanBrightness = settings.Brightness;
        ScanContrast = settings.Contrast;
        SoftwareTone = settings.SoftwareTone;
        SelectedDpi = Find(DpiOptions, settings.UseCustomDpi || !ScanOptionsCatalog.DpiValues.Contains(settings.Dpi) ? 0 : settings.Dpi);
        SelectedColorMode = Find(ColorModes, settings.ColorMode);
        SelectedPaperSize = Find(PaperSizes, settings.PaperSize);
        _suppressNotify = false;
        Notify();
    }

    partial void OnSelectedDriverChanged(OptionItem value) => Notify();

    partial void OnSelectedDeviceChanged(ScanDeviceInfo? value)
    {
        if (value is not null)
        {
            _suppressNotify = true;
            SelectedDriver = Find(Drivers, value.Driver);
            _suppressNotify = false;
        }

        Notify();
    }

    /// <summary>
    /// Bulunan cihazları uygular; önceki seçim (son kullanılan cihaz) varsa korunur, yoksa ilk cihaz seçilir.
    /// Applies discovered devices, keeping the last-used device when it is still present.
    /// </summary>
    public void SetDevices(IReadOnlyList<ScanDeviceInfo> devices, string? preferredId, ScanDriverKind? preferredDriver)
    {
        ArgumentNullException.ThrowIfNull(devices);
        var previous = SelectedDevice;
        Devices.Clear();
        // P007B: fiziksel tarayıcılar listede ve otomatik seçimde kamera cihazlarından önce gelir (sıra korunur)
        foreach (var device in devices.OrderBy(d => d.IsCameraLike))
        {
            Devices.Add(device);
        }

        IsDeviceDetectionAvailable = Devices.Count > 0;
        var hasPhysical = Devices.Any(d => !d.IsCameraLike);
        var saved = Devices.FirstOrDefault(d => d.Id == preferredId && (preferredDriver is null || d.Driver == preferredDriver))
                    ?? Devices.FirstOrDefault(d => d.Id == preferredId);
        var kept = previous is null ? null : Devices.FirstOrDefault(d => d == previous);
        // Kayıtlı/önceki seçim bir kameraysa ve fiziksel tarayıcı varsa fiziksel tarayıcı seçilir
        saved = saved is { IsCameraLike: true } && hasPhysical ? null : saved;
        kept = kept is { IsCameraLike: true } && hasPhysical ? null : kept;
        var keep = saved ?? kept ?? Devices.FirstOrDefault();
        if (keep != SelectedDevice)
        {
            SelectedDevice = keep;
        }
        else if (keep is null)
        {
            // Liste boşaldı: ComboBox'ın eski nesneyi göstermemesi için / list emptied
            OnPropertyChanged(nameof(SelectedDevice));
        }
    }

    /// <summary>
    /// Cihaz yeteneklerini uygular: desteklenmeyen seçenekler devre dışı olur ve ayarlar desteklenen en yakın
    /// değerlere çekilir. Null = bilinmiyor (hiçbir seçenek kapatılmaz).
    /// Applies device capabilities: unsupported options are disabled and settings coerced.
    /// </summary>
    public void ApplyCapabilities(ScanDeviceCapabilities? capabilities)
    {
        Capabilities = capabilities;
        var reason = Localizer.Instance["Ws_Unsupported"];
        foreach (var item in PaperSources)
        {
            SetEnabled(item, capabilities is null || capabilities.Supports((PaperSourceKind)item.Value), reason);
        }

        foreach (var item in DpiOptions)
        {
            SetEnabled(item, item.Value is 0 || capabilities is null || capabilities.SupportsDpi((int)item.Value), reason);
        }

        foreach (var item in ColorModes)
        {
            SetEnabled(item, capabilities is null || capabilities.Supports((ColorModeKind)item.Value), reason);
        }

        foreach (var item in PaperSizes)
        {
            SetEnabled(item, capabilities is null || capabilities.Supports((PaperSizeKind)item.Value), reason);
        }

        if (capabilities is { PaperSources.Count: > 0 })
        {
            var coerced = capabilities.Coerce(CurrentSettings);
            if (coerced != CurrentSettings)
            {
                Apply(coerced);
            }
        }
    }

    private static void SetEnabled(OptionItem item, bool enabled, string reason)
    {
        item.IsEnabled = enabled;
        item.DisabledReason = enabled ? null : reason;
    }

    partial void OnSelectedPaperSourceChanged(OptionItem value) => Notify();

    partial void OnSelectedDpiChanged(OptionItem value)
    {
        OnPropertyChanged(nameof(IsCustomDpi));
        Notify();
    }

    partial void OnCustomDpiChanged(decimal value) => Notify();
    partial void OnCustomWidthMmChanged(decimal value) => Notify();
    partial void OnCustomHeightMmChanged(decimal value) => Notify();
    partial void OnScanBrightnessChanged(double value) => Notify();
    partial void OnScanContrastChanged(double value) => Notify();
    partial void OnSoftwareToneChanged(bool value) => Notify();

    partial void OnSelectedColorModeChanged(OptionItem value) => Notify();

    partial void OnSelectedPaperSizeChanged(OptionItem value)
    {
        OnPropertyChanged(nameof(IsCustomPaper));
        Notify();
    }

    private void Notify()
    {
        if (!_suppressNotify)
        {
            _settingsChanged(CurrentSettings);
        }
    }

    private static OptionItem Find(IReadOnlyList<OptionItem> items, object value) =>
        items.FirstOrDefault(i => Equals(i.Value, value)) ?? items[0];
}
