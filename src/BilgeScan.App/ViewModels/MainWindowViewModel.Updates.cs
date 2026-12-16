using Avalonia.Threading;
using BilgeScan.App.Localization;
using BilgeScan.App.Updates;
using BilgeScan.Core.Settings;
using BilgeScan.Core.Updates;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Ayarlar + karşılama/çalışma alanı göstergesi → Güncellemeler (P008A/P009D). Keşif indirmeden ayrıdır: otomatik ve elle
/// denetim yalnızca metaveri getirir (<see cref="CheckForUpdatesNowAsync"/>); indirme yalnızca kullanıcının "İndir"
/// tıklamasıyla, teklifin tam kimliğine bağlı onayla başlar. "Sonra" bu oturum için göstergeyi susturur (ayarlardan teklif
/// hâlâ erişilebilir). Kurulum, yalnızca o indirilen sürüm için açık seçimle (şimdi / kapanınca / sonra) yapılır; eski
/// InstallUpdatesOnExit tek başına onay sayılmaz. Yeniden başlatma tarama/dışa aktarma sürerken veya kaydedilmemiş belge
/// varken yapılmaz; uygulama zorla kapatılmaz.
/// Settings + welcome/workspace indicator → Updates. Discovery is split from download: auto/manual checks fetch metadata
/// only; downloading starts only on an explicit "Download" click bound to the offer's exact identity. "Later" mutes the
/// indicator for this session (the offer stays reachable from settings). Install happens only via an explicit per-version
/// choice (now / on exit / later); the legacy InstallUpdatesOnExit flag alone is never consent. Never restarts while
/// busy/unsaved; the app is never force-closed.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private UpdateService? _updates;
    private bool _updateLaterThisSession;

    /// <summary>Güncelleme servisini bağlar (App) / attach the update service.</summary>
    internal void AttachUpdates(UpdateService service)
    {
        _updates = service;
        service.Changed += (_, _) => Dispatcher.UIThread.Post(RaiseUpdateProperties);
        RaiseUpdateProperties();
    }

    internal UpdateService? Updates => _updates;

    /// <summary>Bu kopya otomatik güncellenebilir mi / is this copy updatable.</summary>
    public bool IsUpdateSupported => _updates?.Phase is not (null or UpdatePhase.Unsupported);

    public bool AutoCheckForUpdates
    {
        get => Settings.AutoCheckForUpdates;
        set
        {
            if (value != Settings.AutoCheckForUpdates)
            {
                Persist(Settings with { AutoCheckForUpdates = value });
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Beta sürümlerini al / receive beta releases.</summary>
    public bool IsBetaChannel
    {
        get => UpdateChannels.Resolve(Settings.UpdateChannel, _updates?.InstalledChannel) == UpdateChannels.Beta;
        set
        {
            if (value != IsBetaChannel && (_updates?.TryResetForChannelChange() ?? true))
            {
                Persist(Settings with { UpdateChannel = value ? UpdateChannelPreference.Beta : UpdateChannelPreference.Stable, InstallChoice = UpdateInstallChoice.None, InstallChoiceVersion = null });
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Hazır güncelleme normal kapanışta kurulsun mu (bu sürüme özgü seçim) / install the ready update on normal exit.</summary>
    public bool InstallOnExitForReadyVersion
    {
        get => Settings.InstallChoice == UpdateInstallChoice.OnExit
            && string.Equals(Settings.InstallChoiceVersion, _updates?.AvailableVersion, StringComparison.Ordinal);
        set
        {
            if (!IsUpdateReady || value == InstallOnExitForReadyVersion)
            {
                return;
            }

            Persist(Settings with
            {
                InstallChoice = value ? UpdateInstallChoice.OnExit : UpdateInstallChoice.None,
                InstallChoiceVersion = value ? _updates!.AvailableVersion : null,
            });
            OnPropertyChanged();
        }
    }

    public bool IsUpdateReady => _updates?.Phase == UpdatePhase.Ready;
    public bool CanChangeUpdateChannel => IsUpdateSupported && _updates?.IsBusy == false;

    public bool IsUpdateAvailable => _updates?.Phase == UpdatePhase.Available;

    public bool IsUpdateDownloading => _updates?.Phase == UpdatePhase.Downloading;

    public bool IsFullFallbackBlocked => _updates?.Phase == UpdatePhase.FullFallbackBlocked;

    /// <summary>Doğrulanmış teklif (sürüm, kanal, boyutlar, güvenlik bayrağı) / the verified offer, if any.</summary>
    public UpdateOffer? Offer => _updates?.Offer;

    public int UpdateProgress => _updates?.Progress ?? 0;

    /// <summary>
    /// Karşılama ve çalışma alanı köşesindeki rahatsız etmeyen gösterge görünür mü / the unobtrusive welcome+workspace
    /// corner indicator is visible.
    /// </summary>
    public bool ShowUpdateIndicator => _updates?.Phase switch
    {
        UpdatePhase.Available => !_updateLaterThisSession,
        UpdatePhase.Downloading or UpdatePhase.Ready or UpdatePhase.FullFallbackBlocked => true,
        _ => false,
    };

    public bool ShowUpdateOfferCard => IsUpdateAvailable && ShowUpdateIndicator;

    [RelayCommand]
    private void OpenUpdateSettings()
    {
        OpenSettings();
        SelectedSettingsCategoryOption = SettingsCategoryOptions.Single(o => o.Value is SettingsCategory.SecurityUpdate);
    }

    public string UpdateIndicatorText
    {
        get
        {
            var loc = Localizer.Instance;
            return _updates?.Phase switch
            {
                UpdatePhase.Available => loc["Update_Indicator_Available"],
                UpdatePhase.Downloading => loc.Format("Update_Downloading", Offer?.Version ?? "", UpdateProgress),
                UpdatePhase.Ready => loc.Format("Update_Indicator_Ready", Offer?.Version ?? _updates.AvailableVersion ?? ""),
                UpdatePhase.FullFallbackBlocked => loc["Update_Indicator_FullFallbackBlocked"],
                _ => string.Empty,
            } ?? string.Empty;
        }
    }

    public string UpdateStatusText
    {
        get
        {
            var loc = Localizer.Instance;
            if (_updates is null || _updates.Phase == UpdatePhase.Unsupported)
            {
                return _updates is { IsInstalled: true, HasTrustedKey: false } ? loc["Update_NoKey"] : loc["Update_Unsupported"];
            }

            var version = _updates.CurrentVersion ?? Info.Version;
            return _updates.Phase switch
            {
                UpdatePhase.Checking => loc["Update_Checking"],
                UpdatePhase.UpToDate => loc.Format("Update_UpToDate", version),
                UpdatePhase.Available when Offer is { } o => loc.Format(
                    o.PlannedFullPackage ? "Update_Available_Full" : "Update_Available_Delta",
                    o.Version, FormatSize(o.PlannedFullPackage ? o.FullSizeBytes : o.DeltaSizeBytes)),
                UpdatePhase.Downloading => loc.Format("Update_Downloading", Offer?.Version ?? "", _updates.Progress),
                UpdatePhase.Ready => loc.Format("Update_Ready", Offer?.Version ?? _updates.AvailableVersion ?? ""),
                UpdatePhase.FullFallbackBlocked => loc.Format("Update_FullFallbackBlocked", Offer?.FullSizeBytes is { } f ? FormatSize(f) : "?"),
                UpdatePhase.Offline => loc["Update_Offline"],
                UpdatePhase.Rejected => loc["Update_Rejected"],
                UpdatePhase.NotEnoughSpace => loc["Update_NoSpace"],
                UpdatePhase.Failed => loc["Update_Failed"],
                UpdatePhase.Cancelled => loc["Update_Cancelled"],
                UpdatePhase.OfferChanged => loc["Update_OfferChanged"],
                _ => loc.Format("Update_Current", version),
            };
        }
    }

    private static string FormatSize(long bytes) => bytes <= 0 ? "?" : $"{bytes / 1_000_000.0:0.00} MB ({bytes:N0} B)";

    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private async Task CheckForUpdatesNowAsync()
    {
        if (_updates is null)
        {
            return;
        }

        _updateLaterThisSession = false;
        await _updates.CheckForUpdatesAsync(Settings.UpdateChannel).ConfigureAwait(true);
        RaiseUpdateProperties();
    }

    private bool CanCheckForUpdates => IsUpdateSupported && _updates?.IsBusy == false
        && _updates?.Phase is not (UpdatePhase.Downloading or UpdatePhase.Ready);

    /// <summary>Kullanıcının açık "İndir" komutu: onay yalnızca gösterilen teklife bağlıdır / explicit "Download" command.</summary>
    [RelayCommand(CanExecute = nameof(CanDownloadUpdate))]
    private async Task DownloadUpdateAsync() => await DownloadWithConsentAsync(authorizeFullFallback: false).ConfigureAwait(true);

    /// <summary>Delta başarısız olursa tam paketi de indirmeye ayrı onay / separately authorize the larger full package too.</summary>
    [RelayCommand(CanExecute = nameof(IsFullFallbackBlocked))]
    private async Task DownloadFullPackageAsync() => await DownloadWithConsentAsync(authorizeFullFallback: true).ConfigureAwait(true);

    private async Task DownloadWithConsentAsync(bool authorizeFullFallback)
    {
        if (_updates?.Offer is not { } offer)
        {
            return;
        }

        var consent = new UpdateDownloadConsent(offer.Version, offer.Channel, offer.ManifestSequence, authorizeFullFallback, offer.ManifestFingerprint);
        await _updates.DownloadAsync(consent).ConfigureAwait(true);
        RaiseUpdateProperties();
    }

    private bool CanDownloadUpdate => IsUpdateAvailable && _updates?.IsBusy == false;
    private bool CanDismissUpdate => IsUpdateAvailable && !_updateLaterThisSession;

    [RelayCommand(CanExecute = nameof(IsUpdateDownloading))]
    private void CancelUpdateDownload() => _updates?.CancelDownload();

    /// <summary>"Sonra": bu oturum için göstergeyi sustur; teklif ayarlarda erişilebilir kalır / mute the indicator for this session.</summary>
    [RelayCommand(CanExecute = nameof(CanDismissUpdate))]
    private void DismissUpdateForSession()
    {
        _updateLaterThisSession = true;
        RaiseUpdateProperties();
    }

    [RelayCommand(CanExecute = nameof(CanRestartToUpdate))]
    private void RestartToUpdate()
    {
        if (CanRestartToUpdate)
        {
            _updates!.RestartAndApply();
        }
    }

    /// <summary>Yeniden başlatma güvenli mi: tarama/dışa aktarma yok, kaydedilmemiş belge yok / safe to restart now.</summary>
    private bool CanRestartToUpdate => IsUpdateReady && !IsBusy && !IsScanInProgress && !(HasPages && IsDocumentDirty);

    /// <summary>Kaydedilmemiş belge veya süren iş varsa açıklama / why restart is not available.</summary>
    public bool ShowRestartBlockedHint => IsUpdateReady && !CanRestartToUpdate;

    /// <summary>Açılıştan sonra bir kez arka planda denetim (ayar açıksa); yalnızca metaveri — hiçbir paket indirmez.
    /// One background check after startup (if enabled); metadata only, never downloads a package.</summary>
    internal async Task RunScheduledUpdateCheckAsync()
    {
        if (_updates is null || !Settings.AutoCheckForUpdates || !IsUpdateSupported)
        {
            return;
        }

        await _updates.CheckForUpdatesAsync(Settings.UpdateChannel).ConfigureAwait(true);
    }

    /// <summary>Uygulama kapanırken: bu indirilmiş sürüm için kullanıcının açık "kapanınca kur" seçimiyle eşleşmiyorsa hiçbir
    /// şey yapılmaz / on exit: does nothing unless the user explicitly chose "install on exit" for this exact version.</summary>
    internal bool ApplyUpdateOnExitIfConsented() =>
        Settings.InstallChoice == UpdateInstallChoice.OnExit
        && _updates?.ApplyOnExitIfReady(Settings.InstallChoiceVersion) == true;

    private void RaiseUpdateProperties()
    {
        OnPropertyChanged(nameof(IsUpdateSupported));
        OnPropertyChanged(nameof(IsUpdateReady));
        OnPropertyChanged(nameof(IsUpdateAvailable));
        OnPropertyChanged(nameof(IsUpdateDownloading));
        OnPropertyChanged(nameof(IsFullFallbackBlocked));
        OnPropertyChanged(nameof(Offer));
        OnPropertyChanged(nameof(UpdateProgress));
        OnPropertyChanged(nameof(ShowUpdateIndicator));
        OnPropertyChanged(nameof(ShowUpdateOfferCard));
        OnPropertyChanged(nameof(UpdateIndicatorText));
        OnPropertyChanged(nameof(UpdateStatusText));
        OnPropertyChanged(nameof(IsBetaChannel));
        OnPropertyChanged(nameof(CanChangeUpdateChannel));
        OnPropertyChanged(nameof(InstallOnExitForReadyVersion));
        OnPropertyChanged(nameof(ShowRestartBlockedHint));
        CheckForUpdatesNowCommand.NotifyCanExecuteChanged();
        DownloadUpdateCommand.NotifyCanExecuteChanged();
        DownloadFullPackageCommand.NotifyCanExecuteChanged();
        CancelUpdateDownloadCommand.NotifyCanExecuteChanged();
        DismissUpdateForSessionCommand.NotifyCanExecuteChanged();
        RestartToUpdateCommand.NotifyCanExecuteChanged();
    }
}
