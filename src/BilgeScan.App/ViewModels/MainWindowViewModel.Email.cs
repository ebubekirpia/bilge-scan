using BilgeScan.App.Localization;
using BilgeScan.Core.Documents;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// E-posta ile paylaş (P007B): önce kaydetmeyi İSTEMEZ. PDF yerel bir geçici dosyaya hazırlanır ve kullanıcının e-posta
/// uygulamasında PDF ekli YENİ bir ileti açılır; göndermeyi kullanıcı tamamlar. SMTP, parola veya özel istemci yoktur.
/// Uyumlu uygulama yoksa ya da çağrı reddedilirse açıkça bildirilir (sahte başarı yok). Geçici dosya e-posta uygulaması
/// kullanırken silinmez. Belgeyi "kaydedildi" yapmaz.
/// Share by email: a PDF temp copy is attached to a new message in the user's own mail client; nothing is sent by Bilge Scan.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Bu platformda e-posta bağdaştırıcısı var mı (düğme görünür mü)? / is there an adapter on this platform?</summary>
    public bool IsEmailSupported => _documents?.Email is not null && _documents.Exporter is not null;

    private bool CanShareEmail => IsEmailSupported && IsPdfExportAvailable && CanTransfer;

#pragma warning disable CA1822 // XAML bağlama kaynağı örnek üye olmalı
    public string EmailToolTip => Localizer.Instance["Email_Button_Tip"];

    /// <summary>Menüde gösterilecek yüklü istemci adı; uyumlu yoksa boş. / name of the installed compatible client, or empty.</summary>
    [ObservableProperty]
    private string _emailLocalClientName = string.Empty;

    public bool HasEmailLocalClient => EmailLocalClientName.Length > 0;

    public string EmailLocalClientText => HasEmailLocalClient
        ? Localizer.Instance.Format("Email_Menu_Local_Format", EmailLocalClientName)
        : Localizer.Instance["Email_Menu_None"];

    /// <summary>Menü açılırken yüklü uyumlu istemciyi yeniden algılar (kurulum sonradan değişmiş olabilir).</summary>
    public void RefreshEmailClients() => EmailLocalClientName = _documents?.Email?.DetectClient()?.Name ?? string.Empty;

    partial void OnEmailLocalClientNameChanged(string value)
    {
        OnPropertyChanged(nameof(HasEmailLocalClient));
        OnPropertyChanged(nameof(EmailLocalClientText));
    }

    /// <summary>Web posta seçenekleri (menü). / webmail choices for the menu.</summary>
    public IReadOnlyList<WebmailProvider> WebmailProviders => WebmailProvider.All;
#pragma warning restore CA1822

    /// <summary>Gönderilecek PDF'yi yerel geçici dosyaya hazırlar; kullanıcı vazgeçerse/hata olursa null (geçici dosya temizlenir).</summary>
    private async Task<(string Path, PdfExportResult? Result)?> PrepareEmailPdfAsync()
    {
        var composer = _documents!.Email!;
        var loc = Localizer.Instance;
        var pages = PagesFor(SaveScope);
        if (pages.Count == 0 || IsBusy || IsScanInProgress)
        {
            return null;
        }

        if (!await ConfirmFeatureLossAsync(pages).ConfigureAwait(true))
        {
            return null; // varsayılan iptal; hiçbir şey hazırlanmaz
        }

        var path = composer.NewAttachmentPath(DefaultDocumentName + ".pdf");
        var snapshot = pages.Select(p => p.ToExportPage()).ToList();
        var options = PdfOptions;
        PdfExportResult? result = null;
        var error = await RunBusyAsync(loc["Busy_PreparingEmail"], async (progress, ct) =>
            result = await _documents.Exporter!.ExportPdfAsync(snapshot, path, options, progress, ct).ConfigureAwait(false))
            .ConfigureAwait(true);
        if (error is not null)
        {
            TryDeleteAttachmentFolder(path);
            ShowExportError(error.Value);
            return null;
        }

        return (path, result);
    }

    [RelayCommand(CanExecute = nameof(CanShareEmail))]
    private async Task ShareByEmail()
    {
        var composer = _documents!.Email!;
        var loc = Localizer.Instance;
        if (composer.DetectClient() is null)
        {
            SetScanMessage(loc["Email_NoClient"], loc["Email_NoClientBody"], isError: true);
            return;
        }

        if (await PrepareEmailPdfAsync().ConfigureAwait(true) is not { } prepared)
        {
            return;
        }

        var (path, result) = prepared;
        var outcome = await composer.ComposeAsync(path, DefaultDocumentName, string.Empty, CancellationToken.None)
            .ConfigureAwait(true);
        switch (outcome)
        {
            case EmailComposeOutcome.Opened:
                SetScanMessage(loc["Email_Opened"], AppendOcrSummary(loc["Email_OpenedBody"], result), isError: false);
                break;
            case EmailComposeOutcome.UserAborted:
                SetScanMessage(loc["Email_Aborted"], loc["Email_AbortedBody"], isError: false);
                break;
            case EmailComposeOutcome.NoClient:
                TryDeleteAttachmentFolder(path);
                SetScanMessage(loc["Email_NoClient"], loc["Email_NoClientBody"], isError: true);
                break;
            case EmailComposeOutcome.NotSupported:
                TryDeleteAttachmentFolder(path);
                SetScanMessage(loc["Email_NotSupported"], loc["Email_NotSupportedBody"], isError: true);
                break;
            default:
                // istemci dosyayı almış olabilir: geçici dosya silinmez (sonraki açılışta eskiyse temizlenir)
                SetScanMessage(loc["Email_Failed"], loc["Email_FailedBody"], isError: true);
                break;
        }
    }

    /// <summary>
    /// Web posta (Gmail, Outlook.com, Yahoo Mail, Yandex Mail): "yeni ileti" sayfası tarayıcıda açılır, PDF klasörde seçili
    /// gösterilir. PDF sayfaya OTOMATİK EKLENMEZ — kullanıcıya açıkça söylenir. Hesap/parola/OAuth/SMTP yok.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanShareEmail))]
    private async Task ShareByWebmail(string? providerId)
    {
        var loc = Localizer.Instance;
        if (WebmailProvider.Find(providerId) is not { } provider)
        {
            return;
        }

        if (await PrepareEmailPdfAsync().ConfigureAwait(true) is not { } prepared)
        {
            return;
        }

        var (path, result) = prepared;
        if (await _documents!.Email!.OpenWebmailAsync(provider, path).ConfigureAwait(true))
        {
            SetScanMessage(loc.Format("Email_Web_Opened_Format", provider.Name),
                AppendOcrSummary(loc["Email_Web_OpenedBody"], result), isError: false);
        }
        else
        {
            TryDeleteAttachmentFolder(path);
            SetScanMessage(loc["Email_Web_Failed"], loc["Email_Web_FailedBody"], isError: true);
        }
    }

    /// <summary>E-posta uygulaması dosyayı hiç görmediyse (reddedildi) geçici klasör hemen temizlenir.</summary>
    private static void TryDeleteAttachmentFolder(string path)
    {
        try
        {
            if (Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // kalıntı sonraki açılışta temizlenir
        }
    }
}
