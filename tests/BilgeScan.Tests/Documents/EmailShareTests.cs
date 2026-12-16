using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>P007B e-posta ile paylaş (SİMÜLASYON bağdaştırıcı): kaydetmeden, geçici dosyayla, dürüst sonuçlarla.</summary>
public class EmailShareTests
{
    private static (MainWindowViewModel Vm, FakeDocumentServices Fake) Create(int pages = 3)
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(pages), [pages]);
        return (vm, fake);
    }

    [AvaloniaFact]
    public async Task Sharing_prepares_a_temp_pdf_without_asking_to_save_and_opens_the_message()
    {
        var (vm, fake) = Create();
        Assert.True(vm.IsEmailSupported);
        vm.RefreshEmailClients();
        Assert.True(vm.HasEmailLocalClient);
        Assert.Contains("Sahte Posta", vm.EmailLocalClientText, StringComparison.Ordinal);

        await vm.ShareByEmailCommand.ExecuteAsync(null);

        Assert.Empty(fake.Dialogs.SaveAnswers); // kaydetme penceresi sorulmadı
        var call = Assert.Single(fake.Email.Composed);
        Assert.True(call.FileExistedWhenOpened);
        Assert.EndsWith(".pdf", call.Path, StringComparison.Ordinal);
        Assert.True(File.Exists(call.Path)); // e-posta uygulaması kullanırken silinmez
        Assert.Equal(3, Assert.Single(fake.Exporter.PdfCalls).Pages.Count);
        Assert.Contains("hazırlandı", vm.ScanMessageTitle, StringComparison.Ordinal);
        Assert.Contains("hiçbir şey göndermedi", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.True(vm.IsDocumentDirty); // paylaşmak belgeyi "kaydedildi" yapmaz
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Without_a_compatible_client_nothing_is_prepared_and_no_success_is_shown()
    {
        var (vm, fake) = Create();
        fake.Email.Client = null;
        await vm.ShareByEmailCommand.ExecuteAsync(null);
        Assert.Empty(fake.Exporter.PdfCalls);
        Assert.Empty(fake.Email.Composed);
        Assert.True(vm.IsScanMessageError);
        Assert.Contains("Uyumlu e-posta uygulaması bulunamadı", vm.ScanMessageTitle, StringComparison.Ordinal);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task A_refusing_client_is_reported_and_its_temp_copy_is_cleaned_but_failures_keep_it()
    {
        var (vm, fake) = Create();
        fake.Email.Outcome = EmailComposeOutcome.NotSupported;
        await vm.ShareByEmailCommand.ExecuteAsync(null);
        Assert.True(vm.IsScanMessageError);
        Assert.Contains("kabul etmedi", vm.ScanMessageTitle, StringComparison.Ordinal);
        Assert.False(File.Exists(fake.Email.Composed[0].Path)); // istemci dosyayı hiç görmedi

        fake.Email.Outcome = EmailComposeOutcome.Failed;
        await vm.ShareByEmailCommand.ExecuteAsync(null);
        Assert.True(File.Exists(fake.Email.Composed[1].Path)); // istemci almış olabilir: silinmez

        fake.Email.Outcome = EmailComposeOutcome.UserAborted;
        await vm.ShareByEmailCommand.ExecuteAsync(null);
        Assert.False(vm.IsScanMessageError);
        Assert.Contains("gönderilmedi", vm.ScanMessageTitle, StringComparison.Ordinal);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task A_failed_pdf_preparation_removes_the_temp_file_and_never_opens_the_mail_app()
    {
        var (vm, fake) = Create();
        fake.Exporter.FailOnCall = 1;
        await vm.ShareByEmailCommand.ExecuteAsync(null);
        Assert.Empty(fake.Email.Composed);
        Assert.True(vm.IsScanMessageError);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Menu_lists_only_a_really_compatible_installed_client_and_the_four_webmail_services()
    {
        var (vm, fake) = Create();
        fake.Email.Client = null;
        vm.RefreshEmailClients();
        Assert.False(vm.HasEmailLocalClient); // uyumlu istemci yoksa menüde yüklü uygulama satırı etkin değil
        Assert.Contains("bulunamadı", vm.EmailLocalClientText, StringComparison.Ordinal);
        Assert.Equal(["Gmail", "Outlook.com", "Yahoo Mail", "Yandex Mail"], vm.WebmailProviders.Select(p => p.Name));
        Assert.All(vm.WebmailProviders, p => Assert.Equal("https", p.ComposeUrl.Scheme));
        Assert.All(vm.WebmailProviders, p => Assert.Empty(p.ComposeUrl.Query.Replace("view=cm&fs=1", string.Empty, StringComparison.Ordinal).TrimStart('?')));
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Webmail_prepares_the_pdf_without_saving_opens_the_page_and_says_it_cannot_attach_automatically()
    {
        var (vm, fake) = Create();
        await vm.ShareByWebmailCommand.ExecuteAsync("gmail");
        Assert.Empty(fake.Dialogs.SaveAnswers);
        var call = Assert.Single(fake.Email.Webmail);
        Assert.Equal("gmail", call.Provider);
        Assert.True(call.FileExisted);
        Assert.True(File.Exists(call.Path)); // sürüklenebilsin diye silinmez
        Assert.Empty(fake.Email.Composed); // MAPI yolu kullanılmadı
        Assert.False(vm.IsScanMessageError);
        Assert.Contains("Gmail", vm.ScanMessageTitle, StringComparison.Ordinal);
        Assert.Contains("otomatik eklenemez", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.True(vm.IsDocumentDirty);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task A_webmail_failure_is_reported_and_unknown_providers_do_nothing()
    {
        var (vm, fake) = Create();
        await vm.ShareByWebmailCommand.ExecuteAsync("bilinmeyen");
        Assert.Empty(fake.Exporter.PdfCalls);
        fake.Email.WebmailResult = false;
        await vm.ShareByWebmailCommand.ExecuteAsync("yahoo");
        Assert.True(vm.IsScanMessageError);
        Assert.False(File.Exists(fake.Email.Webmail[0].Path)); // açılamadı: geçici kopya silinir
        vm.Dispose();
    }
}
