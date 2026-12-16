using System.Globalization;
using System.Text;
using BilgeScan.Core.Documents;

namespace BilgeScan.Core.Scanning;

/// <summary>
/// Kaydedilmiş tarama profili: ad, tarayıcı, kaynak, DPI, renk kipi, kâğıt boyutu, varsayılan PDF kalitesi ve isteğe
/// bağlı OCR. Yalnızca ayarlar saklanır; belge içeriği asla.
/// A saved scan profile. Properties use "set" so missing JSON fields keep their defaults.
/// </summary>
public sealed record ScanProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    /// <summary>Tarayıcı (sürücü + cihaz kimliği), kaynak, DPI, renk, kâğıt / scanner, source, DPI, colour, paper.</summary>
    public ScanSettings Scan { get; set; } = new();

    /// <summary>Bu profille kaydedilen PDF'in varsayılan kalitesi / default PDF quality.</summary>
    public PdfQualityProfile PdfQuality { get; set; } = PdfProfiles.Default;

    /// <summary>Kaydederken aranabilir PDF (OCR) / searchable PDF (OCR) when saving.</summary>
    public bool Ocr { get; set; }

    /// <summary>Favori profil: listelerde ve hızlı seçimde öne çıkar (P007B) / favourite profile.</summary>
    public bool Favorite { get; set; }

    /// <summary>
    /// Bu profille taranan YENİ sayfalara tarama sonrası otomatik eğrilik düzeltme uygulanır; varsayılan kapalı.
    /// Eski kayıtlarda alan yoksa false (geriye dönük uyumlu). Ham tarama hiçbir zaman üzerine yazılmaz; geri alma
    /// (Ctrl+Z) ile özgün sayfaya dönülebilir.
    /// Opt-in post-scan deskew for newly scanned pages with this profile; default off, backward compatible.
    /// The raw scan is never overwritten; Ctrl+Z restores it.
    /// </summary>
    public bool AutoDeskew { get; set; }

    /// <summary>Bu profille taranan YENİ sayfalara tarama sonrası otomatik kırpma uygulanır; varsayılan kapalı (yukarıdaki gibi).</summary>
    public bool AutoCrop { get; set; }

    /// <summary>
    /// Bu profille taranan YENİ sayfalar özgün (iyileştirilmemiş) görüntü üzerinden boş sayfa adayı olarak işaretlenir;
    /// otomatik silme/dışlama YAPILMAZ, yalnızca inceleme için işaretlenir. Varsayılan kapalı.
    /// Flags newly scanned pages as blank candidates (evaluated on the original image); never deletes or excludes
    /// anything automatically. Default off.
    /// </summary>
    public bool AutoBlankDetect { get; set; }

    /// <summary>
    /// Bu profille başarıyla tamamlanan F2 taramasından sonra otomatik kaydetme (P018B); varsayılan kapalı, eski
    /// ayar dosyalarında alan yoktur ve kapalı kalır. Automatic saving after a successful F2 scan; default off,
    /// missing in old settings files, which keeps it off.
    /// </summary>
    public AutosaveOptions Autosave { get; set; } = new();
}

/// <summary>Otomatik kaydetme çıktı biçimi / autosave output format.</summary>
public enum AutosaveFormat
{
    Pdf,
    Jpeg,
    Png,
    Tiff,
}

/// <summary>
/// Profile bağlı otomatik kaydetme ayarları (P018B). Klasör her zaman kullanıcının seçtiği, var olan bir yerel
/// klasördür; uygulama hiçbir yolu kendiliğinden oluşturmaz. <see cref="Enabled"/> yalnızca bir klasör seçiliyken
/// true kalabilir (<see cref="Normalize"/>).
/// Per-profile autosave settings. The folder is always one the user explicitly chose; the app never invents one.
/// </summary>
public sealed record AutosaveOptions
{
    public bool Enabled { get; set; }

    /// <summary>Kullanıcının seçtiği var olan klasör; varlığı ve yazılabilirliği taramadan önce denetlenir.
    /// The user-chosen existing folder; checked for existence/writability right before use.</summary>
    public string? Folder { get; set; }

    public AutosaveFormat Format { get; set; } = AutosaveFormat.Pdf;

    /// <summary>"{tarih}", "{saat}", "{sayac}" belirteçlerini kullanabilen dosya adı şablonu / filename template.</summary>
    public string FileNameTemplate { get; set; } = AutosaveNaming.DefaultTemplate;

    public static AutosaveOptions Default { get; } = new();

    /// <summary>
    /// Klasörü kırpar; şablonu güvenli hale getirir; klasör yoksa (boşsa) <see cref="Enabled"/> zorla kapanır —
    /// kullanıcının açık onayı olmadan hiçbir klasöre otomatik yazılmaz.
    /// Trims the folder, sanitizes the template; without a folder Enabled is always forced off.
    /// </summary>
    public AutosaveOptions Normalize()
    {
        var folder = string.IsNullOrWhiteSpace(Folder) ? null : Folder.Trim();
        return this with
        {
            Folder = folder,
            Format = Enum.IsDefined(Format) ? Format : AutosaveFormat.Pdf,
            FileNameTemplate = AutosaveNaming.NormalizeTemplate(FileNameTemplate),
            Enabled = Enabled && folder is not null,
        };
    }
}

/// <summary>
/// Otomatik kaydetme dosya adı şablonu: güvenli karakterler ve bilinen belirteçler. Klasör gezinmesi, Windows'ta
/// ayrılmış cihaz adları (CON, PRN, …) ve denetim karakterleri her zaman temizlenir.
/// Autosave filename templating: safe characters and known tokens only; path traversal, Windows reserved device
/// names and control characters are always stripped.
/// </summary>
public static class AutosaveNaming
{
    public const string DateToken = "{tarih}";
    public const string TimeToken = "{saat}";
    public const string CounterToken = "{sayac}";

    public const string DefaultTemplate = "Tarama-{tarih}-{saat}";

    private const int MaxLength = 120;

    private static readonly char[] _invalidChars = System.IO.Path.GetInvalidFileNameChars();

    private static readonly string[] _reservedNames =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        // Windows ayrıca üstsimge rakamları da cihaz adı sayar (COM¹=COM1 vb.); bu üçlü NTFS'te özel kabul edilir.
        // Windows also treats the superscript-digit spellings as the same device (COM¹ == COM1, etc.).
        "COM¹", "COM²", "COM³", "LPT¹", "LPT²", "LPT³",
    ];

    /// <summary>Şablon metnini güvenli karakterlere indirger; boşsa varsayılana döner / sanitizes the raw template text.</summary>
    public static string NormalizeTemplate(string? template)
    {
        var text = string.IsNullOrWhiteSpace(template) ? DefaultTemplate : template.Trim();
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (char.IsControl(c) || Array.IndexOf(_invalidChars, c) >= 0)
            {
                continue;
            }

            sb.Append(c);
        }

        var cleaned = sb.ToString();
        return cleaned.Length == 0 ? DefaultTemplate : cleaned[..Math.Min(cleaned.Length, MaxLength)];
    }

    /// <summary>
    /// Şablonu tarih/saat/sayaçla doldurup güvenli bir dosya adı kökü üretir (uzantısız). Şablon {sayac}
    /// içermiyorsa ve çakışma yaşanıyorsa (sayac &gt; 1) ad sonuna "-N" eklenir. Kök zaten sınırdaysa, ek EKLENMEDEN
    /// ÖNCE kısaltılır — aksi halde farklı sayaçlar ("-2", "-3", …) aynı kesilmiş ada düşüp YENİ bir çakışmaya
    /// (sonsuz döngüye) yol açabilirdi; bu yüzden ek için her zaman yer ayrılır.
    /// Fills the template and returns a sanitized, extension-free file stem; when the template has no {sayac}
    /// token a "-N" suffix disambiguates collisions instead. When the stem is already at the bound, it is
    /// shortened BEFORE the suffix is appended — otherwise different counters ("-2", "-3", …) could all collapse
    /// to the same truncated name, creating a fresh collision (or infinite loop); room for the suffix is always reserved.
    /// </summary>
    public static string BuildStem(string template, DateTimeOffset now, int counter)
    {
        var normalized = NormalizeTemplate(template);
        var hasCounterToken = normalized.Contains(CounterToken, StringComparison.Ordinal);
        var stem = normalized
            .Replace(DateToken, now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace(TimeToken, now.ToString("HHmmss", CultureInfo.InvariantCulture), StringComparison.Ordinal);
        stem = hasCounterToken
            ? stem.Replace(CounterToken, counter.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            : stem;

        if (hasCounterToken || counter <= 1)
        {
            return SanitizeLeaf(stem);
        }

        var suffix = "-" + counter.ToString(CultureInfo.InvariantCulture);
        return SanitizeLeaf(stem, Math.Max(1, MaxLength - suffix.Length)) + suffix;
    }

    /// <summary>Tek bir dosya/klasör adını (yol değil) güvenli hale getirir / sanitizes one file-name leaf (not a path).</summary>
    public static string SanitizeLeaf(string name) => SanitizeLeaf(name, MaxLength);

    /// <summary>
    /// Geçersiz karakterler "_" olur, sondaki nokta/boşluk atılır, ayrılmış Windows adları (üstsimge COM/LPT
    /// yazımları dahil) önüne alt çizgi eklenir; <paramref name="maxLength"/> bir çağıranın (ör. bir ekin) yer
    /// ayırmasına izin verir. Invalid characters become "_", trailing dot/space is trimmed, reserved Windows
    /// names (incl. the superscript COM/LPT spellings) get an underscore prefix; <paramref name="maxLength"/>
    /// lets a caller (e.g. one appending a suffix) reserve room.
    /// </summary>
    private static string SanitizeLeaf(string name, int maxLength)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append(char.IsControl(c) || Array.IndexOf(_invalidChars, c) >= 0 ? '_' : c);
        }

        var cleaned = sb.ToString().Trim().TrimEnd('.', ' ');
        if (cleaned.Length == 0)
        {
            cleaned = "Tarama";
        }

        if (cleaned.Length > maxLength)
        {
            cleaned = cleaned[..maxLength].TrimEnd('.', ' ');
        }

        var baseName = cleaned.Split('.')[0];
        if (_reservedNames.Contains(baseName, StringComparer.OrdinalIgnoreCase))
        {
            cleaned = "_" + cleaned;
        }

        return cleaned;
    }
}

/// <summary>
/// Profil listesi; değer eşitliği vardır (ayar kaydının eşitlik karşılaştırması liste içeriğine bakar).
/// Profile list with value equality, so settings records compare by content.
/// </summary>
public sealed class ScanProfileList : List<ScanProfile>, IEquatable<ScanProfileList>
{
    public ScanProfileList()
    {
    }

    public ScanProfileList(IEnumerable<ScanProfile> items)
        : base(items)
    {
    }

    public bool Equals(ScanProfileList? other) => other is not null && this.SequenceEqual(other);

    public override bool Equals(object? obj) => obj is ScanProfileList other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var profile in this)
        {
            hash.Add(profile);
        }

        return hash.ToHashCode();
    }
}

/// <summary>Profil adı sorunu / profile-name problem.</summary>
public enum ProfileNameProblem
{
    None,
    Empty,
    TooLong,
    Duplicate,
}

/// <summary>Kayıtlı profillerin kuralları: ad denetimi ve ayar dosyasından gelen listenin temizlenmesi.</summary>
public static class ScanProfiles
{
    public const int MaxNameLength = 40;

    public const int MaxProfiles = 30;

    /// <summary>Kırpar, kontrol karakterlerini atar, ardışık boşlukları teke indirir.</summary>
    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(name.Length);
        var lastSpace = false;
        foreach (var c in name.Trim())
        {
            if (char.IsControl(c))
            {
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                if (!lastSpace)
                {
                    sb.Append(' ');
                }

                lastSpace = true;
                continue;
            }

            lastSpace = false;
            sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>Ad geçerli mi? Aynı ad (büyük/küçük harf fark etmez) başka profilde varsa <see cref="ProfileNameProblem.Duplicate"/>.</summary>
    public static ProfileNameProblem CheckName(string? name, IEnumerable<ScanProfile> existing, Guid? exceptId = null)
    {
        var normalized = NormalizeName(name);
        if (normalized.Length == 0)
        {
            return ProfileNameProblem.Empty;
        }

        if (normalized.Length > MaxNameLength)
        {
            return ProfileNameProblem.TooLong;
        }

        return existing.Any(p => p.Id != exceptId
                                 && string.Equals(NormalizeName(p.Name), normalized, StringComparison.OrdinalIgnoreCase))
            ? ProfileNameProblem.Duplicate
            : ProfileNameProblem.None;
    }

    /// <summary>
    /// Ayar dosyasından gelen listeyi temizler: boş/çift ad ve fazla kayıtlar atılır, adlar ve ayarlar normalleştirilir,
    /// kimlikler benzersizleştirilir. Bozuk dosya uygulamayı çökertmez.
    /// </summary>
    public static ScanProfileList Normalize(IEnumerable<ScanProfile?>? profiles, PlatformKind platform)
    {
        var result = new ScanProfileList();
        var ids = new HashSet<Guid>();
        foreach (var profile in profiles ?? [])
        {
            if (profile is null || result.Count >= MaxProfiles)
            {
                continue;
            }

            var name = NormalizeName(profile.Name);
            if (name.Length == 0 || name.Length > MaxNameLength
                || result.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var id = profile.Id == Guid.Empty || !ids.Add(profile.Id) ? Guid.NewGuid() : profile.Id;
            ids.Add(id);
            result.Add(profile with
            {
                Id = id,
                Name = name,
                Scan = (profile.Scan ?? new ScanSettings()).Normalize(platform),
                PdfQuality = PdfProfiles.Normalize(profile.PdfQuality),
                Autosave = (profile.Autosave ?? new AutosaveOptions()).Normalize(),
            });
        }

        return result;
    }
}
