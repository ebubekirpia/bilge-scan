using System.Security.Cryptography;
using System.Text;
using BilgeScan.App.Updates;
using BilgeScan.Core.Updates;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace BilgeScan.Tests.Updates;

/// <summary>
/// P009D: indirme onay sınırı. <see cref="SignedUpdateSource.Authorize"/> paket baytı istenmeden ÖNCE çağrılır; onaylanmayan
/// bir tür (özellikle tam paket) için hiçbir bayt istenmediğini doğrular — Velopack'in bunu neden istediği (planlanan veya
/// içsel düşüş) önemli değildir. The download consent boundary: Authorize runs before any package byte is requested;
/// verifies zero bytes are requested for an unauthorized package type regardless of why Velopack wanted it.
/// </summary>
public sealed class UpdateConsentTests : IDisposable
{
    private static readonly UpdateTarget Target = new("bilge-scan", "PiaTeknoloji.BilgeScan", "win", "x64", "beta");
    private static readonly Uri Folder = new("https://update.piateknoloji.net/v1/bilge-scan/win-x64/beta/");
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly string _dir = Directory.CreateTempSubdirectory("bs-consent-").FullName;
    private readonly FakeDownloader _web = new();
    private readonly UpdateManifestFile _fullEntry;
    private readonly UpdateManifestFile _deltaEntry;

    public UpdateConsentTests()
    {
        var full = "PiaTeknoloji.BilgeScan-0.1.0-beta.3-win-x64-beta-full.nupkg";
        var delta = "PiaTeknoloji.BilgeScan-0.1.0-beta.3-win-x64-beta-delta.nupkg";
        var fullBytes = Enumerable.Range(0, 4096).Select(i => (byte)i).ToArray();
        var deltaBytes = Enumerable.Range(0, 64).Select(i => (byte)i).ToArray();
        _web.Files[full] = fullBytes;
        _web.Files[delta] = deltaBytes;
        var fullSha = Convert.ToHexString(SHA256.HashData(fullBytes));
        var deltaSha = Convert.ToHexString(SHA256.HashData(deltaBytes));
        _fullEntry = new UpdateManifestFile { File = full, Sha256 = fullSha, Size = fullBytes.Length, Version = "0.1.0-beta.3", Type = "Full" };
        _deltaEntry = new UpdateManifestFile { File = delta, Sha256 = deltaSha, Size = deltaBytes.Length, Version = "0.1.0-beta.3", Type = "Delta" };

        var feed = $$"""
            {"Assets":[
            {"PackageId":"PiaTeknoloji.BilgeScan","Version":"0.1.0-beta.3","Type":"Full","FileName":"{{full}}","SHA1":"00","SHA256":"{{fullSha}}","Size":{{fullBytes.Length}}},
            {"PackageId":"PiaTeknoloji.BilgeScan","Version":"0.1.0-beta.3","Type":"Delta","FileName":"{{delta}}","SHA1":"00","SHA256":"{{deltaSha}}","Size":{{deltaBytes.Length}}}]}
            """;
        _web.Files["releases.win-x64-beta.json"] = Encoding.UTF8.GetBytes(feed);

        var manifest = UpdateManifestTests.Sample() with
        {
            IssuedAt = DateTimeOffset.UtcNow.AddHours(-1),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(30),
            Feed = new UpdateManifestFile
            {
                File = "releases.win-x64-beta.json",
                Sha256 = Convert.ToHexString(SHA256.HashData(_web.Files["releases.win-x64-beta.json"])),
                Size = _web.Files["releases.win-x64-beta.json"].Length,
            },
            Packages = [_fullEntry, _deltaEntry],
        };
        var bytes = UpdateManifestBuilder.Serialize(manifest);
        _web.Files["pia-manifest.win-x64-beta.json"] = bytes;
        _web.Files["pia-manifest.win-x64-beta.json.sig"] = UpdateManifestBuilder.Sign(bytes, _key, "pia-1");
    }

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private SignedUpdateSource Source() => new(Folder, Target, [new UpdateTrustKey("pia-1", _key.ExportSubjectPublicKeyInfo())],
        () => 0, _ => { }, _web, TimeProvider.System, allowLoopbackHttp: false);

    [Fact]
    public async Task Unauthorized_full_package_requests_zero_bytes()
    {
        var source = Source();
        var feed = await source.GetReleaseFeed(NullVelopackLogger.Instance, null, "win-x64-beta", null, null);
        var fullAsset = Assert.Single(feed.Assets, a => a.FileName == _fullEntry.File);
        source.Authorize = entry => !string.Equals(entry.Type, "Full", StringComparison.OrdinalIgnoreCase); // sadece delta onaylı

        var target = Path.Combine(_dir, "paket.nupkg");
        var ex = await Assert.ThrowsAsync<UpdateConsentException>(() =>
            source.DownloadReleaseEntry(NullVelopackLogger.Instance, fullAsset, target, _ => { }, CancellationToken.None));
        Assert.Contains(_fullEntry.File, ex.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(target));
        Assert.DoesNotContain(_web.Requested, u => u.Contains(_fullEntry.File, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Authorized_delta_package_downloads_normally()
    {
        var source = Source();
        var feed = await source.GetReleaseFeed(NullVelopackLogger.Instance, null, "win-x64-beta", null, null);
        var deltaAsset = Assert.Single(feed.Assets, a => a.FileName == _deltaEntry.File);
        source.Authorize = entry => !string.Equals(entry.Type, "Full", StringComparison.OrdinalIgnoreCase);

        var target = Path.Combine(_dir, "delta.nupkg");
        await source.DownloadReleaseEntry(NullVelopackLogger.Instance, deltaAsset, target, _ => { }, CancellationToken.None);
        Assert.True(File.Exists(target));
    }

    [Fact]
    public async Task Missing_consent_blocks_all_package_requests()
    {
        // Fail closed: absence of consent never authorizes a payload.
        var source = Source();
        var feed = await source.GetReleaseFeed(NullVelopackLogger.Instance, null, "win-x64-beta", null, null);
        var fullAsset = Assert.Single(feed.Assets, a => a.FileName == _fullEntry.File);
        var target = Path.Combine(_dir, "tam.nupkg");
        await Assert.ThrowsAsync<UpdateConsentException>(() => source.DownloadReleaseEntry(NullVelopackLogger.Instance, fullAsset, target, _ => { }, CancellationToken.None));
        Assert.False(File.Exists(target));
        Assert.DoesNotContain(_web.Requested, u => u.EndsWith(".nupkg", StringComparison.Ordinal));
    }

    private sealed class FakeDownloader : IFileDownloader
    {
        public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

        public List<string> Requested { get; } = [];

        public Task DownloadFile(string url, string targetFile, Action<int> progress, IDictionary<string, string>? headers, double timeout,
            CancellationToken cancelToken)
        {
            File.WriteAllBytes(targetFile, Get(url));
            progress(100);
            return Task.CompletedTask;
        }

        public Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers, double timeout) => Task.FromResult(Get(url));

        public Task<string> DownloadString(string url, IDictionary<string, string>? headers, double timeout) =>
            Task.FromResult(Encoding.UTF8.GetString(Get(url)));

        private byte[] Get(string url)
        {
            Requested.Add(url);
            var name = Uri.UnescapeDataString(new Uri(url).Segments[^1]);
            return Files.TryGetValue(name, out var data) ? data : throw new HttpRequestException("404");
        }
    }
}

/// <summary>P009D: teklif/onay eşleşmesi ve servis koruyucuları — ağ gerektirmeyen saf mantık.</summary>
public sealed class UpdateOfferTests
{
    private static readonly UpdateOffer Offer = new("0.2.0", "beta", 7, DeltaSizeBytes: 500_000, FullSizeBytes: 9_000_000,
        PlannedFullPackage: false, IsSecurityUpdate: false);

    [Fact]
    public void Consent_matches_only_the_exact_version_channel_and_sequence()
    {
        Assert.True(new UpdateDownloadConsent("0.2.0", "beta", 7).Matches(Offer));
        Assert.False(new UpdateDownloadConsent("0.3.0", "beta", 7).Matches(Offer)); // sürüm değişti
        Assert.False(new UpdateDownloadConsent("0.2.0", "stable", 7).Matches(Offer)); // kanal değişti
        Assert.False(new UpdateDownloadConsent("0.2.0", "beta", 8).Matches(Offer)); // manifest sırası değişti (yeniden yayın)
    }

    [Fact]
    public async Task Downloading_with_no_pending_offer_is_a_silent_no_op()
    {
        using var dir = new TempDir();
        var service = new UpdateService(new UpdateServiceOptions
        {
            BaseUri = new Uri(UpdateChannels.ProductionBaseUrl),
            Keys = [],
            StateStore = new BilgeScan.Infrastructure.Settings.UpdateStateStore(Path.Combine(dir.Dir, "durum.json")),
        });
        Assert.Equal(UpdatePhase.Unsupported, service.Phase); // test süreci kurulmamış: ağ hiç denenmez

        var consent = new UpdateDownloadConsent("9.9.9", "beta", 1);
        var phase = await service.DownloadAsync(consent, TestContext.Current.CancellationToken);
        Assert.Equal(UpdatePhase.Unsupported, phase); // sessizce yok sayılır, aşama değişmez
        Assert.False(service.ApplyOnExitIfReady("9.9.9"));
    }

    private sealed class TempDir : IDisposable
    {
        public string Dir { get; } = Directory.CreateTempSubdirectory("bs-offer-").FullName;

        public void Dispose() => Directory.Delete(Dir, recursive: true);
    }
}
