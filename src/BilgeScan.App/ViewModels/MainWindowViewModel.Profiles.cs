using System.Collections.ObjectModel;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.Core.Scanning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// P005 kayıtlı tarama profilleri (OI-28): ad, tarayıcı, kaynak, DPI, renk, kâğıt, varsayılan PDF kalitesi ve isteğe
/// bağlı OCR. Basit CRUD: kaydet, seç/uygula, güncelle, yeniden adlandır, sil (iki adımlı). Son kullanılan profil
/// hatırlanır; ayarlar profilden sonra elle değişirse "değişti" gösterilir ve profil sessizce bozulmaz.
/// Saved scan profiles: simple CRUD with a remembered last-used profile.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private bool _applyingProfile;

    /// <summary>
    /// Otomatik kaydetme için AÇIK niyet: yalnızca <see cref="ApplyProfile"/> (seçim, kısayol, çipe yeniden basma)
    /// bir profili gerçekten uyguladığında kurulur. Herhangi bir manuel ayar, hızlı profil veya cihaz değişikliği
    /// — <see cref="MainWindowViewModel.OnScanSettingsChanged"/> üzerinden — anında null yapar; yalnızca ayarların
    /// kazara profille eşleşmesi otomatik kaydetmeyi ASLA tetiklemez. <see cref="Settings.LastScanProfileId"/>
    /// kasıtlı olarak KULLANILMAZ (kısayollar onu günceller ama tek başına "uygulandı" anlamına gelmez).
    /// Explicit intent to autosave: armed only when <see cref="ApplyProfile"/> actually applies a profile
    /// (selection, shortcut, re-pressing the chip). Any manual setting, quick profile or device change clears it
    /// immediately via <see cref="MainWindowViewModel.OnScanSettingsChanged"/>, so settings merely happening to
    /// match a saved profile can never arm autosave on its own.
    /// </summary>
    private Guid? _activeAutosaveProfileId;

    public ObservableCollection<ScanProfile> SavedProfiles { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedProfile), nameof(IsSelectedProfileModified), nameof(ProfileChipText))]
    private ScanProfile? _selectedSavedProfile;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProfileEditorClosed))]
    private bool _isProfileNameEditing;

    [ObservableProperty]
    private string? _profileNameText;

    [ObservableProperty]
    private string? _profileNameError;

    [ObservableProperty]
    private bool _isProfileDeleteArmed;

    private Guid? _editingProfileId;

    public bool HasSavedProfiles => SavedProfiles.Count > 0;

    public bool HasSelectedProfile => SelectedSavedProfile is not null;

    public bool IsProfileEditorClosed => !IsProfileNameEditing;

    public bool CanAddProfile => SavedProfiles.Count < ScanProfiles.MaxProfiles;

    public bool IsSelectedProfileModified => SelectedSavedProfile is { } p && !MatchesCurrent(p);

    public string SelectedProfileStatus => SelectedSavedProfile is null
        ? Localizer.Instance["Profile_NoneSelected"]
        : Localizer.Instance[IsSelectedProfileModified ? "Profile_Modified" : "Profile_Matches"];

    private void InitializeProfiles()
    {
        foreach (var profile in _settings.ScanProfiles)
        {
            SavedProfiles.Add(profile);
        }

        _applyingProfile = true;
#pragma warning disable MVVMTK0034 // Kurulumda bildirim gerekmez / no notification during setup
        _selectedSavedProfile = SavedProfiles.FirstOrDefault(p => p.Id == _settings.LastScanProfileId);
#pragma warning restore MVVMTK0034
        _applyingProfile = false;

        // Açılışta otomatik kaydetme ASLA kendiliğinden kurulmaz: son kullanılan profilin yalnızca seçili
        // kalması veya ayarlarla eşleşmesi niyet SAYILMAZ. Kullanıcı, cihaz keşfinden sonra profili (aynı
        // çip veya kısayolla yeniden basarak dahil) KASITLI olarak uygulamadıkça _activeAutosaveProfileId null
        // kalır — bkz. ApplyProfile.
        // Autosave is NEVER armed at startup: the last-used profile merely remaining selected or matching the
        // restored settings is not intent. _activeAutosaveProfileId stays null until the user deliberately
        // applies the profile (including re-pressing the same chip/shortcut) after device discovery — see
        // ApplyProfile.
    }

    private ScanSettings CurrentScan => ScanPanel.CurrentSettings;

    /// <summary>
    /// Cihaz (sürücü + kimlik) dahil tam eşleşme (P018B bulgusu #2: eskiden cihaz yoksayılırdı, bu yüzden başka
    /// bir tarayıcıya geçmek "değişmedi" sayılabiliyordu). Full match including the device (driver + id) — it
    /// used to ignore the device, so switching to a different scanner could still read as "unchanged".
    /// </summary>
    private bool MatchesCurrent(ScanProfile p) =>
        p.Scan.Driver == CurrentScan.Driver && p.Scan.DeviceId == CurrentScan.DeviceId
        && p.Scan.PaperSource == CurrentScan.PaperSource && p.Scan.Dpi == CurrentScan.Dpi
        && p.Scan.ColorMode == CurrentScan.ColorMode && p.Scan.PaperSize == CurrentScan.PaperSize
        && p.Scan.UseCustomDpi == CurrentScan.UseCustomDpi
        && (p.Scan.PaperSize != PaperSizeKind.Custom || (p.Scan.CustomWidthMm == CurrentScan.CustomWidthMm && p.Scan.CustomHeightMm == CurrentScan.CustomHeightMm))
        && p.Scan.Brightness == CurrentScan.Brightness && p.Scan.Contrast == CurrentScan.Contrast
        && p.Scan.SoftwareTone == CurrentScan.SoftwareTone
        && p.PdfQuality == Settings.PdfProfile && p.Ocr == Settings.PdfOcr;

    /// <summary>Ayarlar veya PDF seçenekleri değişince profil durumunu tazeler / refresh the modified state.</summary>
    public ProfileRowViewModel? SelectedAutomationRow => ProfileRows.FirstOrDefault(r => r.Id == SelectedSavedProfile?.Id);

    public string SmartScanStatus
    {
        get
        {
            var p = SelectedSavedProfile;
            var loc = Localizer.Instance;
            return loc[p is null || !(p.AutoDeskew || p.AutoCrop || p.AutoBlankDetect)
                ? "Automation_Off" : IsSelectedProfileModified || ScanPanel.SelectedDevice is null
                    ? "Automation_Pending" : "Automation_Ready"];
        }
    }

    public string AutosaveStatus => Localizer.Instance[SelectedSavedProfile?.Autosave.Enabled != true
        ? "Automation_Off" : CaptureAutosaveSnapshot() is null ? "Automation_Pending" : "Automation_Ready"];

    public string SmartScanSummary => Localizer.Instance.Format("Automation_SmartSummary", SmartScanStatus);
    public string AutosaveSummary => Localizer.Instance.Format("Automation_SaveSummary", AutosaveStatus);
    public string AutosaveDestination => SelectedSavedProfile?.Autosave.Folder is { Length: > 0 } folder
        ? folder : Localizer.Instance["Profile_Autosave_NoFolder"];

    private void NotifyAutomationState()
    {
        OnPropertyChanged(nameof(SelectedAutomationRow));
        OnPropertyChanged(nameof(SmartScanStatus));
        OnPropertyChanged(nameof(AutosaveStatus));
        OnPropertyChanged(nameof(SmartScanSummary));
        OnPropertyChanged(nameof(AutosaveSummary));
        OnPropertyChanged(nameof(AutosaveDestination));
    }

    private void NotifyProfileState()
    {
        NotifyAutomationState();
        OnPropertyChanged(nameof(IsSelectedProfileModified));
        OnPropertyChanged(nameof(SelectedProfileStatus));
        OnPropertyChanged(nameof(ProfileChipText));
    }

    partial void OnSelectedSavedProfileChanged(ScanProfile? value)
    {
        OnPropertyChanged(nameof(SelectedProfileStatus));
        NotifyAutomationState();
        IsProfileDeleteArmed = false;
        if (_applyingProfile)
        {
            return;
        }

        if (value is null)
        {
            // Seçim temizlendi (ör. silme): otomatik kaydetme niyeti de temizlenir.
            // Selection cleared (e.g. delete): autosave intent is cleared with it.
            InvalidateAutosaveIntent();
            return;
        }

        ApplyProfile(value);
    }

    /// <summary>Profili uygular: tarama ayarları, cihaz (varsa), PDF kalitesi ve OCR; son kullanılan olarak saklanır.</summary>
    private void ApplyProfile(ScanProfile profile)
    {
        var loc = Localizer.Instance;
        var missingDevice = false;
        _applyingProfile = true;
        try
        {
            ScanPanel.Apply(profile.Scan);
            if (profile.Scan.DeviceId is { } id)
            {
                var device = ScanPanel.Devices.FirstOrDefault(d => d.Id == id && d.Driver == profile.Scan.Driver)
                             ?? ScanPanel.Devices.FirstOrDefault(d => d.Id == id);
                if (device is not null)
                {
                    ScanPanel.SelectedDevice = device;
                }
                else
                {
                    missingDevice = true;
                }
            }

            Persist(Settings with { PdfProfile = profile.PdfQuality, PdfOcr = profile.Ocr, LastScanProfileId = profile.Id });
            OnPropertyChanged(nameof(PdfProfileText));
            OnPropertyChanged(nameof(PdfProfileTip));
            OnPropertyChanged(nameof(IsProfileSmall));
            OnPropertyChanged(nameof(IsProfileBalanced));
            OnPropertyChanged(nameof(IsProfileHigh));
            NotifyOcrChanged();
            if (missingDevice)
            {
                SetScanMessage(loc["Profile_DeviceMissing"], loc["Profile_DeviceMissingBody"], isError: false);
            }
        }
        finally
        {
            _applyingProfile = false;
        }

        // Yalnızca BURADA, gerçek bir kasıtlı uygulamanın sonunda otomatik kaydetme niyeti kurulur — ama cihaz
        // eksikse (kaydedilmiş cihaz artık yok) ASLA: profilin ayarları hangi cihaza uygulanacağını bilmeden
        // otomatik kaydetme kör bir şekilde devreye giremez.
        // Armed only HERE, at the end of a genuine deliberate application — EXCEPT when the device is missing
        // (the saved device is no longer present): autosave can never arm blind to which device the settings
        // would actually apply to.
        _activeAutosaveProfileId = missingDevice ? null : profile.Id;
        NotifyProfileState();
    }

    /// <summary>Otomatik kaydetme niyetini iptal eder (manuel ayar, hızlı profil veya cihaz değişikliği) / clears autosave intent.</summary>
    private void InvalidateAutosaveIntent()
    {
        _activeAutosaveProfileId = null;
        NotifyAutomationState();
    }

    /// <summary>
    /// Tarama ayarlarını yakalar. <paramref name="existing"/> verilirse ("profili güncelle") otomatik eğrilik/kırpma/boş
    /// sayfa ve otomatik kaydetme ayarları (arayüzde denetimi olmayan, Ayarlar'daki anahtarlarla değişen alanlar)
    /// KORUNUR; yeni profilde (existing yok) hepsi varsayılan kapalıdır.
    /// Captures scan settings; auto deskew/crop/blank-detect flags and autosave settings (not part of this UI) are
    /// preserved when updating an existing profile, and default off for a brand-new profile.
    /// </summary>
    private ScanProfile CaptureProfile(Guid id, string name, ScanProfile? existing = null) => new()
    {
        Id = id,
        Name = name,
        Scan = CurrentScan,
        PdfQuality = Settings.PdfProfile,
        Ocr = Settings.PdfOcr,
        AutoDeskew = existing?.AutoDeskew ?? false,
        AutoCrop = existing?.AutoCrop ?? false,
        AutoBlankDetect = existing?.AutoBlankDetect ?? false,
        Autosave = existing?.Autosave ?? new AutosaveOptions(),
    };

    private void StoreProfiles(Guid? last)
    {
        Persist(Settings with { ScanProfiles = new ScanProfileList(SavedProfiles), LastScanProfileId = last });
        OnPropertyChanged(nameof(HasSavedProfiles));
        OnPropertyChanged(nameof(CanAddProfile));
        RebuildProfileRows();
    }

    // ---------------------------------------------------------------- komutlar

    /// <summary>"Profil olarak kaydet": adı sorar (önerilen ad dolu gelir).</summary>
    [RelayCommand(CanExecute = nameof(CanAddProfile))]
    private void NewProfile()
    {
        _editingProfileId = null;
        var n = SavedProfiles.Count + 1;
        string name;
        do
        {
            name = Localizer.Instance.Format("Profile_SuggestedName", n++);
        }
        while (ScanProfiles.CheckName(name, SavedProfiles) != ProfileNameProblem.None && n < 1000);

        ProfileNameText = name;
        ProfileNameError = null;
        IsProfileDeleteArmed = false;
        IsProfileNameEditing = true;
    }

    [RelayCommand(CanExecute = nameof(HasSelectedProfile))]
    private void RenameProfile()
    {
        _editingProfileId = SelectedSavedProfile!.Id;
        ProfileNameText = SelectedSavedProfile.Name;
        ProfileNameError = null;
        IsProfileDeleteArmed = false;
        IsProfileNameEditing = true;
    }

    [RelayCommand]
    private void CommitProfileName()
    {
        var name = ScanProfiles.NormalizeName(ProfileNameText);
        var problem = ScanProfiles.CheckName(name, SavedProfiles, _editingProfileId);
        if (problem != ProfileNameProblem.None)
        {
            ProfileNameError = Localizer.Instance["Profile_NameError_" + problem];
            return;
        }

        if (_editingProfileId is { } id)
        {
            var index = SavedProfiles.ToList().FindIndex(p => p.Id == id);
            if (index >= 0)
            {
                var renamed = SavedProfiles[index] with { Name = name };
                _applyingProfile = true;
                SavedProfiles[index] = renamed;
                SelectedSavedProfile = renamed;
                _applyingProfile = false;
                StoreProfiles(renamed.Id);
            }
        }
        else if (CanAddProfile)
        {
            var created = CaptureProfile(Guid.NewGuid(), name);
            _applyingProfile = true;
            SavedProfiles.Add(created);
            SelectedSavedProfile = created;
            _applyingProfile = false;
            StoreProfiles(created.Id);
        }

        IsProfileNameEditing = false;
        ProfileNameError = null;
        _editingProfileId = null;
        NotifyProfileState();
        NewProfileCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void CancelProfileName()
    {
        IsProfileNameEditing = false;
        ProfileNameError = null;
        _editingProfileId = null;
    }

    /// <summary>Seçili profili şu anki ayarlarla günceller (ad ve kimlik aynı kalır).</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedProfile))]
    private void UpdateProfile()
    {
        if (SelectedSavedProfile is not { } selected)
        {
            return;
        }

        var index = SavedProfiles.ToList().FindIndex(p => p.Id == selected.Id);
        if (index < 0)
        {
            return;
        }

        var updated = CaptureProfile(selected.Id, selected.Name, selected);
        _applyingProfile = true;
        SavedProfiles[index] = updated;
        SelectedSavedProfile = updated;
        _applyingProfile = false;
        StoreProfiles(updated.Id);
        NotifyProfileState();
        SetScanMessage(Localizer.Instance.Format("Profile_Updated_Format", updated.Name), null, isError: false);
    }

    /// <summary>Silme iki adımlıdır: önce "Silinsin mi?" gösterilir.</summary>
    [RelayCommand(CanExecute = nameof(HasSelectedProfile))]
    private void DeleteProfile() => IsProfileDeleteArmed = true;

    [RelayCommand]
    private void ConfirmDeleteProfile()
    {
        if (SelectedSavedProfile is { } selected)
        {
            _applyingProfile = true;
            SavedProfiles.Remove(selected);
            SelectedSavedProfile = null;
            _applyingProfile = false;
            StoreProfiles(null);
            AppShortcuts.Live.ClearProfile(selected.Id);
            PersistShortcuts();
        }

        IsProfileDeleteArmed = false;
        NotifyProfileState();
        NewProfileCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void CancelDeleteProfile() => IsProfileDeleteArmed = false;

    partial void OnIsProfileNameEditingChanged(bool value) => OnPropertyChanged(nameof(IsProfileEditorClosed));

    partial void OnSelectedSavedProfileChanged(ScanProfile? oldValue, ScanProfile? newValue)
    {
        NotifyQuickState();
        RenameProfileCommand.NotifyCanExecuteChanged();
        UpdateProfileCommand.NotifyCanExecuteChanged();
        DeleteProfileCommand.NotifyCanExecuteChanged();
    }

    // ---------------------------------------------------------------- açılış tercihi (OI-16)

    public IReadOnlyList<OptionItem> StartupOptions { get; private set; } = [];

    [ObservableProperty]
    private OptionItem _selectedStartupOption = null!;

    private void InitializeStartup()
    {
        var loc = Localizer.Instance;
        StartupOptions =
        [
            new OptionItem(Core.Settings.StartupMode.Welcome, () => loc["Startup_Welcome"]),
            new OptionItem(Core.Settings.StartupMode.Workspace, () => loc["Startup_Workspace"]),
        ];
#pragma warning disable MVVMTK0034
        _selectedStartupOption = StartupOptions.First(o => Equals(o.Value, _settings.StartupMode));
#pragma warning restore MVVMTK0034
    }

    partial void OnSelectedStartupOptionChanged(OptionItem value)
    {
        if (value?.Value is Core.Settings.StartupMode mode && mode != _settings.StartupMode)
        {
            Persist(_settings with { StartupMode = mode });
        }
    }
}
