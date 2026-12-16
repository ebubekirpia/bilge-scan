using System.Text.Json.Serialization;

namespace BilgeScan.Core.Updates;

/// <summary>
/// PİA Teknoloji imzalı güncelleme manifesti (biçim <c>pia-update-manifest/1</c>, P008A). Bir ürünün bir platform, mimari ve
/// kanalı için yayımlanmış Velopack feed'ini ve paketlerini SHA-256 ile bağlar; manifestin kendisi yayıncı anahtarıyla
/// (ECDSA P-256) imzalanır. İstemci yalnızca imzası doğrulanmış manifestteki dosyalara güvenir. Bu sayede yalnızca SHA-256
/// değil, yayıncı kimliği de doğrulanır; sunucu (R2/CDN) ele geçirilse bile değiştirilmiş paket kabul edilmez.
/// PİA signed update manifest: binds the Velopack feed and packages of one product/platform/arch/channel by SHA-256 and is
/// itself signed with the publisher key (ECDSA P-256). Clients only trust files listed in a verified manifest.
/// </summary>
public sealed record UpdateManifest
{
    public const string FormatV1 = "pia-update-manifest/1";

    [JsonPropertyName("format")] public string Format { get; init; } = FormatV1;

    /// <summary>Ürün kısa adı (ör. <c>bilge-scan</c>) / product slug.</summary>
    [JsonPropertyName("product")] public string Product { get; init; } = string.Empty;

    /// <summary>Velopack paket kimliği (ör. <c>PiaTeknoloji.BilgeScan</c>) / Velopack pack id.</summary>
    [JsonPropertyName("packId")] public string PackId { get; init; } = string.Empty;

    [JsonPropertyName("os")] public string Os { get; init; } = string.Empty;

    [JsonPropertyName("arch")] public string Arch { get; init; } = string.Empty;

    /// <summary>Yayın kanalı: <c>stable</c> veya <c>beta</c> / release channel.</summary>
    [JsonPropertyName("channel")] public string Channel { get; init; } = string.Empty;

    /// <summary>
    /// Tekdüze artan yayın sıra numarası. İstemci daha önce kabul ettiğinden küçük sıra numaralı manifesti reddeder
    /// (eski, güvenlik açığı içeren yayının yeniden sunulmasına karşı). Monotonic sequence; lower values are rejected.
    /// </summary>
    [JsonPropertyName("sequence")] public long Sequence { get; init; }

    [JsonPropertyName("issuedAt")] public DateTimeOffset IssuedAt { get; init; }

    /// <summary>Bu tarihten sonra manifest kabul edilmez (dondurma saldırısına karşı) / not accepted after this time.</summary>
    [JsonPropertyName("expiresAt")] public DateTimeOffset ExpiresAt { get; init; }

    /// <summary>İsteğe bağlı: bundan eski sürümler güvenlik nedeniyle desteklenmez / optional security floor.</summary>
    [JsonPropertyName("minimumSupportedVersion")] public string? MinimumSupportedVersion { get; init; }

    /// <summary>Velopack feed dosyası (<c>releases.{velopack-kanalı}.json</c>) / Velopack feed file.</summary>
    [JsonPropertyName("feed")] public UpdateManifestFile Feed { get; init; } = new();

    /// <summary>Güncelleme paketleri (.nupkg, tam ve delta) / update packages.</summary>
    [JsonPropertyName("packages")] public IReadOnlyList<UpdateManifestFile> Packages { get; init; } = [];

    /// <summary>İndirme sayfası için kurulum ve taşınabilir dosyalar (güncelleyici kullanmaz) / installers for the download page.</summary>
    [JsonPropertyName("installers")] public IReadOnlyList<UpdateManifestFile> Installers { get; init; } = [];

    /// <summary>Velopack kanal adı: <c>{os}-{arch}-{channel}</c> / Velopack channel name.</summary>
    [JsonIgnore] public string VelopackChannel => UpdateChannels.VelopackChannel(Os, Arch, Channel);
}

/// <summary>Manifestteki dosya kaydı / file entry.</summary>
public sealed record UpdateManifestFile
{
    [JsonPropertyName("file")] public string File { get; init; } = string.Empty;

    /// <summary>Büyük harf onaltılık SHA-256 / upper-case hex SHA-256.</summary>
    [JsonPropertyName("sha256")] public string Sha256 { get; init; } = string.Empty;

    [JsonPropertyName("size")] public long Size { get; init; }

    [JsonPropertyName("version")] public string? Version { get; init; }

    /// <summary><c>Full</c> veya <c>Delta</c> (paketler için) / Full or Delta.</summary>
    [JsonPropertyName("type")] public string? Type { get; init; }
}

/// <summary>Ayrık imza dosyası (<c>…json.sig</c>) / detached signature file.</summary>
public sealed record UpdateManifestSignature
{
    public const string AlgorithmEcdsaP256Sha256 = "ECDSA-P256-SHA256";

    [JsonPropertyName("keyId")] public string KeyId { get; init; } = string.Empty;

    [JsonPropertyName("alg")] public string Algorithm { get; init; } = AlgorithmEcdsaP256Sha256;

    /// <summary>Manifest dosyasının ham baytları üzerindeki IEEE P1363 imza (Base64) / signature over the raw manifest bytes.</summary>
    [JsonPropertyName("sig")] public string Signature { get; init; } = string.Empty;
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = false)]
[JsonSerializable(typeof(UpdateManifest))]
[JsonSerializable(typeof(UpdateManifestSignature))]
[JsonSerializable(typeof(UpdateState))]
public sealed partial class UpdateJsonContext : JsonSerializerContext;
