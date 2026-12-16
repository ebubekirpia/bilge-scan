using System.Security.Cryptography;
using BilgeScan.App.Updates;
using BilgeScan.Core.Updates;

namespace BilgeScan.Tests.Updates;

/// <summary>
/// P008A: üretim güven kökü sabitlenir — yalnızca töreni yapılmış anahtar, doğru parmak iziyle, P-256 olarak ve yalnızca HTTPS
/// sunucuyla. Anahtarın sessizce değişmesi veya test ayarlarının üretime sızması bu testlerle yakalanır.
/// Pins the production trust root (key id, SPKI fingerprint, curve) and the production endpoint policy.
/// </summary>
public sealed class ProductionTrustTests
{
    private const string Fingerprint = "3E47406846E33561546B017B5CC4152D736D3277478729774FA1759AEA04A3CC";

    [Fact]
    public void Production_build_trusts_exactly_the_ceremony_key()
    {
        var key = Assert.Single(UpdateTrustStore.Keys);
        Assert.Equal("pia-bilgescan-2026-1", key.KeyId);
        Assert.Equal(Fingerprint, Convert.ToHexString(SHA256.HashData(key.SubjectPublicKeyInfo)));
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(key.SubjectPublicKeyInfo, out _);
        Assert.Equal(256, ecdsa.KeySize);
        Assert.Equal(ECCurve.NamedCurves.nistP256.Oid.Value, ecdsa.ExportParameters(false).Curve.Oid.Value);
    }

    [Fact]
    public void Production_build_uses_https_production_host_and_no_test_hooks()
    {
        Assert.False(UpdateTrustStore.IsTestBuild);
        Assert.False(UpdateTrustStore.AllowLoopbackHttp);
        Assert.Equal(new Uri(UpdateChannels.ProductionBaseUrl), UpdateTrustStore.BaseUri);
        Assert.Equal("https", UpdateTrustStore.BaseUri.Scheme);
        Assert.Equal("PiaTeknoloji.BilgeScan", UpdateTrustStore.PackId);
        Assert.Equal("bilge-scan", UpdateTrustStore.Product);
    }

    [Fact]
    public void A_manifest_signed_by_another_key_is_rejected_by_the_production_trust_root()
    {
        using var attacker = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var manifest = UpdateManifestTests.Sample() with
        {
            PackId = "PiaTeknoloji.BilgeScan",
            IssuedAt = DateTimeOffset.UtcNow.AddHours(-1),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(30),
        };
        var bytes = UpdateManifestBuilder.Serialize(manifest);
        var sig = UpdateManifestBuilder.Sign(bytes, attacker, "pia-bilgescan-2026-1");
        var check = UpdateManifestVerifier.Verify(bytes, sig, UpdateTrustStore.Keys,
            new UpdateTarget(manifest.Product, manifest.PackId, manifest.Os, manifest.Arch, manifest.Channel), 0, DateTimeOffset.UtcNow);
        Assert.Equal(ManifestVerdict.BadSignature, check.Verdict);
    }
}
