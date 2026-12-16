using System.Security.Cryptography;
using System.Text;
using BilgeScan.App.Updates;
using BilgeScan.Core.Updates;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace BilgeScan.Tests.Updates;

/// <summary>P008A: imzalı kaynak — feed manifestle bağlanır, listelenmeyen paket sunulmaz, bozuk paket silinip reddedilir.</summary>
public sealed class SignedUpdateSourceTests : IDisposable
{
    private static readonly UpdateTarget Target = new("bilge-scan", "PiaTeknoloji.BilgeScan", "win", "x64", "beta");
    private static readonly Uri Folder = new("https://update.piateknoloji.net/v1/bilge-scan/win-x64/beta/");
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly string _dir = Directory.CreateTempSubdirectory("bs-source-").FullName;
    private readonly FakeDownloader _web = new();
    private long _accepted;

    public SignedUpdateSourceTests()
    {
        var full = "PiaTeknoloji.BilgeScan-0.1.0-beta.2-win-x64-beta-full.nupkg";
        var package = Enumerable.Range(0, 4096).Select(i => (byte)i).ToArray();
        _web.Files[full] = package;
        _web.Files["PiaTeknoloji.BilgeScan-0.1.0-beta.9-win-x64-beta-full.nupkg"] = [9, 9, 9];
        var sha = Convert.ToHexString(SHA256.HashData(package));
        var feed = $$"""{"Assets":[{"PackageId":"PiaTeknoloji.BilgeScan","Version":"0.1.0-beta.2","Type":"Full","FileName":"{{full}}","SHA1":"00","SHA256":"{{sha}}","Size":{{package.Length}}},{"PackageId":"PiaTeknoloji.BilgeScan","Version":"0.1.0-beta.9","Type":"Full","FileName":"PiaTeknoloji.BilgeScan-0.1.0-beta.9-win-x64-beta-full.nupkg","SHA1":"00","SHA256":"{{new string('D', 64)}}","Size":3}]}""";
        _web.Files["releases.win-x64-beta.json"] = Encoding.UTF8.GetBytes(feed);
        Publish(UpdateManifestTests.Sample() with
        {
            IssuedAt = DateTimeOffset.UtcNow.AddHours(-1),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(30),
            Feed = new UpdateManifestFile { File = "releases.win-x64-beta.json", Sha256 = Hash("releases.win-x64-beta.json"), Size = _web.Files["releases.win-x64-beta.json"].Length },
            Packages = [new UpdateManifestFile { File = full, Sha256 = sha, Size = package.Length, Version = "0.1.0-beta.2", Type = "Full" }],
        });
    }

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private string Hash(string name) => Convert.ToHexString(SHA256.HashData(_web.Files[name]));

    private void Publish(UpdateManifest m)
    {
        var bytes = UpdateManifestBuilder.Serialize(m);
        _web.Files["pia-manifest.win-x64-beta.json"] = bytes;
        _web.Files["pia-manifest.win-x64-beta.json.sig"] = UpdateManifestBuilder.Sign(bytes, _key, "pia-1");
    }

    private SignedUpdateSource Source(long last = 0) => new(Folder, Target, [new UpdateTrustKey("pia-1", _key.ExportSubjectPublicKeyInfo())],
        () => last, m => _accepted = m.Sequence, _web, TimeProvider.System, allowLoopbackHttp: false) { RetryDelay = TimeSpan.Zero };

    [Fact]
    public async Task Feed_is_bound_to_the_signed_manifest_and_unlisted_packages_are_dropped()
    {
        var source = Source();
        var feed = await source.GetReleaseFeed(NullVelopackLogger.Instance, "PiaTeknoloji.BilgeScan", "win-x64-beta", null, null);
        var asset = Assert.Single(feed.Assets);
        Assert.Equal("0.1.0-beta.2", asset.Version.ToString()); // beta.9 feed'de var ama imzalı manifestte yok
        Assert.Equal(5, _accepted);
        Assert.All(_web.Requested, u => Assert.StartsWith(Folder.AbsoluteUri, u, StringComparison.Ordinal));
        Assert.DoesNotContain(_web.Requested, u => u.Contains('?', StringComparison.Ordinal)); // kimlik/sorgu parametresi yok
    }

    [Fact]
    public async Task Signature_mismatch_during_publishing_is_retried_once_then_accepted()
    {
        var good = _web.Files["pia-manifest.win-x64-beta.json.sig"];
        _web.Files["pia-manifest.win-x64-beta.json.sig"] = UpdateManifestBuilder.Sign("eski"u8, _key, "pia-1");
        _web.OnRequest = url =>
        {
            if (url.EndsWith(".sig", StringComparison.Ordinal) && _web.Requested.Count(u => u.EndsWith(".sig", StringComparison.Ordinal)) == 2)
            {
                _web.Files["pia-manifest.win-x64-beta.json.sig"] = good; // ikinci okumada yeni imza yerinde
            }
        };
        var feed = await Source().GetReleaseFeed(NullVelopackLogger.Instance, null, "win-x64-beta", null, null);
        Assert.Single(feed.Assets);
    }

    [Fact]
    public async Task Persistently_bad_signature_is_rejected_after_one_retry()
    {
        _web.Files["pia-manifest.win-x64-beta.json.sig"] = UpdateManifestBuilder.Sign("eski"u8, _key, "pia-1");
        var ex = await Assert.ThrowsAsync<UpdateTrustException>(() =>
            Source().GetReleaseFeed(NullVelopackLogger.Instance, null, "win-x64-beta", null, null));
        Assert.Equal(ManifestVerdict.BadSignature, ex.Verdict);
        Assert.Equal(2, _web.Requested.Count(u => u.EndsWith(".sig", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Tampered_feed_is_rejected()
    {
        _web.Files["releases.win-x64-beta.json"] = Encoding.UTF8.GetBytes("""{"Assets":[]} """);
        var ex = await Assert.ThrowsAsync<UpdateTrustException>(() =>
            Source().GetReleaseFeed(NullVelopackLogger.Instance, null, "win-x64-beta", null, null));
        Assert.Equal(ManifestVerdict.BadSignature, ex.Verdict);
        Assert.Equal(0, _accepted);
        Assert.Equal(2, _web.Requested.Count(u => u.EndsWith("releases.win-x64-beta.json", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task New_feed_with_old_manifest_during_publishing_is_retried_then_accepted()
    {
        // Yayın sırası: feed yüklendi, manifest henüz eski → ilk okuma tutarsız; ikinci okumada manifest + imza yerinde.
        var goodFeed = _web.Files["releases.win-x64-beta.json"];
        var goodManifest = _web.Files["pia-manifest.win-x64-beta.json"];
        var goodSig = _web.Files["pia-manifest.win-x64-beta.json.sig"];
        // yeni feed yerinde, manifest henüz eski (başka bir feed özetini bağlıyor)
        Publish(UpdateManifestTests.Sample() with
        {
            IssuedAt = DateTimeOffset.UtcNow.AddHours(-1),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(30),
            Feed = new UpdateManifestFile { File = "releases.win-x64-beta.json", Sha256 = new string('A', 64), Size = goodFeed.Length },
            Packages = [],
        });
        _web.OnRequest = url =>
        {
            if (url.EndsWith("releases.win-x64-beta.json", StringComparison.Ordinal))
            {
                _web.Files["pia-manifest.win-x64-beta.json"] = goodManifest; // manifest + imza feed'den hemen sonra gelir
                _web.Files["pia-manifest.win-x64-beta.json.sig"] = goodSig;
            }
        };
        var feed = await Source().GetReleaseFeed(NullVelopackLogger.Instance, null, "win-x64-beta", null, null);
        Assert.Single(feed.Assets);
        Assert.Equal(5, _accepted);
        Assert.Equal(2, _web.Requested.Count(u => u.EndsWith(".sig", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Replayed_old_manifest_is_rejected()
    {
        var ex = await Assert.ThrowsAsync<UpdateTrustException>(() =>
            Source(last: 6).GetReleaseFeed(NullVelopackLogger.Instance, null, "win-x64-beta", null, null));
        Assert.Equal(ManifestVerdict.SequenceRollback, ex.Verdict);
    }

    [Fact]
    public async Task Wrong_channel_request_is_rejected()
    {
        await Assert.ThrowsAsync<UpdateTrustException>(() =>
            Source().GetReleaseFeed(NullVelopackLogger.Instance, null, "win-x64-stable", null, null));
    }

    [Fact]
    public async Task Corrupted_package_is_deleted_and_rejected_and_good_package_is_kept()
    {
        var source = Source();
        var feed = await source.GetReleaseFeed(NullVelopackLogger.Instance, null, "win-x64-beta", null, null);
        source.Authorize = entry => entry.File == feed.Assets[0].FileName;
        var target = Path.Combine(_dir, "paket.nupkg");
        await source.DownloadReleaseEntry(NullVelopackLogger.Instance, feed.Assets[0], target, _ => { }, CancellationToken.None);
        Assert.True(File.Exists(target));

        _web.Corrupt = true; // aktarımda bir bayt değişir
        var bad = Path.Combine(_dir, "bozuk.nupkg");
        var ex = await Assert.ThrowsAsync<UpdateTrustException>(() =>
            source.DownloadReleaseEntry(NullVelopackLogger.Instance, feed.Assets[0], bad, _ => { }, CancellationToken.None));
        Assert.Equal(ManifestVerdict.BadSignature, ex.Verdict);
        Assert.False(File.Exists(bad));
    }

    [Fact]
    public void Plain_http_server_is_refused_outside_test_builds() =>
        Assert.Throws<UpdateTrustException>(() => new SignedUpdateSource(new Uri("http://update.piateknoloji.net/v1/"), Target, [], () => 0,
            _ => { }, _web, TimeProvider.System, allowLoopbackHttp: false));

    private sealed class FakeDownloader : IFileDownloader
    {
        public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

        public List<string> Requested { get; } = [];

        public bool Corrupt { get; set; }

        public Action<string>? OnRequest { get; set; }

        public Task DownloadFile(string url, string targetFile, Action<int> progress, IDictionary<string, string>? headers, double timeout,
            CancellationToken cancelToken)
        {
            var data = Get(url).ToArray();
            if (Corrupt)
            {
                data[10] ^= 0xFF;
            }

            File.WriteAllBytes(targetFile, data);
            progress(100);
            return Task.CompletedTask;
        }

        public Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers, double timeout) => Task.FromResult(Get(url));

        public Task<string> DownloadString(string url, IDictionary<string, string>? headers, double timeout) =>
            Task.FromResult(Encoding.UTF8.GetString(Get(url)));

        private byte[] Get(string url)
        {
            Requested.Add(url);
            OnRequest?.Invoke(url);
            var name = Uri.UnescapeDataString(new Uri(url).Segments[^1]);
            return Files.TryGetValue(name, out var data) ? data : throw new HttpRequestException("404");
        }
    }
}
