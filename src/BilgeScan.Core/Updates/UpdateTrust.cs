using System.Security.Cryptography;
using System.Text.Json;

namespace BilgeScan.Core.Updates;

/// <summary>Güvenilen yayıncı anahtarı (SubjectPublicKeyInfo, DER) / trusted publisher key.</summary>
public sealed record UpdateTrustKey(string KeyId, byte[] SubjectPublicKeyInfo)
{
    public static UpdateTrustKey FromBase64(string keyId, string spkiBase64) => new(keyId, Convert.FromBase64String(spkiBase64));
}

/// <summary>Manifest doğrulama sonucu / verification outcome.</summary>
public enum ManifestVerdict
{
    Valid,
    NoTrustedKey,
    MalformedSignature,
    UnknownKey,
    BadSignature,
    MalformedManifest,
    WrongTarget,
    Expired,
    SequenceRollback,
}

public sealed record ManifestCheck(ManifestVerdict Verdict, UpdateManifest? Manifest, string Detail)
{
    public bool IsValid => Verdict == ManifestVerdict.Valid;
}

/// <summary>Beklenen hedef: ürün, platform, mimari, kanal / expected target.</summary>
public sealed record UpdateTarget(string Product, string PackId, string Os, string Arch, string Channel)
{
    public string VelopackChannel => UpdateChannels.VelopackChannel(Os, Arch, Channel);
}

/// <summary>
/// İmzalı manifesti doğrular: (1) imza güvenilen bir anahtarla geçerli mi, (2) manifest doğru ürün/platform/kanal için mi,
/// (3) süresi dolmamış mı, (4) sıra numarası daha önce kabul edilenden küçük değil mi (geri dönüş/tekrar oynatma koruması).
/// Verifies the signed manifest: trusted signature, matching target, not expired, sequence not lower than last accepted.
/// </summary>
public static class UpdateManifestVerifier
{
    /// <summary>Manifestin en çok ne kadar ileri tarihli imzalanmış olabileceği (saat kayması) / max clock skew.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromDays(1);

    public static ManifestCheck Verify(
        ReadOnlySpan<byte> manifestBytes,
        ReadOnlySpan<byte> signatureBytes,
        IReadOnlyList<UpdateTrustKey> trustedKeys,
        UpdateTarget target,
        long lastAcceptedSequence,
        DateTimeOffset now)
    {
        if (trustedKeys.Count == 0)
        {
            return new(ManifestVerdict.NoTrustedKey, null, "güvenilen yayıncı anahtarı yok");
        }

        UpdateManifestSignature? sig;
        try
        {
            sig = JsonSerializer.Deserialize(signatureBytes, UpdateJsonContext.Default.UpdateManifestSignature);
        }
        catch (JsonException)
        {
            sig = null;
        }

        if (sig is null || sig.Algorithm != UpdateManifestSignature.AlgorithmEcdsaP256Sha256 || string.IsNullOrEmpty(sig.Signature))
        {
            return new(ManifestVerdict.MalformedSignature, null, "imza dosyası okunamadı");
        }

        var key = trustedKeys.FirstOrDefault(k => string.Equals(k.KeyId, sig.KeyId, StringComparison.Ordinal));
        if (key is null)
        {
            return new(ManifestVerdict.UnknownKey, null, $"bilinmeyen anahtar: {sig.KeyId}");
        }

        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(sig.Signature);
        }
        catch (FormatException)
        {
            return new(ManifestVerdict.MalformedSignature, null, "imza Base64 değil");
        }

        using (var ecdsa = ECDsa.Create())
        {
            try
            {
                ecdsa.ImportSubjectPublicKeyInfo(key.SubjectPublicKeyInfo, out _);
            }
            catch (CryptographicException)
            {
                return new(ManifestVerdict.NoTrustedKey, null, "güvenilen anahtar okunamadı");
            }

            if (ecdsa.KeySize != 256 || !ecdsa.VerifyData(manifestBytes, signature, HashAlgorithmName.SHA256))
            {
                return new(ManifestVerdict.BadSignature, null, "imza geçersiz");
            }
        }

        UpdateManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(manifestBytes, UpdateJsonContext.Default.UpdateManifest);
        }
        catch (JsonException)
        {
            manifest = null;
        }

        if (manifest is null || manifest.Format != UpdateManifest.FormatV1 || manifest.Feed is null
            || string.IsNullOrEmpty(manifest.Feed.File) || !IsSha256(manifest.Feed.Sha256)
            || manifest.Packages.Any(p => string.IsNullOrEmpty(p.File) || !IsSha256(p.Sha256) || p.Size <= 0 || !IsPlainFileName(p.File))
            || !IsPlainFileName(manifest.Feed.File))
        {
            return new(ManifestVerdict.MalformedManifest, null, "manifest biçimi geçersiz");
        }

        if (!string.Equals(manifest.Product, target.Product, StringComparison.Ordinal)
            || !string.Equals(manifest.PackId, target.PackId, StringComparison.Ordinal)
            || !string.Equals(manifest.Os, target.Os, StringComparison.Ordinal)
            || !string.Equals(manifest.Arch, target.Arch, StringComparison.Ordinal)
            || !string.Equals(manifest.Channel, target.Channel, StringComparison.Ordinal)
            || !string.Equals(manifest.Feed.File, UpdateChannels.FeedFileName(target.VelopackChannel), StringComparison.Ordinal))
        {
            return new(ManifestVerdict.WrongTarget, manifest, "manifest başka bir ürün/platform/kanal için");
        }

        if (manifest.ExpiresAt <= now || manifest.IssuedAt > now + ClockSkew || manifest.ExpiresAt <= manifest.IssuedAt)
        {
            return new(ManifestVerdict.Expired, manifest, "manifest süresi dolmuş veya tarihi geçersiz");
        }

        if (manifest.Sequence < lastAcceptedSequence)
        {
            return new(ManifestVerdict.SequenceRollback, manifest,
                $"manifest sıra numarası geriye gitti ({manifest.Sequence} < {lastAcceptedSequence})");
        }

        return new(ManifestVerdict.Valid, manifest, "geçerli");
    }

    /// <summary>Baytların SHA-256 değeri (büyük harf onaltılık) / upper-case hex SHA-256.</summary>
    public static string Sha256Hex(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data));

    public static bool HashEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(a.ToUpperInvariant()),
            System.Text.Encoding.ASCII.GetBytes(b.ToUpperInvariant()));

    private static bool IsSha256(string? s) => s is { Length: 64 } && s.All(Uri.IsHexDigit);

    /// <summary>Yalnızca düz dosya adı (klasör/üst dizin yok) / plain file name only (no path traversal).</summary>
    public static bool IsPlainFileName(string name) =>
        !string.IsNullOrEmpty(name) && name.Length <= 200 && name.IndexOfAny(['/', '\\', ':']) < 0 && name != "." && name != ".."
        && !name.StartsWith('.') && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '+');
}

/// <summary>Kanal başına kabul edilen son sıra numaraları (yerel) / last accepted sequence per channel.</summary>
public sealed record UpdateState
{
    [System.Text.Json.Serialization.JsonPropertyName("sequences")]
    public Dictionary<string, long> Sequences { get; init; } = [];

    public long LastSequence(string velopackChannel) => Sequences.TryGetValue(velopackChannel, out var s) ? s : 0;

    public UpdateState WithSequence(string velopackChannel, long sequence)
    {
        var copy = new Dictionary<string, long>(Sequences) { [velopackChannel] = Math.Max(sequence, LastSequence(velopackChannel)) };
        return this with { Sequences = copy };
    }
}

/// <summary>Disk alanı politikası / disk space policy.</summary>
public static class UpdateDiskPolicy
{
    /// <summary>İndirme + açma + yedek için gereken alan: paket × 3 + 64 MB / space needed for download, extract and backup.</summary>
    public static long RequiredBytes(long packageSize) => checked(Math.Max(0, packageSize) * 3 + (64L * 1024 * 1024));
}
