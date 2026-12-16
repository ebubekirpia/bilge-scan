using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.Core.Scanning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Karşılama ekranı stüdyo araçları (P007B): hızlı cihaz değiştirme, hızlı renk kipi, kayıtlı profil çipleri ve PDF araçları
/// (birleştir, böl, sıkıştır, resimlerden PDF). Araçlar mevcut motorları yeniden kullanır; yeni belge işleme yoktur.
/// Hızlı ayar değişikliği kayıtlı profili KALICI olarak değiştirmez (yalnızca "Profili güncelle" yapar).
/// </summary>
public sealed partial class MainWindowViewModel
{
    private static readonly FileTypeChoice _imageType = new("JPEG, PNG, TIFF, WebP, HEIC", ["*.jpg", "*.jpeg", "*.jfif", "*.png", "*.tif", "*.tiff", "*.webp", "*.heic", "*.heif"]);

    // ---------------------------------------------------------------- hızlı cihaz değiştirme

    public IReadOnlyList<ScanDeviceInfo> WelcomeDevices => ScanPanel.Devices;

    public bool HasMultipleDevices => ScanPanel.Devices.Count > 1;

    public bool HasAnyDevice => ScanPanel.Devices.Count > 0;

    [RelayCommand]
    private void SelectWelcomeDevice(ScanDeviceInfo? device)
    {
        if (device is not null && ScanPanel.Devices.Contains(device) && !IsScanInProgress && !IsDetecting)
        {
            ScanPanel.SelectedDevice = device;
        }
    }

    public bool IsSelectedDevice(ScanDeviceInfo device) => ScanPanel.SelectedDevice == device;

    // ---------------------------------------------------------------- hızlı renk kipi

    public bool IsQuickColor => ScanPanel.CurrentSettings.ColorMode == ColorModeKind.Color;

    public bool IsQuickGray => ScanPanel.CurrentSettings.ColorMode == ColorModeKind.Grayscale;

    public bool IsQuickBlackWhite => ScanPanel.CurrentSettings.ColorMode == ColorModeKind.BlackAndWhite;

    public bool IsColorEnabled(ColorModeKind kind) => ScanPanel.ColorModes.FirstOrDefault(o => Equals(o.Value, kind))?.IsEnabled ?? true;

    public bool CanQuickColor => IsColorEnabled(ColorModeKind.Color);

    public bool CanQuickGray => IsColorEnabled(ColorModeKind.Grayscale);

    public bool CanQuickBlackWhite => IsColorEnabled(ColorModeKind.BlackAndWhite);

    [RelayCommand]
    private void SetQuickColor(ColorModeKind kind)
    {
        // Yalnızca geçerli tarama ayarı değişir; kayıtlı profil "değişti" işaretlenir ama yazılmaz
        if (ScanPanel.ColorModes.FirstOrDefault(o => Equals(o.Value, kind)) is { IsEnabled: true } item)
        {
            ScanPanel.SelectedColorMode = item;
        }
    }

    private void NotifyQuickState()
    {
        OnPropertyChanged(nameof(IsQuickColor));
        OnPropertyChanged(nameof(IsQuickGray));
        OnPropertyChanged(nameof(IsQuickBlackWhite));
        OnPropertyChanged(nameof(CanQuickColor));
        OnPropertyChanged(nameof(CanQuickGray));
        OnPropertyChanged(nameof(CanQuickBlackWhite));
        OnPropertyChanged(nameof(WelcomeDevices));
        OnPropertyChanged(nameof(HasMultipleDevices));
        OnPropertyChanged(nameof(HasAnyDevice));
        foreach (var row in ProfileRows)
        {
            row.IsSelected = SelectedSavedProfile?.Id == row.Id;
        }

        OnPropertyChanged(nameof(HasSelectedProfileModifiedNote));
    }

    /// <summary>Seçili profilde hızlı değişiklik varsa kısa not (profil dosyada değişmedi) / note that the saved profile is unchanged.</summary>
    public bool HasSelectedProfileModifiedNote => IsSelectedProfileModified;

    [RelayCommand]
    private void SelectProfileChip(ProfileRowViewModel? row)
    {
        if (row is not null && ProfileById(row.Id) is { } profile && !IsScanInProgress)
        {
            if (SelectedSavedProfile?.Id == profile.Id)
            {
                ApplyProfile(profile); // aynı profile yeniden basmak, hızlı değişiklikleri sıfırlar
            }
            else
            {
                SelectedSavedProfile = profile;
            }
        }
    }

    // ---------------------------------------------------------------- karşılama bildirim şeridi

    public bool HasWelcomeMessage => IsWelcomeVisible && HasScanMessage;

    // ---------------------------------------------------------------- devam şeridi: yalnızca kaydedilmemiş belge varsa

    public bool HasContinueStrip => HasPages && IsDocumentDirty && !IsScanInProgress;

    // ---------------------------------------------------------------- PDF araçları

    private bool CanUseStudioTools => IsImportAvailable && !IsBusy && !IsScanInProgress && !IsAnyDialogOpen && !IsOnboardingVisible;

    /// <summary>Birleştir: birden çok PDF seçilir, rafta tek belge olur; PDF olarak kaydetmek birleşik dosyayı verir.</summary>
    [RelayCommand(CanExecute = nameof(CanUseStudioTools))]
    private async Task MergePdfs()
    {
        var loc = Localizer.Instance;
        var files = await PickStudioFilesAsync(loc["Tool_Merge_Pick"], _pdfType).ConfigureAwait(true);
        if (files.Count == 0)
        {
            return;
        }

        if (files.Count < 2)
        {
            SetScanMessage(loc["Tool_Merge_NeedTwo"], loc["Tool_Merge_NeedTwoBody"], isError: false);
            return;
        }

        await ImportPathsAsync(files).ConfigureAwait(true);
        SetScanMessage(loc["Tool_Merge_Next"], loc["Tool_Merge_NextBody"], isError: false);
    }

    /// <summary>Böl: PDF içe aktarılır; kullanıcı ayraç koyup "PDF'leri böl" der (mevcut bölme motoru).</summary>
    [RelayCommand(CanExecute = nameof(CanUseStudioTools))]
    private async Task SplitPdfFile()
    {
        var loc = Localizer.Instance;
        var files = await PickStudioFilesAsync(loc["Tool_Split_Pick"], _pdfType).ConfigureAwait(true);
        if (files.Count == 0)
        {
            return;
        }

        await ImportPathsAsync([files[0]]).ConfigureAwait(true);
        SetScanMessage(loc["Tool_Split_Next"], loc["Tool_Split_NextBody"], isError: false);
    }

    /// <summary>Resimlerden PDF: görüntüler içe aktarılır; PDF olarak kaydetmek tek PDF üretir.</summary>
    [RelayCommand(CanExecute = nameof(CanUseStudioTools))]
    private async Task ImagesToPdf()
    {
        var loc = Localizer.Instance;
        var files = await PickStudioFilesAsync(loc["Tool_Images_Pick"], _imageType).ConfigureAwait(true);
        if (files.Count == 0)
        {
            return;
        }

        await ImportPathsAsync(files).ConfigureAwait(true);
        SetScanMessage(loc["Tool_Images_Next"], loc["Tool_Images_NextBody"], isError: false);
    }

    /// <summary>
    /// Çalışma alanı karşılamanın mevcut OCR menüsünü (profil düğmesi) açmasını ister (P009B-006). Motoru
    /// otomatik çalıştırmaz; kullanıcı menüden kendisi seçer. Asks the workspace to open the existing OCR
    /// menu (profile button); never runs the OCR engine automatically.
    /// </summary>
    public event EventHandler? OcrMenuOpenRequested;

    /// <summary>
    /// Sayfaları düzenle: dosya içe aktarılır (mevcut içe aktarma akışı, kaydedilmemiş iş sorulur); yalnızca yeni
    /// sayfa(lar) iptalsiz/hatasız eklenince ilk sayfa büyük odak düzenleyicide açılır (mevcut P007B düzenleyici,
    /// yeni motor yok). Araç niyeti kaydedilmemiş belge onayından sonra da korunur (P009B-007).
    /// Imports a file with the existing import flow, then opens the existing single-page editor only once
    /// new page(s) were actually imported with no cancel/failure; the intent survives a queued confirmation.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUseStudioTools))]
    private async Task OpenPagesTool()
    {
        var loc = Localizer.Instance;
        var files = await PickStudioFilesAsync(loc["Tool_Pages_Pick"], _importTypes).ConfigureAwait(true);
        if (files.Count == 0)
        {
            return;
        }

        await ImportPathsAsync(files, WelcomeToolIntent.OpenEditor).ConfigureAwait(true);
    }

    /// <summary>
    /// Metin tanıma: dosya içe aktarılır; yalnızca yeni sayfa(lar) iptalsiz/hatasız eklenince mevcut OCR menüsü
    /// açılması istenir (bkz. <see cref="OcrMenuOpenRequested"/>). OCR işlemi kullanıcı menüden seçmeden
    /// kendiliğinden başlamaz. Araç niyeti kaydedilmemiş belge onayından sonra da korunur (P009B-007).
    /// Imports a file, then (only on an actual successful import) asks the workspace to open the existing OCR
    /// menu; OCR itself never runs automatically. The intent survives a queued confirmation.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUseStudioTools))]
    private async Task OpenOcrTool()
    {
        var loc = Localizer.Instance;
        var files = await PickStudioFilesAsync(loc["Tool_Ocr_Pick"], _importTypes).ConfigureAwait(true);
        if (files.Count == 0)
        {
            return;
        }

        await ImportPathsAsync(files, WelcomeToolIntent.OpenOcrMenu).ConfigureAwait(true);
    }

    private async Task<IReadOnlyList<string>> PickStudioFilesAsync(string title, FileTypeChoice type)
    {
        if (_documents?.Dialogs is not { } dialogs)
        {
            return [];
        }

        var files = await dialogs.PickOpenFilesAsync(title, Settings.LastImportFolder, type).ConfigureAwait(true);
        if (files.Count > 0 && Path.GetDirectoryName(files[0]) is { } folder)
        {
            Persist(Settings with { LastImportFolder = folder });
        }

        return files;
    }
}
