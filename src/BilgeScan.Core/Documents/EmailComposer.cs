namespace BilgeScan.Core.Documents;

/// <summary>E-posta penceresi açma sonucu / outcome of opening a new message.</summary>
public enum EmailComposeOutcome
{
    /// <summary>Yeni ileti penceresi açıldı (gönderimi kullanıcı tamamlar). / the compose window was opened.</summary>
    Opened,

    /// <summary>Kullanıcı pencereyi gönderilmeden kapattı. / the user closed it without sending.</summary>
    UserAborted,

    /// <summary>Uyumlu e-posta uygulaması yok. / no compatible mail client.</summary>
    NoClient,

    /// <summary>Uygulama dosya eklemeyi desteklemiyor ya da çağrı reddedildi. / the client refused or lacks attachments.</summary>
    NotSupported,

    /// <summary>Beklenmeyen hata. / unexpected failure.</summary>
    Failed,
}

/// <summary>Algılanan e-posta uygulaması / the detected mail client.</summary>
public sealed record EmailClientInfo(string Name);

/// <summary>
/// Web posta hizmeti (P007B-R1). Yalnızca herkese açık "yeni ileti" sayfası açılır: hesap, parola, OAuth, SMTP ya da tarayıcı
/// otomasyonu YOKTUR. Web sayfasına dosya otomatik eklenemez; PDF yerelde hazırlanır ve klasörde seçili gösterilir, kullanıcı
/// sürükleyip bırakır. Konu/alıcı adresi gibi bilgiler adrese yazılmaz (belge adı tarayıcı geçmişine sızmaz).
/// Webmail service: only the public compose page is opened; the PDF stays local and is revealed for drag-and-drop.
/// </summary>
public sealed record WebmailProvider(string Id, string Name, Uri ComposeUrl)
{
    public static IReadOnlyList<WebmailProvider> All { get; } =
    [
        new("gmail", "Gmail", new Uri("https://mail.google.com/mail/?view=cm&fs=1")),
        new("outlook", "Outlook.com", new Uri("https://outlook.live.com/mail/0/deeplink/compose")),
        new("yahoo", "Yahoo Mail", new Uri("https://compose.mail.yahoo.com/")),
        new("yandex", "Yandex Mail", new Uri("https://mail.yandex.com/compose")),
    ];

    public static WebmailProvider? Find(string? id) => All.FirstOrDefault(p => p.Id == id);
}

/// <summary>
/// Platforma özgü e-posta bağdaştırıcısı (Windows: Simple MAPI; ileride macOS). SMTP, parola veya özel e-posta istemcisi YOKTUR:
/// yalnızca kullanıcının kendi e-posta uygulamasında, PDF ekli YENİ bir ileti penceresi açılır; göndermeyi kullanıcı tamamlar.
/// Platform adapter that opens a new message with the PDF attached in the user's own mail client; no SMTP, no passwords.
/// </summary>
public interface IEmailComposer
{
    /// <summary>Dosya eki destekleyen uyumlu uygulama; yoksa null (sahte başarı gösterilmez). / null when none.</summary>
    EmailClientInfo? DetectClient();

    /// <summary>
    /// Ek için yerel geçici dosya yolu üretir. Dosya e-posta uygulaması kullanırken SİLİNMEZ; eski dosyalar yalnızca bir
    /// sonraki açılışta, yeterince eskiyse temizlenir. / A fresh local temp path; never deleted while the client may use it.
    /// </summary>
    string NewAttachmentPath(string fileName);

    Task<EmailComposeOutcome> ComposeAsync(string attachmentPath, string subject, string body,
        CancellationToken cancellationToken);

    /// <summary>
    /// Web posta: <paramref name="provider"/> "yeni ileti" sayfasını varsayılan tarayıcıda açar ve PDF'yi dosya
    /// yöneticisinde seçili gösterir (otomatik ekleme MÜMKÜN DEĞİL). Her ikisi de başarısızsa false.
    /// Opens the compose page in the default browser and reveals the PDF; the file cannot be attached automatically.
    /// </summary>
    Task<bool> OpenWebmailAsync(WebmailProvider provider, string attachmentPath);

    /// <summary>Açılışta: bir günden eski geçici ek klasörlerini siler. / on startup, removes stale attachment folders.</summary>
    void CleanupStale();
}
