using System.Security.Cryptography;
using System.Text;
using BilgeScan.Core.Updates;

namespace BilgeScan.Tests.Updates;

/// <summary>P008A: imzalı manifest doğrulaması — yayıncı imzası, hedef, süre, geri dönüş koruması.</summary>
public sealed class UpdateManifestTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly UpdateTarget Target = new("bilge-scan", "PiaTeknoloji.BilgeScan", "win", "x64", "beta");
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly string _dir = Directory.CreateTempSubdirectory("bs-manifest-").FullName;

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private UpdateTrustKey[] Keys => [new("pia-1", _key.ExportSubjectPublicKeyInfo())];

    private (byte[] Manifest, byte[] Signature) Signed(UpdateManifest? manifest = null, ECDsa? key = null, string keyId = "pia-1")
    {
        manifest ??= Sample();
        var bytes = UpdateManifestBuilder.Serialize(manifest);
        return (bytes, UpdateManifestBuilder.Sign(bytes, key ?? _key, keyId));
    }

    internal static UpdateManifest Sample(long sequence = 5) => new()
    {
        Product = Target.Product,
        PackId = Target.PackId,
        Os = "win",
        Arch = "x64",
        Channel = "beta",
        Sequence = sequence,
        IssuedAt = Now.AddDays(-1),
        ExpiresAt = Now.AddDays(90),
        Feed = new UpdateManifestFile { File = "releases.win-x64-beta.json", Sha256 = new string('A', 64), Size = 10 },
        Packages = [new UpdateManifestFile { File = "PiaTeknoloji.BilgeScan-0.1.0-beta.2-win-x64-beta-full.nupkg", Sha256 = new string('B', 64), Size = 100 }],
    };

    private ManifestCheck Verify((byte[] Manifest, byte[] Signature) s, long last = 0, IReadOnlyList<UpdateTrustKey>? keys = null) =>
        UpdateManifestVerifier.Verify(s.Manifest, s.Signature, keys ?? Keys, Target, last, Now);

    [Fact]
    public void Valid_signed_manifest_is_accepted()
    {
        var check = Verify(Signed());
        Assert.Equal(ManifestVerdict.Valid, check.Verdict);
        Assert.Equal(5, check.Manifest!.Sequence);
        Assert.Equal("win-x64-beta", check.Manifest.VelopackChannel);
    }

    [Fact]
    public void A_single_changed_byte_in_the_manifest_breaks_the_signature()
    {
        var (m, s) = Signed();
        var text = Encoding.UTF8.GetString(m).Replace("\"sequence\": 5", "\"sequence\": 6", StringComparison.Ordinal);
        Assert.NotEqual(Encoding.UTF8.GetString(m), text);
        Assert.Equal(ManifestVerdict.BadSignature, Verify((Encoding.UTF8.GetBytes(text), s)).Verdict);
    }

    [Fact]
    public void Package_hash_swap_is_rejected_because_hashes_are_inside_the_signed_manifest()
    {
        var (m, s) = Signed();
        var text = Encoding.UTF8.GetString(m).Replace(new string('B', 64), new string('C', 64), StringComparison.Ordinal);
        Assert.Equal(ManifestVerdict.BadSignature, Verify((Encoding.UTF8.GetBytes(text), s)).Verdict);
    }

    [Fact]
    public void Signature_from_another_key_is_rejected_even_with_the_same_key_id()
    {
        using var attacker = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Equal(ManifestVerdict.BadSignature, Verify(Signed(key: attacker)).Verdict);
    }

    [Fact]
    public void Unknown_key_id_and_no_trusted_keys_are_rejected()
    {
        Assert.Equal(ManifestVerdict.UnknownKey, Verify(Signed(keyId: "baska")).Verdict);
        Assert.Equal(ManifestVerdict.NoTrustedKey, Verify(Signed(), keys: []).Verdict);
    }

    [Fact]
    public void Malformed_signature_file_is_rejected()
    {
        var (m, _) = Signed();
        Assert.Equal(ManifestVerdict.MalformedSignature, Verify((m, "bozuk"u8.ToArray())).Verdict);
        Assert.Equal(ManifestVerdict.MalformedSignature,
            Verify((m, """{"keyId":"pia-1","alg":"RSA","sig":"AAAA"}"""u8.ToArray())).Verdict);
    }

    [Fact]
    public void Older_sequence_is_rejected_to_block_rollback_to_old_releases()
    {
        Assert.Equal(ManifestVerdict.SequenceRollback, Verify(Signed(Sample(sequence: 4)), last: 5).Verdict);
        Assert.Equal(ManifestVerdict.Valid, Verify(Signed(Sample(sequence: 5)), last: 5).Verdict); // aynı manifest yeniden okunabilir
        Assert.Equal(ManifestVerdict.Valid, Verify(Signed(Sample(sequence: 6)), last: 5).Verdict);
    }

    [Fact]
    public void Expired_or_future_dated_manifest_is_rejected()
    {
        Assert.Equal(ManifestVerdict.Expired, Verify(Signed(Sample() with { ExpiresAt = Now.AddMinutes(-1) })).Verdict);
        Assert.Equal(ManifestVerdict.Expired, Verify(Signed(Sample() with { IssuedAt = Now.AddDays(3), ExpiresAt = Now.AddDays(90) })).Verdict);
    }

    [Theory]
    [InlineData("product")]
    [InlineData("packId")]
    [InlineData("os")]
    [InlineData("arch")]
    [InlineData("channel")]
    [InlineData("feed")]
    public void Manifest_for_another_product_platform_or_channel_is_rejected(string field)
    {
        var m = field switch
        {
            "product" => Sample() with { Product = "baska-urun" },
            "packId" => Sample() with { PackId = "Baska.Paket" },
            "os" => Sample() with { Os = "osx" },
            "arch" => Sample() with { Arch = "arm64" },
            "channel" => Sample() with { Channel = "stable" },
            _ => Sample() with { Feed = Sample().Feed with { File = "releases.win-x64-stable.json" } },
        };
        Assert.Equal(ManifestVerdict.WrongTarget, Verify(Signed(m)).Verdict);
    }

    [Theory]
    [InlineData("../evil.nupkg")]
    [InlineData("..\\evil.nupkg")]
    [InlineData("C:evil.nupkg")]
    [InlineData(".hidden")]
    [InlineData("a/b.nupkg")]
    public void Package_names_with_paths_are_rejected(string name)
    {
        var m = Sample() with { Packages = [Sample().Packages[0] with { File = name }] };
        Assert.Equal(ManifestVerdict.MalformedManifest, Verify(Signed(m)).Verdict);
    }

    [Fact]
    public void Builder_lists_feed_packages_and_installers_with_hashes()
    {
        File.WriteAllText(Path.Combine(_dir, "releases.win-x64-beta.json"), """{"Assets":[]}""");
        File.WriteAllBytes(Path.Combine(_dir, "PiaTeknoloji.BilgeScan-0.1.0-beta.1-win-x64-beta-full.nupkg"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(_dir, "PiaTeknoloji.BilgeScan-0.1.0-beta.2-win-x64-beta-delta.nupkg"), [4, 5]);
        File.WriteAllBytes(Path.Combine(_dir, "PiaTeknoloji.BilgeScan-win-x64-beta-Setup.exe"), [6]);
        File.WriteAllBytes(Path.Combine(_dir, "Baska-0.1.0-win-x64-beta-full.nupkg"), [7]);
        var m = UpdateManifestBuilder.Build(_dir, Target, 7, Now, TimeSpan.FromDays(120), "0.1.0-beta.1");
        Assert.Equal(2, m.Packages.Count);
        Assert.Equal(["Full", "Delta"], m.Packages.Select(p => p.Type).Order().Reverse());
        Assert.Contains(m.Packages, p => p.Version == "0.1.0-beta.2" && p.Size == 2);
        Assert.Single(m.Installers);
        Assert.Equal(Now.AddDays(120), m.ExpiresAt);
        var bytes = UpdateManifestBuilder.Serialize(m);
        Assert.True(UpdateManifestVerifier.Verify(bytes, UpdateManifestBuilder.Sign(bytes, _key, "pia-1"), Keys, Target, 0, Now).IsValid);
    }

    [Fact]
    public void Sequence_state_only_moves_forward()
    {
        var s = new UpdateState().WithSequence("win-x64-beta", 5).WithSequence("win-x64-beta", 3).WithSequence("win-x64-stable", 1);
        Assert.Equal(5, s.LastSequence("win-x64-beta"));
        Assert.Equal(1, s.LastSequence("win-x64-stable"));
        Assert.Equal(0, s.LastSequence("osx-arm64-beta"));
    }
}
