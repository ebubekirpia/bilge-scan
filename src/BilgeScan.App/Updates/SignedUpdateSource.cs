using System.Security.Cryptography;
using System.Text;
using BilgeScan.Core.Updates;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace BilgeScan.App.Updates;

/// <summary>Güven zinciri hatası: imza, hedef, süre, sıra veya özet uyuşmazlığı / trust-chain failure.</summary>
public sealed class UpdateTrustException(ManifestVerdict verdict, string message) : Exception(message)
{
    public ManifestVerdict Verdict { get; } = verdict;
}

/// <summary>
/// İmzalı manifest doğrulayan Velopack güncelleme kaynağı (P008A). Velopack yalnızca feed'deki SHA özetini denetler; feed'in
/// yayıncıdan geldiğini doğrulamaz. Bu kaynak önce PİA imzalı manifesti doğrular, feed'i manifestteki SHA-256 ile bağlar, yalnızca
/// manifestte listelenen paketleri sunar ve indirilen her paketi yeniden SHA-256 ile denetler. Kimlik/telemetri göndermez
/// (Velopack'in aşamalı yayın kimliği sunucuya iletilmez).
/// Velopack source that verifies the PİA-signed manifest, binds the feed by SHA-256, offers only listed packages and re-checks
/// every downloaded package. Sends no identifiers or telemetry.
/// </summary>
internal sealed class SignedUpdateSource : IUpdateSource
{
    private const double ManifestTimeoutMinutes = 1;
    private const double PackageTimeoutMinutes = 30;

    private readonly Uri _folder;
    private readonly UpdateTarget _target;
    private readonly IReadOnlyList<UpdateTrustKey> _keys;
    private readonly Func<long> _lastSequence;
    private readonly Action<UpdateManifest> _accepted;
    private readonly IFileDownloader _downloader;
    private readonly TimeProvider _clock;
    private readonly bool _allowLoopbackHttp;

    public SignedUpdateSource(Uri channelFolder, UpdateTarget target, IReadOnlyList<UpdateTrustKey> keys, Func<long> lastSequence,
        Action<UpdateManifest> accepted, IFileDownloader downloader, TimeProvider clock, bool allowLoopbackHttp)
    {
        if (!UpdateChannels.IsAllowedUri(channelFolder, allowLoopbackHttp))
        {
            throw new UpdateTrustException(ManifestVerdict.WrongTarget, "güncelleme adresi HTTPS değil");
        }

        _folder = channelFolder;
        _target = target;
        _keys = keys;
        _lastSequence = lastSequence;
        _accepted = accepted;
        _downloader = downloader;
        _clock = clock;
        _allowLoopbackHttp = allowLoopbackHttp;
    }

    /// <summary>Son doğrulanan manifest / last verified manifest.</summary>
    public UpdateManifest? Manifest { get; private set; }

    /// <summary>
    /// İndirme onay sınırı (P009D): bir paket baytı istenmeden ÖNCE çağrılır. <c>null</c> ise (varsayılan) tüm paket istekleri reddedilir.
    ///  <see cref="UpdateService"/>, kullanıcının
    /// onayladığı tam teklifi bu temsilciyle bağlar; delegeyi kullanıcı yalnızca onayladığı paket türleri için true döndürür.
    /// Download consent boundary: called before any package byte is requested. Null (default) denies every package request.
    /// <see cref="UpdateService"/> wires this to the user's exact consent.
    /// </summary>
    public Func<UpdateManifestFile, bool>? Authorize { get; set; }

    public async Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel, Guid? stagingId,
        VelopackAsset? latestLocalRelease)
    {
        if (!string.Equals(channel, _target.VelopackChannel, StringComparison.Ordinal))
        {
            throw new UpdateTrustException(ManifestVerdict.WrongTarget, $"kanal uyuşmuyor: {channel}");
        }

        var headers = new Dictionary<string, string>();
        // Yayın sırasında feed, manifest ve imza birkaç saniye arayla değişir (sıra: paketler → feed → manifest → imza). Bu arada
        // okunan tutarsız bir küme (imza uyuşmazlığı veya feed özeti uyuşmazlığı) bir kez kısa beklemeyle yeniden okunur; ikinci
        // denemede de tutarsızsa reddedilir. Publishing replaces feed, manifest and signature seconds apart: retry such a mix once.
        var (check, feedBytes) = await FetchConsistentAsync(channel, headers).ConfigureAwait(false);
        if (IsPublishRace(check, feedBytes))
        {
            await Task.Delay(RetryDelay).ConfigureAwait(false);
            (check, feedBytes) = await FetchConsistentAsync(channel, headers).ConfigureAwait(false);
        }

        if (!check.IsValid)
        {
            throw new UpdateTrustException(check.Verdict, check.Detail);
        }

        var manifest = check.Manifest!;
        if (feedBytes is null || !FeedMatches(feedBytes, manifest))
        {
            throw new UpdateTrustException(ManifestVerdict.BadSignature, "feed özeti imzalı manifestle uyuşmuyor");
        }

        var feed = VelopackAssetFeed.FromJson(Encoding.UTF8.GetString(feedBytes));
        var listed = manifest.Packages.ToDictionary(p => p.File, StringComparer.Ordinal);
        var assets = (feed.Assets ?? []).Where(a =>
                a is not null && string.Equals(a.PackageId, _target.PackId, StringComparison.Ordinal)
                && listed.TryGetValue(a.FileName, out var entry) && entry.Size == a.Size
                && !string.IsNullOrEmpty(a.SHA256) && UpdateManifestVerifier.HashEquals(entry.Sha256, a.SHA256))
            .ToArray();
        Manifest = manifest;
        _accepted(manifest);
        logger.Info($"imzalı manifest doğrulandı: sıra {manifest.Sequence}, {assets.Length} paket");
        return new VelopackAssetFeed { Assets = assets };
    }

    /// <summary>İmza uyuşmazlığında yeniden deneme beklemesi / retry delay after a signature mismatch.</summary>
    internal TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(3);

    private static bool IsPublishRace(ManifestCheck check, byte[]? feedBytes) =>
        check.Verdict is ManifestVerdict.BadSignature or ManifestVerdict.MalformedSignature
        || (check.IsValid && (feedBytes is null || !FeedMatches(feedBytes, check.Manifest!)));

    private static bool FeedMatches(byte[] feedBytes, UpdateManifest manifest) =>
        feedBytes.LongLength == manifest.Feed.Size
        && UpdateManifestVerifier.HashEquals(UpdateManifestVerifier.Sha256Hex(feedBytes), manifest.Feed.Sha256);

    /// <summary>Manifest + imzayı doğrular; geçerliyse feed'i indirir / verifies manifest+signature, then fetches the feed.</summary>
    private async Task<(ManifestCheck Check, byte[]? Feed)> FetchConsistentAsync(string channel, Dictionary<string, string> headers)
    {
        var manifestBytes = await _downloader.DownloadBytes(Url(UpdateChannels.ManifestFileName(channel)), headers, ManifestTimeoutMinutes)
            .ConfigureAwait(false);
        var signatureBytes = await _downloader.DownloadBytes(Url(UpdateChannels.SignatureFileName(channel)), headers, ManifestTimeoutMinutes)
            .ConfigureAwait(false);
        var check = UpdateManifestVerifier.Verify(manifestBytes, signatureBytes, _keys, _target, _lastSequence(), _clock.GetUtcNow());
        if (!check.IsValid)
        {
            return (check, null);
        }

        var feed = await _downloader.DownloadBytes(Url(check.Manifest!.Feed.File), headers, ManifestTimeoutMinutes).ConfigureAwait(false);
        return (check, feed);
    }

    public async Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress,
        CancellationToken cancelToken)
    {
        var entry = Manifest?.Packages.FirstOrDefault(p => string.Equals(p.File, releaseEntry.FileName, StringComparison.Ordinal))
            ?? throw new UpdateTrustException(ManifestVerdict.MalformedManifest, "paket imzalı manifestte yok");
        if (!UpdateManifestVerifier.IsPlainFileName(entry.File))
        {
            throw new UpdateTrustException(ManifestVerdict.MalformedManifest, "geçersiz paket adı");
        }

        // İndirme onay sınırı: Velopack'in bu paketi neden istediği önemli değil (planlanan delta veya içsel tam pakete
        // düşüş); onaylanmayan bir tür için tek bayt bile istenmeden burada durdurulur.
        if (Authorize?.Invoke(entry) != true)
        {
            throw new UpdateConsentException($"paket indirmek için onay yok: {entry.File} ({entry.Type ?? "?"})");
        }

        await _downloader.DownloadFile(Url(entry.File), localFile, progress, new Dictionary<string, string>(), PackageTimeoutMinutes,
            cancelToken).ConfigureAwait(false);
        if (!VerifyFile(localFile, entry))
        {
            TryDelete(localFile);
            throw new UpdateTrustException(ManifestVerdict.BadSignature, "indirilen paket imzalı manifestle uyuşmuyor; silindi");
        }
    }

    /// <summary>Dosyanın boyutu ve SHA-256'sı manifest kaydıyla aynı mı / size and SHA-256 match the manifest entry.</summary>
    internal static bool VerifyFile(string path, UpdateManifestFile entry)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != entry.Size)
        {
            return false;
        }

        using var stream = info.OpenRead();
        return UpdateManifestVerifier.HashEquals(Convert.ToHexString(SHA256.HashData(stream)), entry.Sha256);
    }

    private string Url(string file)
    {
        var uri = new Uri(_folder, Uri.EscapeDataString(file));
        if (!UpdateChannels.IsAllowedUri(uri, _allowLoopbackHttp))
        {
            throw new UpdateTrustException(ManifestVerdict.WrongTarget, "güncelleme adresi HTTPS değil");
        }

        return uri.AbsoluteUri;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
