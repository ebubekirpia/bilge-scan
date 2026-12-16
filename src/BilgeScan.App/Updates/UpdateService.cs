using BilgeScan.Core.Updates;
using BilgeScan.Infrastructure.Settings;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace BilgeScan.App.Updates;

/// <summary>Güncelleme durumu / update phase.</summary>
public enum UpdatePhase
{
    /// <summary>Bu kopya Velopack ile kurulmamış (geliştirme veya eski paket) ya da güven anahtarı yok / not updatable.</summary>
    Unsupported,
    Idle,
    Checking,
    UpToDate,
    /// <summary>Doğrulanmış teklif hazır; paket baytı henüz indirilmedi. Yalnızca <see cref="UpdateService.DownloadAsync"/>
    /// paket ister. Verified offer ready; no package byte fetched yet. Only DownloadAsync requests one.</summary>
    Available,
    Downloading,
    /// <summary>İndirildi ve doğrulandı; kapanınca veya kullanıcı isteyince kurulur / downloaded and verified.</summary>
    Ready,
    /// <summary>Sunucuya ulaşılamadı; uygulama etkilenmez / server unreachable.</summary>
    Offline,
    /// <summary>Doğrulama başarısız (imza, özet, sıra) — paket reddedildi / trust verification failed.</summary>
    Rejected,
    NotEnoughSpace,
    Failed,
    /// <summary>Delta planlanmıştı ama Velopack tam pakete düşmek istedi ve kullanıcı bunu ayrıca onaylamadı; hiçbir tam
    /// paket baytı indirilmedi / a delta was planned but Velopack needed the full package and the user had not separately
    /// authorized it; no full-package byte was downloaded.</summary>
    FullFallbackBlocked,
    Cancelled,
    OfferChanged,
}

/// <summary>Güncelleme servisinin bağımlılıkları (testte değiştirilebilir) / service dependencies.</summary>
public sealed record UpdateServiceOptions
{
    public required Uri BaseUri { get; init; }

    public required IReadOnlyList<UpdateTrustKey> Keys { get; init; }

    public required UpdateStateStore StateStore { get; init; }

    public bool AllowLoopbackHttp { get; init; }

    public string Product { get; init; } = UpdateTrustStore.Product;

    public string PackId { get; init; } = UpdateTrustStore.PackId;

    public string Os { get; init; } = "win";

    public string Arch { get; init; } = "x64";

    public TimeProvider Clock { get; init; } = TimeProvider.System;

    public IFileDownloader Downloader { get; init; } = new HttpClientFileDownloader();

    /// <summary>Test: Velopack konum bulucu / locator override for tests.</summary>
    public IVelopackLocator? Locator { get; init; }

    /// <summary>Boş disk alanı (bayt) sağlayıcı; null: gerçek sürücü / free space provider.</summary>
    public Func<string, long>? FreeSpace { get; init; }

    /// <summary>Delta paketleri kapat (test: tam paket senaryosu) / disable deltas.</summary>
    public bool DisableDeltas { get; init; }

    public TimeSpan CheckTimeout { get; init; } = TimeSpan.FromSeconds(20);
}

/// <summary>
/// Otomatik güncelleme (P008A/P009D). Keşif (metaveri: imzalı manifest + feed) indirmeden ayrılmıştır: açılış ve elle denetim
/// yalnızca <see cref="CheckForUpdatesAsync"/> çağırır ve hiçbir paket baytı istemez; indirme yalnızca kullanıcının açık
/// "indir" komutuyla, teklifin tam sürüm/kanal/manifest kimliğine bağlı onayla (<see cref="DownloadAsync"/>) başlar. Delta
/// planlanmışken Velopack'in tam pakete düşmesi, ayrı onay olmadan <see cref="SignedUpdateSource.Authorize"/> sınırında
/// durdurulur (bkz. UpdateOffer.cs). Açılışı geciktirmez, internet yokken sessizce atlanır, uygulamayı asla zorla kapatmaz.
/// Discovery is split from download: startup and manual checks only call CheckForUpdatesAsync (metadata only, zero package
/// requests); downloading starts only on an explicit user command whose consent is bound to the offer's exact
/// version/channel/manifest identity. A delta-planned download that needs the full package is stopped at the
/// SignedUpdateSource.Authorize boundary unless separately authorized. Never off the startup path, silent offline, never
/// force-closes.
/// </summary>
public sealed class UpdateService
{
    private readonly UpdateServiceOptions _options;
    private readonly object _gate = new();
    private UpdateManager? _manager;
    private UpdateInfo? _info;
    private SignedUpdateSource? _pendingSource;
    private CancellationTokenSource? _downloadCancel;
    private bool _running;

    public UpdateService(UpdateServiceOptions options)
    {
        _options = options;
        IsInstalled = SafeIsInstalled(options.Locator, out var installedChannel, out var currentVersion, out var isPortable);
        InstalledChannel = UpdateChannels.FromVelopackChannel(installedChannel);
        CurrentVersion = currentVersion;
        IsPortable = isPortable;
        Phase = IsInstalled && options.Keys.Count > 0 ? UpdatePhase.Idle : UpdatePhase.Unsupported;
    }

    public event EventHandler? Changed;

    public bool IsInstalled { get; }

    public bool IsPortable { get; }

    public bool HasTrustedKey => _options.Keys.Count > 0;

    /// <summary>Kurulu paketin kanalı (<c>stable</c>/<c>beta</c>) / installed channel.</summary>
    public string? InstalledChannel { get; }

    public string? CurrentVersion { get; }

    public UpdatePhase Phase { get; private set; }

    /// <summary>Doğrulanmış, indirilmeye hazır teklif (<see cref="UpdatePhase.Available"/> ve sonrasında) / the verified offer.</summary>
    public UpdateOffer? Offer { get; private set; }

    public string? AvailableVersion => Offer?.Version;

    public int Progress { get; private set; }

    /// <summary>Kullanılan sürüm, manifestteki güvenlik alt sınırının altında / below the security floor.</summary>
    public bool IsSecurityUpdate { get; private set; }

    public string? LastDetail { get; private set; }

    public string? ActiveChannel { get; private set; }

    /// <summary>Son indirmede kullanılan delta sayısı (0: tam paket) / deltas used in the last download.</summary>
    public int DeltaCount { get; private set; }

    private int MaxDeltas => _options.DisableDeltas ? -1 : 10;

    /// <summary>
    /// Velopack'in gerçekten kullanacağı delta sayısı (UpdateManager.DownloadUpdatesAsync kuralı): taban paket yoksa, delta sayısı
    /// sınırı aşarsa (negatif sınır = delta kapalı) veya deltaların toplamı tam paketten büyükse tam paket indirilir → 0.
    /// The number of deltas Velopack will actually apply, mirroring its fallback rule.
    /// </summary>
    internal static int PlannedDeltaCount(bool hasBase, int count, long deltasSize, long fullSize, int maxDeltas) =>
        hasBase && count > 0 && count <= maxDeltas && deltasSize <= fullSize ? count : 0;

    public bool IsBusy
    {
        get
        {
            lock (_gate)
            {
                return _running;
            }
        }
    }

    /// <summary>
    /// Denetle: yalnızca imzalı manifest + feed metaverisi (hiçbir paket baytı istenmez). Aynı anda tek işlem; bağlantı
    /// yoksa <see cref="UpdatePhase.Offline"/>. Varsa teklif <see cref="Offer"/>'da, aşama <see cref="UpdatePhase.Available"/>.
    /// Discovery only: signed manifest + feed metadata, zero package requests. One operation at a time.
    /// </summary>
    public async Task<UpdatePhase> CheckForUpdatesAsync(UpdateChannelPreference preference, CancellationToken cancel = default)
    {
        if (Phase == UpdatePhase.Unsupported)
        {
            return Phase;
        }

        lock (_gate)
        {
            if (_running)
            {
                return Phase;
            }

            _running = true;
        }

        try
        {
            if (Phase is UpdatePhase.Downloading or UpdatePhase.Ready)
            {
                return Phase;
            }

            Offer = null;
            _manager = null;
            _info = null;
            _pendingSource = null;
            IsSecurityUpdate = false;
            var channel = UpdateChannels.Resolve(preference, InstalledChannel);
            ActiveChannel = channel;
            var target = new UpdateTarget(_options.Product, _options.PackId, _options.Os, _options.Arch, channel);
            var store = _options.StateStore;
            var source = new SignedUpdateSource(
                UpdateChannels.ChannelFolder(_options.BaseUri, _options.Product, _options.Os, _options.Arch, channel),
                target, _options.Keys,
                () => store.Load().LastSequence(target.VelopackChannel),
                m => store.Save(store.Load().WithSequence(target.VelopackChannel, m.Sequence)),
                _options.Downloader, _options.Clock, _options.AllowLoopbackHttp);
            var updateOptions = new UpdateOptions
            {
                ExplicitChannel = target.VelopackChannel,
                AllowVersionDowngrade = false,
                MaximumDeltasBeforeFallback = MaxDeltas,
            };
            var manager = new UpdateManager(source, updateOptions, _options.Locator);

            Set(UpdatePhase.Checking);
            UpdateInfo? info;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                timeout.CancelAfter(_options.CheckTimeout);
                info = await manager.CheckForUpdatesAsync().WaitAsync(timeout.Token).ConfigureAwait(false);
            }

            var manifest = source.Manifest;
            IsSecurityUpdate = manifest?.MinimumSupportedVersion is { } floor && CurrentVersion is { } current
                && SemanticVersion.TryParse(floor, out var f) && SemanticVersion.TryParse(current, out var c) && c < f;
            if (info is null || info.IsDowngrade)
            {
                Offer = null;
                return Set(UpdatePhase.UpToDate);
            }

            var deltaSize = info.DeltasToTarget?.Sum(d => d.Size) ?? 0;
            var planned = PlannedDeltaCount(info.BaseRelease is not null, info.DeltasToTarget?.Length ?? 0, deltaSize,
                info.TargetFullRelease.Size, MaxDeltas);
            // A delta from another channel may require an entirely different base package.
            // Advertise only a full package for a cross-channel update before the user consents.
            if (!string.Equals(channel, InstalledChannel, StringComparison.Ordinal)) planned = 0;
            var plannedFull = planned == 0;

            var free = FreeBytes(PackagesDir());
            if (free is { } bytes && bytes < UpdateDiskPolicy.RequiredBytes(info.TargetFullRelease.Size))
            {
                LastDetail = $"boş alan {bytes / (1024 * 1024)} MB, gereken {UpdateDiskPolicy.RequiredBytes(info.TargetFullRelease.Size) / (1024 * 1024)} MB";
                return Set(UpdatePhase.NotEnoughSpace);
            }

            Offer = new UpdateOffer(info.TargetFullRelease.Version.ToString(), channel, manifest?.Sequence ?? 0,
                plannedFull ? 0 : deltaSize, info.TargetFullRelease.Size, plannedFull, IsSecurityUpdate, Fingerprint(manifest!));
            DeltaCount = planned;
            _manager = manager;
            _pendingSource = source;
            _info = info;
            return Set(UpdatePhase.Available);
        }
        catch (UpdateTrustException ex)
        {
            LastDetail = ex.Message;
            return Set(UpdatePhase.Rejected);
        }
        catch (Exception ex) when (IsOffline(ex))
        {
            LastDetail = ex.Message;
            return Set(UpdatePhase.Offline);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LastDetail = ex.GetType().Name + ": " + ex.Message;
            return Set(ex.InnerException is UpdateTrustException ? UpdatePhase.Rejected : UpdatePhase.Failed);
        }
        finally
        {
            lock (_gate)
            {
                _running = false;
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Kullanıcının açık "indir" komutu. Onay, <see cref="Available"/> aşamasındaki tekliften (sürüm/kanal/manifest sıra
    /// numarası) farklıysa (çift tıklama, kanal/manifest değişti) HİÇBİR paket baytı istenmeden sessizce yok sayılır; mevcut
    /// aşama/teklif değişmez (gerekirse kullanıcı arayüzü güncel teklifi gösterir). Delta planlanmışken Velopack yine de tam
    /// pakete düşmek isterse ve <paramref name="consent"/> bunu ayrıca onaylamadıysa hiçbir tam paket baytı indirilmeden
    /// <see cref="UpdatePhase.FullFallbackBlocked"/> döner (teklif korunur: kullanıcı tam onayla yeniden deneyebilir).
    /// Explicit user "download" command. A consent that doesn't match the current offer's version/channel/manifest
    /// sequence (double-click, changed channel/manifest) is silently ignored with zero package requests. If Velopack still
    /// needs the full package for a delta-planned offer and the consent didn't separately authorize that, returns
    /// FullFallbackBlocked with zero full-package bytes downloaded; the offer is kept so the user can re-authorize.
    /// </summary>
    public async Task<UpdatePhase> DownloadAsync(UpdateDownloadConsent consent, CancellationToken cancel = default)
    {
        if ((Phase != UpdatePhase.Available && !(Phase == UpdatePhase.FullFallbackBlocked && consent.AuthorizeFullFallback)) || Offer is not { } offer || _manager is null || _info is null || _pendingSource is null)
        {
            return Phase; // stale/double tıklama: sessizce yok sayılır, ağ isteği yok
        }

        if (!consent.Matches(offer))
        {
            LastDetail = "onay güncel teklifle uyuşmuyor; teklif değişmiş olabilir";
            return Phase; // sessizce yok sayılır, ağ isteği yok
        }

        lock (_gate)
        {
            if (_running)
            {
                return Phase;
            }

            _running = true;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        _downloadCancel = cts;
        try
        {
            // Re-read signed metadata before any payload. A changed publication requires fresh consent.
            Set(UpdatePhase.Downloading);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token))
            {
                timeout.CancelAfter(_options.CheckTimeout);
                await _pendingSource.GetReleaseFeed(Velopack.Logging.NullVelopackLogger.Instance, null,
                    _pendingSource.Manifest!.VelopackChannel, null, null).WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            cts.Token.ThrowIfCancellationRequested();
            if (!string.Equals(Fingerprint(_pendingSource.Manifest!), offer.ManifestFingerprint, StringComparison.Ordinal))
            {
                Offer = null;
                return Set(UpdatePhase.OfferChanged);
            }
            var authorizeFull = offer.PlannedFullPackage || consent.AuthorizeFullFallback;
            var required = offer.FullSizeBytes; // disk capacity includes the reconstructed full package
            var free = FreeBytes(PackagesDir());
            if (free is { } bytes && bytes < UpdateDiskPolicy.RequiredBytes(required))
            {
                LastDetail = $"boş alan {bytes / (1024 * 1024)} MB";
                return Set(UpdatePhase.NotEnoughSpace);
            }

            if (authorizeFull) DeltaCount = 0;
            var downloadInfo = authorizeFull
                ? new UpdateInfo(_info.TargetFullRelease, false, null, [])
                : _info;
            var allowed = (authorizeFull ? new[] { _info.TargetFullRelease } : _info.DeltasToTarget ?? [])
                .ToDictionary(a => a.FileName, StringComparer.Ordinal);
            _pendingSource.Authorize = entry => allowed.TryGetValue(entry.File, out var asset)
                && entry.Size == asset.Size && UpdateManifestVerifier.HashEquals(entry.Sha256, asset.SHA256);

            Progress = 0;
            Set(UpdatePhase.Downloading);
            await _manager.DownloadUpdatesAsync(downloadInfo, p =>
            {
                Progress = p;
                Changed?.Invoke(this, EventArgs.Empty);
            }, cts.Token).ConfigureAwait(false);
            return Set(UpdatePhase.Ready);
        }
        catch (Exception ex) when (ContainsConsentException(ex) && !cts.IsCancellationRequested)
        {
            LastDetail = ex.Message;
            return Set(UpdatePhase.FullFallbackBlocked);
        }
        catch (UpdateTrustException ex)
        {
            LastDetail = ex.Message;
            return Set(UpdatePhase.Rejected);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            LastDetail = "kullanıcı indirmeyi durdurdu";
            return Set(UpdatePhase.Cancelled);
        }
        catch (Exception ex) when (IsOffline(ex))
        {
            LastDetail = ex.Message;
            return Set(UpdatePhase.Offline);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Velopack özet denetimi (VerifyPackageChecksum) dahil her başarısızlık: indirilen dosya kullanılmaz
            LastDetail = ex.GetType().Name + ": " + ex.Message;
            return Set(ex.InnerException is UpdateTrustException ? UpdatePhase.Rejected : UpdatePhase.Failed);
        }
        finally
        {
            if (_pendingSource is not null)
            {
                _pendingSource.Authorize = null;
            }

            _downloadCancel = null;
            lock (_gate)
            {
                _running = false;
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Süren indirmeyi kullanıcı isteğiyle durdur (arayüzden erişilebilir) / cancel an in-progress download.</summary>
    public void CancelDownload() => _downloadCancel?.Cancel();

    /// <summary>
    /// Uygulamanın kendi kapanışı bittikten SONRA çağrılır: <paramref name="consentVersion"/> tam olarak indirilmiş/hazır
    /// sürümle eşleşmiyorsa hiçbir şey yapmaz (eski <c>InstallUpdatesOnExit=true</c> tek başına onay sayılmaz; her sürüm için
    /// kullanıcının ayrı seçimi gerekir). Must be called at the very end of a normal shutdown. consentVersion must match the
    /// exact ready version; a bare legacy flag is never treated as consent — each version needs its own explicit choice.
    /// </summary>
    public bool ApplyOnExitIfReady(string? consentVersion)
    {
        if (Phase != UpdatePhase.Ready || _manager is null || _info is null || consentVersion is null)
        {
            return false;
        }

        if (!string.Equals(_info.TargetFullRelease.Version.ToString(), consentVersion, StringComparison.Ordinal))
        {
            return false;
        }

        _manager.WaitExitThenApplyUpdates(_info.TargetFullRelease, silent: true, restart: false);
        return true;
    }

    /// <summary>Kullanıcı isteğiyle: hemen çık, kur, yeniden başlat (çağıran kaydedilmemiş iş olmadığını doğrular) / restart now.</summary>
    public void RestartAndApply()
    {
        if (Phase == UpdatePhase.Ready && _manager is not null && _info is not null)
        {
            _manager.ApplyUpdatesAndRestart(_info.TargetFullRelease);
        }
    }

    private UpdatePhase Set(UpdatePhase phase)
    {
        Phase = phase;
        Changed?.Invoke(this, EventArgs.Empty);
        return phase;
    }

    private string? PackagesDir()
    {
        try
        {
            var loc = _options.Locator ?? (VelopackLocator.IsCurrentSet ? VelopackLocator.Current : null);
            return loc?.PackagesDir;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private long? FreeBytes(string? folder)
    {
        if (string.IsNullOrEmpty(folder))
        {
            return null;
        }

        if (_options.FreeSpace is { } provider)
        {
            return provider(folder);
        }

        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string Fingerprint(UpdateManifest manifest) =>
        UpdateManifestVerifier.Sha256Hex(UpdateManifestBuilder.Serialize(manifest));

    internal bool TryResetForChannelChange()
    {
        lock (_gate)
        {
            if (_running) return false;
            if (Phase == UpdatePhase.Unsupported) return true;
            Offer = null;
            _manager = null;
            _info = null;
            _pendingSource = null;
            ActiveChannel = null;
            IsSecurityUpdate = false;
            Progress = 0;
            Phase = UpdatePhase.Idle;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private static bool ContainsConsentException(Exception ex) =>
        ex is UpdateConsentException
        || (ex is AggregateException aggregate && aggregate.InnerExceptions.Any(ContainsConsentException))
        || (ex.InnerException is { } inner && ContainsConsentException(inner));

    private static bool IsOffline(Exception ex) => ex switch
    {
        HttpRequestException => true,
        TimeoutException => true,
        TaskCanceledException => true,
        OperationCanceledException => true,
        System.Net.Sockets.SocketException => true,
        _ => ex.InnerException is { } inner && IsOffline(inner),
    };

    private static bool SafeIsInstalled(IVelopackLocator? locator, out string? channel, out string? version, out bool portable)
    {
        channel = null;
        version = null;
        portable = false;
        try
        {
            var loc = locator ?? (VelopackLocator.IsCurrentSet ? VelopackLocator.Current : null);
            if (loc?.CurrentlyInstalledVersion is null || string.IsNullOrEmpty(loc.UpdateExePath) || !File.Exists(loc.UpdateExePath))
            {
                return false;
            }

            channel = loc.Channel;
            version = loc.CurrentlyInstalledVersion.ToString();
            portable = loc.IsPortable;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }
}
