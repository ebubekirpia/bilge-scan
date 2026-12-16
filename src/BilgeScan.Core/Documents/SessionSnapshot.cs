namespace BilgeScan.Core.Documents;

/// <summary>Oturum kaydındaki bir sayfa. Dosya adları oturum klasörüne görelidir (klasör taşınabilir).</summary>
/// <param name="File">Sayfa görüntüsünün dosya adı / page image file name.</param>
/// <param name="VectorFile">İçe aktarılmış vektör PDF sayfasının dosya adı (varsa) / vector PDF page file name.</param>
/// <param name="Group">Tarama grubu numarası / scan group number.</param>
/// <param name="OriginalFile">
/// P018A-R1: otomatik düzeltme öncesi ham görüntünün dosya adı (varsa); eski kayıtlarda yok (geriye dönük uyumlu,
/// null = sayfanın kendisi ham). Original (pre-correction) image file name, if any; absent in old records.
/// </param>
public sealed record SessionPageEntry(string File, int PixelWidth, int PixelHeight, double Dpi, int Rotation,
    string? VectorFile, int Group, bool SeparatorAfter, int Lost = 0, string? OriginalFile = null,
    int OriginalPixelWidth = 0, int OriginalPixelHeight = 0, double OriginalDpi = 0);

/// <summary>Tarama grubu (ad ve numara) / scan group.</summary>
public sealed record SessionGroupEntry(int Number, string? Label);

/// <summary>
/// Açık belgenin diske yazılan, içeriksiz özeti: sayfa sırası, tarama grupları, döndürme, ayraçlar. Görüntü ve metin içermez;
/// yalnızca dosya adları ve sayılar. Çökme/elektrik kesintisi sonrası belgeyi yeniden kurmaya yeter.
/// Content-free on-disk summary of the open document; enough to rebuild it after a crash.
/// </summary>
/// <param name="Saved">Belge tamamen kaydedilmiş mi (kurtarılacak bir şey yok) / the document is fully saved.</param>
public sealed record SessionSnapshot(int Version, bool Saved, IReadOnlyList<SessionGroupEntry> Groups,
    IReadOnlyList<SessionPageEntry> Pages)
{
    public const int CurrentVersion = 1;
}

/// <summary>Başka bir (artık çalışmayan) oturumdan kalan, kurtarılabilir belge / a recoverable leftover session.</summary>
/// <param name="Id">Oturum klasörünün adı / session folder name.</param>
/// <param name="PageCount">Kurtarılabilir sayfa sayısı / recoverable pages.</param>
/// <param name="LastWriteUtc">Son değişiklik / last change.</param>
public sealed record RecoverableSession(string Id, string Directory, int PageCount, DateTime LastWriteUtc);

/// <summary>Kurtarma günlüğü: oturum kaydı yazma, kurtarılabilir oturumları bulma, devralma ve silme.</summary>
public interface ISessionJournal
{
    /// <summary>Oturum kaydını atomik olarak yazar; hata atmaz, başarıyı döndürür / writes atomically; returns success.</summary>
    bool Write(SessionSnapshot snapshot);

    IReadOnlyList<RecoverableSession> FindRecoverable();

    /// <summary>Kurtarılabilir oturumun sayfalarını bu oturuma taşır; belge kaydını mutlak yollarla döndürür.</summary>
    RecoveredDocument? Adopt(RecoverableSession session);

    /// <summary>Kurtarılabilir oturumu (yalnızca kullanıcı onayıyla çağrılır) siler.</summary>
    void Discard(RecoverableSession session);
}

/// <summary>Devralınan belge: sayfalar bu oturumun klasöründe, yolları mutlak.</summary>
public sealed record RecoveredDocument(IReadOnlyList<SessionGroupEntry> Groups, IReadOnlyList<RecoveredPage> Pages);

public sealed record RecoveredPage(string ImagePath, int PixelWidth, int PixelHeight, double Dpi, int Rotation,
    string? VectorPdfPath, int Group, bool SeparatorAfter, int Lost = 0, string? OriginalImagePath = null,
    int OriginalPixelWidth = 0, int OriginalPixelHeight = 0, double OriginalDpi = 0);
