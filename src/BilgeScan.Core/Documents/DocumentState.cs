namespace BilgeScan.Core.Documents;

/// <summary>Kaydetme kapsamı / what a save operation covers.</summary>
public enum SaveScope
{
    /// <summary>Tüm sayfalar (varsayılan) / all pages (default).</summary>
    AllPages,

    /// <summary>Yalnızca seçili sayfalar / selected pages only.</summary>
    SelectedPages,

    /// <summary>Seçili tarama grubu / the selected scan group.</summary>
    SelectedGroup,
}

/// <summary>Kaydetme işleminin sonucu / outcome of a save attempt.</summary>
public enum SaveOutcome
{
    Saved,

    /// <summary>Kullanıcı kaydetme penceresini iptal etti / the user cancelled the save dialog.</summary>
    Cancelled,

    Failed,
}

/// <summary>Küçük resim boyutu / thumbnail size on the document shelf.</summary>
public enum ShelfThumbnailSize
{
    Small,
    Medium,
    Large,
}

/// <summary>
/// Açık belgenin kaydedilme durumu. Kaydetme motorları (P004) bu kurallara uyar:
/// <list type="bullet">
/// <item>Kaydetme başarısız olursa veya kullanıcı iptal ederse belge ve "kaydedilmedi" durumu korunur.</item>
/// <item>Yalnızca seçili sayfaların / bir tarama grubunun kaydedilmesi tüm belgeyi kaydedilmiş saymaz.</item>
/// <item>Belge yalnızca tüm sayfalar başarıyla kaydedildiğinde ve o andan sonra değişmediyse "kaydedildi" olur.</item>
/// </list>
/// Save state of the open document. Save engines (P004) follow these rules: failure or cancel keeps the document
/// and its unsaved state; saving a subset never marks the whole document saved; only a successful all-pages save does.
/// </summary>
public sealed class DocumentState
{
    private int _version;
    private int _savedVersion;

    /// <summary>Belgede sayfa var mı? / does the document have pages?</summary>
    public int PageCount { get; private set; }

    /// <summary>Kaydedilmemiş değişiklik var mı? / are there unsaved changes?</summary>
    public bool IsDirty => PageCount > 0 && _version != _savedVersion;

    /// <summary>Sayfa eklendi, silindi veya değişti / pages were added, removed or changed.</summary>
    public void MarkChanged(int pageCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageCount);
        PageCount = pageCount;
        _version++;
    }

    /// <summary>
    /// Kaydetme sonucunu uygular; belge yalnızca "tüm sayfalar" başarıyla kaydedildiğinde temiz sayılır.
    /// Applies a save result; only a successful all-pages save makes the document clean.
    /// </summary>
    /// <returns>Belge artık kaydedilmiş mi? / is the document saved now?</returns>
    public bool ApplySaveResult(SaveScope scope, SaveOutcome outcome)
    {
        if (outcome == SaveOutcome.Saved && scope == SaveScope.AllPages)
        {
            _savedVersion = _version;
        }

        return !IsDirty;
    }

    /// <summary>Belge kapatıldı (yalnızca kullanıcı açıkça onayladıktan sonra) / document closed after explicit confirmation.</summary>
    public void Reset()
    {
        PageCount = 0;
        _version = 0;
        _savedVersion = 0;
    }
}
