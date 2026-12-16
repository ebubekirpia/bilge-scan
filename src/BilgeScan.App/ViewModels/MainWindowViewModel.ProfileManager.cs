using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Input;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.Core.Scanning;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>Ayarlar'daki tek tarama profili satırı (P007B) / one scan-profile row in Settings.</summary>
public sealed partial class ProfileRowViewModel : ObservableObject
{
    public ProfileRowViewModel(Guid id, string name, bool favorite, string? device, bool autoDeskew, bool autoCrop,
        bool autoBlankDetect, AutosaveOptions autosave)
    {
        Id = id;
        Name = name;
        IsFavorite = favorite;
        DeviceText = device;
        AutoDeskew = autoDeskew;
        AutoCrop = autoCrop;
        AutoBlankDetect = autoBlankDetect;
        IsAutosaveOn = autosave.Enabled;
        AutosaveFolder = autosave.Folder;
        AutosaveFormat = autosave.Format;
        AutosaveTemplate = AutosaveNaming.NormalizeTemplate(autosave.FileNameTemplate);
        _autosaveTemplateText = AutosaveTemplate;
        _editableName = name;
    }

    public Guid Id { get; }

    public string Name { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNameDirty))]
    private string _editableName;

    [ObservableProperty]
    private string? _nameError;

    public bool IsNameDirty => !string.Equals(EditableName, Name, StringComparison.Ordinal);

    public bool IsFavorite { get; }

    /// <summary>P018A: bu profille taranan yeni sayfalara otomatik eğrilik düzeltme / auto deskew for new pages.</summary>
    public bool AutoDeskew { get; }

    /// <summary>P018A: bu profille taranan yeni sayfalara otomatik kırpma / auto crop for new pages.</summary>
    public bool AutoCrop { get; }

    /// <summary>P018A: bu profille taranan yeni sayfaları boş sayfa adayı olarak işaretle / flag blank candidates.</summary>
    public bool AutoBlankDetect { get; }

    /// <summary>Profilin kendi tarayıcısı (kayıtlıysa) / the scanner saved with the profile.</summary>
    public string? DeviceText { get; }

    /// <summary>Bu profille otomatik kaydetme açık mı (P018B) / is autosave on for this profile?</summary>
    public bool IsAutosaveOn { get; }

    public string? AutosaveFolder { get; }

    public AutosaveFormat AutosaveFormat { get; }

    public bool HasAutosaveFolder => !string.IsNullOrEmpty(AutosaveFolder);

    public string AutosaveFormatText => AutosaveFormat.ToString().ToUpperInvariant();

    public string AutosaveFolderText => HasAutosaveFolder ? AutosaveFolder! : Localizer.Instance["Profile_Autosave_NoFolder"];

    public string ShortcutText => AppShortcuts.Live.ProfileText(Id) ?? string.Empty;

    public bool HasShortcut => AppShortcuts.Live.ProfileGestures.ContainsKey(Id);

    /// <summary>Profilde kalıcı olarak kayıtlı şablon (kaydedilen gerçek değer) / the template as actually saved.</summary>
    public string AutosaveTemplate { get; }

    /// <summary>Metin kutusundaki ANLIK düzenleme; kaydetmek "Uygula" gerektirir / the live edit box text; saving needs "Apply".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutosaveTemplatePreviewText), nameof(IsAutosaveTemplateDirty))]
    private string _autosaveTemplateText;

    /// <summary>TR/EN önizleme: şablon şu an geçerliymiş gibi dolu bir örnek ad üretir / live fill-in preview.</summary>
    public string AutosaveTemplatePreviewText => Localizer.Instance.Format("Profile_Autosave_TemplatePreview_Format",
        AutosaveNaming.BuildStem(AutosaveTemplateText, DateTimeOffset.Now, 1));

    public bool IsAutosaveTemplateDirty =>
        !string.Equals(AutosaveNaming.NormalizeTemplate(AutosaveTemplateText), AutosaveTemplate, StringComparison.Ordinal);

    [ObservableProperty]
    private bool _isCapturing;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isDeleteArmed;

    public void RefreshShortcut()
    {
        OnPropertyChanged(nameof(ShortcutText));
        OnPropertyChanged(nameof(HasShortcut));
    }
}

/// <summary>Profil kısayolu: tarayıcı hazırsa DOĞRUDAN tarama başlatır (ayar yüklemekle kalmaz) / starts a scan directly.</summary>
internal sealed class ProfileScanCommand(MainWindowViewModel owner, Guid profileId) : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => _ = owner.ScanWithProfileAsync(profileId);
}

/// <summary>
/// Profil yönetimi (P007B): tarayıcı bağlı olmadan da oluştur, çoğalt, sil, favori işaretle ve kısayol ata. Profil kısayolları
/// mevcut ShortcutMap altyapısındadır (aynı çakışma denetimi). Cihaz yoksa başka cihazla kendiliğinden tarama YAPILMAZ.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private ProfileRowViewModel? _capturingProfile;

    public ObservableCollection<ProfileRowViewModel> ProfileRows { get; } = [];

    public bool HasProfileRows => ProfileRows.Count > 0;

    private void InitializeProfileManager()
    {
        var before = AppShortcuts.Live.ProfileGestures.Count;
        AppShortcuts.Live.PruneProfiles(SavedProfiles.Select(p => p.Id));
        if (AppShortcuts.Live.ProfileGestures.Count != before)
        {
            PersistShortcuts();
        }

        RebuildProfileRows();
        AppShortcuts.Live.Changed += (_, _) =>
        {
            foreach (var row in ProfileRows)
            {
                row.RefreshShortcut();
            }
        };
    }

    private void RebuildProfileRows()
    {
        ProfileRows.Clear();
        foreach (var p in SavedProfiles.OrderByDescending(p => p.Favorite))
        {
            ProfileRows.Add(new ProfileRowViewModel(p.Id, p.Name, p.Favorite, p.Scan.DeviceId is null ? null : DeviceNameOf(p),
                p.AutoDeskew, p.AutoCrop, p.AutoBlankDetect, p.Autosave)
            {
                IsSelected = SelectedSavedProfile?.Id == p.Id,
            });
        }

        OnPropertyChanged(nameof(HasProfileRows));
        OnPropertyChanged(nameof(FavoriteProfiles));
        NotifyAutomationState();
    }

    private string DeviceNameOf(ScanProfile p) =>
        ScanPanel.Devices.FirstOrDefault(d => d.Id == p.Scan.DeviceId)?.DisplayName ?? p.Scan.DeviceId ?? string.Empty;

    /// <summary>Favori profiller (karşılama hızlı seçimi için) / favourites for quick pick.</summary>
    public IReadOnlyList<ScanProfile> FavoriteProfiles => SavedProfiles.Where(p => p.Favorite).ToList();

    private ScanProfile? ProfileById(Guid id) => SavedProfiles.FirstOrDefault(p => p.Id == id);

    internal ICommand ScanCommandForProfile(Guid id) => new ProfileScanCommand(this, id);

    private string ConflictName(ShortcutCheck result) =>
        result.ConflictsWith is { } action
            ? Localizer.Instance[$"Shortcut_Action_{action}"]
            : ProfileById(result.ConflictsWithProfile ?? Guid.Empty)?.Name ?? string.Empty;

    // ---------------------------------------------------------------- komutlar

    [ObservableProperty]
    private string _newSettingsProfileName = string.Empty;

    [ObservableProperty]
    private string? _newSettingsProfileError;

    [RelayCommand(CanExecute = nameof(CanAddProfile))]
    private void QuickAddProfile()
    {
        var name = ScanProfiles.NormalizeName(NewSettingsProfileName);
        var problem = ScanProfiles.CheckName(name, SavedProfiles);
        if (problem != ProfileNameProblem.None)
        {
            NewSettingsProfileError = Localizer.Instance["Profile_NameError_" + problem];
            return;
        }
        NewSettingsProfileName = string.Empty;
        NewSettingsProfileError = null;
        var profile = CaptureProfile(Guid.NewGuid(), name);
        SavedProfiles.Add(profile);
        StoreProfiles(Settings.LastScanProfileId);
        RebuildProfileRows();
        QuickAddProfileCommand.NotifyCanExecuteChanged();
        NewProfileCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ApplySettingsProfileName(ProfileRowViewModel? row)
    {
        if (row is null || ProfileById(row.Id) is not { } p) return;
        var name = ScanProfiles.NormalizeName(row.EditableName);
        var problem = ScanProfiles.CheckName(name, SavedProfiles, p.Id);
        if (problem != ProfileNameProblem.None)
        {
            row.NameError = Localizer.Instance["Profile_NameError_" + problem];
            return;
        }
        row.NameError = null;
        ReplaceProfile(p, p with { Name = name });
    }

    [RelayCommand]
    private void ToggleProfileFavorite(ProfileRowViewModel? row)
    {
        if (row is null || ProfileById(row.Id) is not { } p)
        {
            return;
        }

        ReplaceProfile(p, p with { Favorite = !p.Favorite });
    }

    /// <summary>P018A: profile özgü otomatik eğrilik düzeltme anahtarı; yalnızca sonraki taramaları etkiler.</summary>
    [RelayCommand]
    private void ToggleProfileAutoDeskew(ProfileRowViewModel? row)
    {
        if (row is null || ProfileById(row.Id) is not { } p)
        {
            return;
        }

        ReplaceProfile(p, p with { AutoDeskew = !p.AutoDeskew });
    }

    /// <summary>P018A: profile özgü otomatik kırpma anahtarı; yalnızca sonraki taramaları etkiler.</summary>
    [RelayCommand]
    private void ToggleProfileAutoCrop(ProfileRowViewModel? row)
    {
        if (row is null || ProfileById(row.Id) is not { } p)
        {
            return;
        }

        ReplaceProfile(p, p with { AutoCrop = !p.AutoCrop });
    }

    /// <summary>P018A: profile özgü boş sayfa adayı işaretleme anahtarı; hiçbir şeyi otomatik silmez.</summary>
    [RelayCommand]
    private void ToggleProfileAutoBlankDetect(ProfileRowViewModel? row)
    {
        if (row is null || ProfileById(row.Id) is not { } p)
        {
            return;
        }

        ReplaceProfile(p, p with { AutoBlankDetect = !p.AutoBlankDetect });
    }

    // ---------------------------------------------------------------- otomatik kaydetme (P018B)

    /// <summary>
    /// Açık/kapalı anahtarı: açarken kullanıcının o anda bir klasör seçmesi şarttır (örtük/varsayılan klasör yok);
    /// iptal ederse otomatik kaydetme kapalı kalır. Kapatmak her zaman anında çalışır.
    /// Turning it on requires picking a folder right now (no implicit default folder); cancelling leaves it off.
    /// </summary>
    [RelayCommand]
    private async Task ToggleProfileAutosave(ProfileRowViewModel? row)
    {
        if (row is null || ProfileById(row.Id) is not { } p)
        {
            return;
        }

        if (p.Autosave.Enabled)
        {
            ReplaceProfile(p, p with { Autosave = p.Autosave with { Enabled = false } });
            return;
        }

        if (!string.IsNullOrEmpty(p.Autosave.Folder))
        {
            // Klasör zaten seçili (önceden kapatılmıştı): yeniden sormadan açılır / a known folder re-enables at once
            ReplaceProfile(p, p with { Autosave = p.Autosave with { Enabled = true } });
            return;
        }

        var folder = await PickAutosaveFolderAsync(null).ConfigureAwait(true);
        if (folder is null)
        {
            return;
        }

        ReplaceProfile(p, p with { Autosave = p.Autosave with { Enabled = true, Folder = folder } });
    }

    /// <summary>
    /// Yalnızca klasörü günceller; <see cref="AutosaveOptions.Enabled"/>'a ASLA dokunmaz — kapalıyken klasör
    /// değişikliği otomatik kaydetmeyi kendiliğinden açmaz (manager bulgusu #3). Seçici iptal edilirse hiçbir
    /// şey değişmez.
    /// Only updates the folder; NEVER touches <see cref="AutosaveOptions.Enabled"/> — changing the folder while
    /// disabled never auto-enables autosave. Cancelling the picker leaves everything unchanged.
    /// </summary>
    [RelayCommand]
    private async Task ChangeProfileAutosaveFolder(ProfileRowViewModel? row)
    {
        if (row is null || ProfileById(row.Id) is not { } p)
        {
            return;
        }

        var folder = await PickAutosaveFolderAsync(p.Autosave.Folder).ConfigureAwait(true);
        if (folder is null)
        {
            return;
        }

        ReplaceProfile(p, p with { Autosave = p.Autosave with { Folder = folder } });
    }

    /// <summary>Dosya adı şablonunu doğrular ve kaydeder (TR/EN önizleme zaten anlık gösterilir) / validates and saves the filename template.</summary>
    [RelayCommand]
    private void ApplyProfileAutosaveTemplate(ProfileRowViewModel? row)
    {
        if (row is null || ProfileById(row.Id) is not { } p)
        {
            return;
        }

        var normalized = AutosaveNaming.NormalizeTemplate(row.AutosaveTemplateText);
        ReplaceProfile(p, p with { Autosave = p.Autosave with { FileNameTemplate = normalized } });
    }

    /// <summary>Düzenleme kutusunu son kaydedilen şablona geri döndürür / reverts the edit box to the last saved template.</summary>
    [RelayCommand]
    private static void CancelProfileAutosaveTemplate(ProfileRowViewModel? row)
    {
        if (row is not null)
        {
            row.AutosaveTemplateText = row.AutosaveTemplate;
        }
    }

    private async Task<string?> PickAutosaveFolderAsync(string? startFolder)
    {
        if (_documents?.Dialogs is not { } dialogs)
        {
            return null;
        }

        return await dialogs.PickFolderAsync(Localizer.Instance["Profile_Autosave_PickFolder"], startFolder)
            .ConfigureAwait(true);
    }

    /// <summary>PDF → JPEG → PNG → TIFF → PDF; mevcut dışa aktarma motoruyla uyumlu dört biçim arasında döner.</summary>
    [RelayCommand]
    private void CycleProfileAutosaveFormat(ProfileRowViewModel? row)
    {
        if (row is null || ProfileById(row.Id) is not { } p)
        {
            return;
        }

        var next = p.Autosave.Format switch
        {
            AutosaveFormat.Pdf => AutosaveFormat.Jpeg,
            AutosaveFormat.Jpeg => AutosaveFormat.Png,
            AutosaveFormat.Png => AutosaveFormat.Tiff,
            _ => AutosaveFormat.Pdf,
        };
        ReplaceProfile(p, p with { Autosave = p.Autosave with { Format = next } });
    }

    [RelayCommand]
    private void DuplicateProfile(ProfileRowViewModel? row)
    {
        if (row is null || !CanAddProfile || ProfileById(row.Id) is not { } p)
        {
            return;
        }

        var baseName = Localizer.Instance.Format("Profile_CopyName_Format", p.Name);
        var name = ScanProfiles.NormalizeName(baseName);
        if (name.Length > ScanProfiles.MaxNameLength)
        {
            name = name[..ScanProfiles.MaxNameLength].TrimEnd();
        }

        for (var n = 2; ScanProfiles.CheckName(name, SavedProfiles) != ProfileNameProblem.None && n < 1000; n++)
        {
            var suffix = $" {n}";
            name = ScanProfiles.NormalizeName(baseName);
            name = (name.Length + suffix.Length > ScanProfiles.MaxNameLength ? name[..(ScanProfiles.MaxNameLength - suffix.Length)] : name) + suffix;
        }

        // Çoğaltma: ayarlar ve tarayıcı kopyalanır; favori ve kısayol KOPYALANMAZ (kısayol tektir)
        SavedProfiles.Add(p with { Id = Guid.NewGuid(), Name = name, Favorite = false });
        StoreProfiles(Settings.LastScanProfileId);
        RebuildProfileRows();
        QuickAddProfileCommand.NotifyCanExecuteChanged();
        NewProfileCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ArmProfileDelete(ProfileRowViewModel? row)
    {
        foreach (var r in ProfileRows)
        {
            r.IsDeleteArmed = r == row;
        }
    }

    [RelayCommand]
    private void ConfirmProfileDelete(ProfileRowViewModel? row)
    {
        if (row is null || ProfileById(row.Id) is not { } p)
        {
            return;
        }

        CancelShortcutCapture();
        _applyingProfile = true;
        var wasSelected = SelectedSavedProfile?.Id == p.Id;
        SavedProfiles.Remove(p);
        if (wasSelected)
        {
            SelectedSavedProfile = null;
        }

        _applyingProfile = false;
        var last = wasSelected ? null : Settings.LastScanProfileId;
        StoreProfiles(last);
        AppShortcuts.Live.ClearProfile(p.Id); // profil silinince kısayolu temizlenir
        PersistShortcuts();
        RebuildProfileRows();
        NotifyProfileState();
        NewProfileCommand.NotifyCanExecuteChanged();
        QuickAddProfileCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private static void CancelProfileDelete(ProfileRowViewModel? row)
    {
        if (row is not null)
        {
            row.IsDeleteArmed = false;
        }
    }

    [RelayCommand]
    private void BeginProfileShortcutCapture(ProfileRowViewModel? row)
    {
        CancelShortcutCapture();
        if (row is null)
        {
            return;
        }

        _capturingProfile = row;
        row.IsCapturing = true;
        ShortcutMessage = Localizer.Instance["Shortcut_Press"];
        OnPropertyChanged(nameof(IsCapturingShortcut));
    }

    [RelayCommand]
    private void ClearProfileShortcut(ProfileRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        CancelShortcutCapture();
        AppShortcuts.Live.ClearProfile(row.Id);
        PersistShortcuts();
        ShortcutMessage = null;
    }

    private bool HandleProfileShortcutKey(ProfileRowViewModel row, Key key, KeyModifiers modifiers)
    {
        if (key == Key.Escape)
        {
            CancelShortcutCapture();
            return true;
        }

        var loc = Localizer.Instance;
        var result = AppShortcuts.Live.TryAssignProfile(row.Id, new KeyGesture(key, modifiers));
        switch (result.Outcome)
        {
            case ShortcutOutcome.ModifierOnly:
                return true;
            case ShortcutOutcome.Ok:
            case ShortcutOutcome.Unchanged:
                row.IsCapturing = false;
                _capturingProfile = null;
                OnPropertyChanged(nameof(IsCapturingShortcut));
                if (result.Outcome == ShortcutOutcome.Ok)
                {
                    PersistShortcuts();
                }

                ShortcutMessage = loc.Format("Shortcut_Changed", row.Name, row.ShortcutText);
                return true;
            case ShortcutOutcome.Conflict:
                ShortcutMessage = loc.Format("Shortcut_Conflict", ConflictName(result));
                return true;
            case ShortcutOutcome.NeedsModifier:
                ShortcutMessage = loc["Shortcut_NeedsModifier"];
                return true;
            case ShortcutOutcome.KeyNotAllowed:
                ShortcutMessage = loc["Shortcut_KeyNotAllowed"];
                return true;
            default:
                ShortcutMessage = loc["Shortcut_Reserved"];
                return true;
        }
    }

    private void ReplaceProfile(ScanProfile oldProfile, ScanProfile newProfile)
    {
        var index = SavedProfiles.IndexOf(oldProfile);
        if (index < 0)
        {
            return;
        }

        var wasSelected = SelectedSavedProfile == oldProfile;
        _applyingProfile = true;
        SavedProfiles[index] = newProfile;
        if (wasSelected)
        {
            SelectedSavedProfile = newProfile;
        }

        _applyingProfile = false;
        StoreProfiles(Settings.LastScanProfileId);
        RebuildProfileRows();
        NotifyProfileState();
    }

    // ---------------------------------------------------------------- profil kısayoluyla doğrudan tarama

    /// <summary>
    /// Profil kısayolu: profilin kendi tarayıcısı bağlı ve hazırsa ayarlarını yükleyip taramayı doğrudan başlatır. Cihaz
    /// yoksa açık uyarı verilir ve BAŞKA bir cihazla tarama yapılmaz.
    /// </summary>
    internal async Task ScanWithProfileAsync(Guid profileId)
    {
        if (ProfileById(profileId) is not { } profile || IsAnyDialogOpen || IsOnboardingVisible || IsBusy || IsScanInProgress)
        {
            return;
        }

        var loc = Localizer.Instance;
        if (_scanner is null)
        {
            SetScanMessage(loc["Profile_Scan_NoService"], loc["Profile_Scan_NoServiceBody"], isError: true);
            return;
        }

        if (IsDetecting)
        {
            SetScanMessage(loc["Profile_Scan_Detecting"], loc["Profile_Scan_DetectingBody"], isError: false);
            return;
        }

        if (profile.Scan.DeviceId is not { } id)
        {
            SetScanMessage(loc.Format("Profile_Scan_NoDevice_Format", profile.Name), loc["Profile_Scan_NoDeviceBody"], isError: false);
            return;
        }

        var device = ScanPanel.Devices.FirstOrDefault(d => d.Id == id && d.Driver == profile.Scan.Driver)
                     ?? ScanPanel.Devices.FirstOrDefault(d => d.Id == id);
        if (device is null)
        {
            SetScanMessage(loc.Format("Profile_Scan_Unavailable_Format", profile.Name), loc["Profile_Scan_UnavailableBody"], isError: false);
            return;
        }

        ApplyProfile(profile);
        if (ScanPanel.SelectedDevice != device)
        {
            return;
        }

        await LoadCapabilitiesAsync(device, CancellationToken.None).ConfigureAwait(true);
        ScanPanel.Apply(profile.Scan);

        // Yetenek yeniden yüklemesi ve yeniden uygulama ara ayar bildirimleri doğurur; bunlar kasıtlı profil-tarama
        // akışının PARÇASIDIR ve niyeti bozmamalı — bu yüzden akışın gerçek sonunda açıkça yeniden doğrulanır.
        // Capability reload and reapplying settings fire intermediate change notifications that are PART of this
        // deliberate profile-scan flow and must not break intent — so it is explicitly reaffirmed at the true end.
        _activeAutosaveProfileId = profile.Id;
        if (IsWelcomeVisible)
        {
            NewScanCommand.Execute(null);
        }
        else
        {
            StartScanIfReady();
        }
    }
}
