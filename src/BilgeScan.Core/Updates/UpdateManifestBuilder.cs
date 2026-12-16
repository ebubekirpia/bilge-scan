using System.Security.Cryptography;
using System.Text.Json;

namespace BilgeScan.Core.Updates;

/// <summary>
/// Yayın tarafı: kanal klasöründeki Velopack çıktısından manifest üretir ve imzalar (yayın aracı ve testler kullanır; uygulama
/// yalnızca doğrular). Publisher side: builds and signs the manifest from a Velopack channel folder.
/// </summary>
public static class UpdateManifestBuilder
{
    public static UpdateManifest Build(string channelFolder, UpdateTarget target, long sequence, DateTimeOffset issuedAt, TimeSpan validity,
        string? minimumSupportedVersion = null)
    {
        var feedName = UpdateChannels.FeedFileName(target.VelopackChannel);
        var feedPath = Path.Combine(channelFolder, feedName);
        if (!File.Exists(feedPath))
        {
            throw new FileNotFoundException("Velopack feed bulunamadı", feedPath);
        }

        var packages = Directory.EnumerateFiles(channelFolder, "*.nupkg")
            .Select(Path.GetFileName)
            .Where(n => n is not null && n.StartsWith(target.PackId + "-", StringComparison.Ordinal)
                && n.Contains("-" + target.VelopackChannel + "-", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(n => Entry(channelFolder, n!, ParseVersion(n!, target), n!.EndsWith("-delta.nupkg", StringComparison.Ordinal) ? "Delta" : "Full"))
            .ToArray();
        var installers = Directory.EnumerateFiles(channelFolder)
            .Select(Path.GetFileName)
            .Where(n => n is not null && (n.EndsWith("-Setup.exe", StringComparison.Ordinal) || n.EndsWith("-Portable.zip", StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal)
            .Select(n => Entry(channelFolder, n!, null, null))
            .ToArray();
        return new UpdateManifest
        {
            Product = target.Product,
            PackId = target.PackId,
            Os = target.Os,
            Arch = target.Arch,
            Channel = target.Channel,
            Sequence = sequence,
            IssuedAt = issuedAt,
            ExpiresAt = issuedAt + validity,
            MinimumSupportedVersion = minimumSupportedVersion,
            Feed = Entry(channelFolder, feedName, null, null),
            Packages = packages,
            Installers = installers,
        };
    }

    public static byte[] Serialize(UpdateManifest manifest) =>
        JsonSerializer.SerializeToUtf8Bytes(manifest, UpdateJsonContext.Default.UpdateManifest);

    /// <summary>Manifest baytlarını imzalar (IEEE P1363, SHA-256) / signs the manifest bytes.</summary>
    public static byte[] Sign(ReadOnlySpan<byte> manifestBytes, ECDsa key, string keyId)
    {
        if (key.KeySize != 256)
        {
            throw new CryptographicException("P-256 anahtarı gerekli");
        }

        var signature = new UpdateManifestSignature
        {
            KeyId = keyId,
            Signature = Convert.ToBase64String(key.SignData(manifestBytes, HashAlgorithmName.SHA256)),
        };
        return JsonSerializer.SerializeToUtf8Bytes(signature, UpdateJsonContext.Default.UpdateManifestSignature);
    }

    private static UpdateManifestFile Entry(string folder, string name, string? version, string? type)
    {
        var path = Path.Combine(folder, name);
        using var stream = File.OpenRead(path);
        return new UpdateManifestFile
        {
            File = name,
            Sha256 = Convert.ToHexString(SHA256.HashData(stream)),
            Size = new FileInfo(path).Length,
            Version = version,
            Type = type,
        };
    }

    private static string? ParseVersion(string fileName, UpdateTarget target)
    {
        // {packId}-{version}-{velopackChannel}-{full|delta}.nupkg
        var prefix = target.PackId + "-";
        var suffix = "-" + target.VelopackChannel + "-";
        var end = fileName.IndexOf(suffix, prefix.Length, StringComparison.Ordinal);
        return end > prefix.Length ? fileName[prefix.Length..end] : null;
    }
}
