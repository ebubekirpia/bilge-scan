namespace BilgeScan.App.Updates;

/// <summary>
/// Doğrulanmış, indirilmeye hazır tek bir teklif (P009D). Yalnızca imzalı manifest/feed metaverisinden kurulur; paket baytı
/// indirilmeden önce kullanıcıya gösterilecek her şeyi (sürüm, kanal, manifest kimliği, boyutlar, güvenlik bayrağı) taşır.
/// Onay (<see cref="UpdateDownloadConsent"/>) bu tekli alanlara bağlanır; bunlardan biri değişirse teklif geçersizdir.
/// A verified, download-ready offer built from signed manifest/feed metadata only, before any package byte is fetched.
/// Consent binds to these exact fields; any change invalidates it.
/// </summary>
public sealed record UpdateOffer(
    string Version,
    string Channel,
    long ManifestSequence,
    long DeltaSizeBytes,
    long FullSizeBytes,
    /// <summary>Velopack'in şu an bilinen bilgiyle tam paket kullanacağı planlanıyor (taban yok, delta sınırı aşıldı veya delta
    /// toplamı tam paketten büyük) / full package is the deterministically planned outcome.</summary>
    bool PlannedFullPackage,
    bool IsSecurityUpdate, string ManifestFingerprint = "");

/// <summary>
/// Kullanıcının tam olarak hangi teklifi indirmeyi onayladığı (P009D). <see cref="AuthorizeFullFallback"/> yalnızca
/// <see cref="UpdateOffer.PlannedFullPackage"/> false olduğunda anlam taşır: delta planlanmışken Velopack yine de tam pakete
/// düşerse (taban paket uygulanamazsa), bu ayrı onay olmadan hiçbir tam paket baytı istenmez.
/// Exactly what the user authorized. AuthorizeFullFallback only matters when the offer planned a delta: if Velopack still
/// falls back to the full package (e.g. the local base can't be applied), no full-package byte is requested without it.
/// </summary>
public sealed record UpdateDownloadConsent(string Version, string Channel, long ManifestSequence, bool AuthorizeFullFallback = false, string ManifestFingerprint = "")
{
    internal bool Matches(UpdateOffer offer) =>
        string.Equals(Version, offer.Version, StringComparison.Ordinal)
        && string.Equals(Channel, offer.Channel, StringComparison.Ordinal)
        && ManifestSequence == offer.ManifestSequence && string.Equals(ManifestFingerprint, offer.ManifestFingerprint, StringComparison.Ordinal);
}

/// <summary>
/// İndirme sınırında onay yok: paket türü (tam/delta) için açık onay verilmeden hiçbir paket baytı istenmedi.
/// Consent boundary at download time: no package byte was requested without explicit authorization for its type.
/// </summary>
public sealed class UpdateConsentException(string message) : Exception(message);
