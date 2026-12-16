using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>P005 "PDF sıkıştır": var olan PDF → yeni küçük PDF; özgün dosya ve açık belge korunur (SİMÜLASYON).</summary>
public class CompressPdfTests
{
    private static (MainWindowViewModel Vm, FakeDocumentServices Fake) Create()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(2), [2]);
        return (vm, fake);
    }

    private static string MakeSource(int bytes)
    {
        var path = Path.Combine(FakeDocumentServices.NewDir(), "Rapor.pdf");
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [AvaloniaFact]
    public async Task Compress_writes_a_new_smaller_file_and_leaves_the_original_and_the_document_alone()
    {
        var (vm, fake) = Create();
        var source = MakeSource(500_000);
        var target = Path.Combine(Path.GetDirectoryName(source)!, "Rapor (küçük).pdf");
        fake.Dialogs.OpenAnswer = [source];
        fake.Dialogs.SaveAnswers.Enqueue(target);
        fake.Importer.PageCounts["Rapor.pdf"] = 3;
        var pagesBefore = vm.Pages.Count;

        Assert.True(vm.CompressPdfCommand.CanExecute(null));
        await vm.CompressPdfCommand.ExecuteAsync(null);

        Assert.True(File.Exists(target));
        Assert.Equal(500_000, new FileInfo(source).Length);
        Assert.Equal(pagesBefore, vm.Pages.Count); // belgeye sayfa eklenmez / no pages added
        Assert.Equal("PDF sıkıştırıldı", vm.ScanMessageTitle);
        Assert.Contains("488,3 KB → 1,2 KB", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.Contains("küçüldü", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.Equal("Rapor (küçük).pdf", Assert.Single(fake.Dialogs.SaveRequests).Suggested);
        Assert.Equal(PdfQualityProfile.Balanced, Assert.Single(fake.Exporter.PdfOptions).Profile);
        Assert.Equal(3, fake.Deleted.Count); // içe aktarılan geçici sayfalar silinir / temp pages removed
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(source)!, "*.bilgescan-tmp*"));
    }

    [AvaloniaFact]
    public async Task Compress_uses_the_selected_quality_profile()
    {
        var (vm, fake) = Create();
        vm.SetPdfProfileCommand.Execute(PdfQualityProfile.Small);
        var source = MakeSource(500_000);
        fake.Dialogs.OpenAnswer = [source];
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(Path.GetDirectoryName(source)!, "k.pdf"));
        await vm.CompressPdfCommand.ExecuteAsync(null);
        Assert.Equal(PdfQualityProfile.Small, Assert.Single(fake.Exporter.PdfOptions).Profile);
    }

    [AvaloniaFact]
    public async Task Compress_creates_no_file_when_the_result_is_not_smaller()
    {
        var (vm, fake) = Create();
        var source = MakeSource(300); // zaten çok küçük / already tiny
        var target = Path.Combine(Path.GetDirectoryName(source)!, "yeni.pdf");
        fake.Dialogs.OpenAnswer = [source];
        fake.Dialogs.SaveAnswers.Enqueue(target);

        await vm.CompressPdfCommand.ExecuteAsync(null);

        Assert.False(File.Exists(target));
        Assert.Equal("Sıkıştırma kazanç sağlamadı", vm.ScanMessageTitle);
        Assert.Equal(300, new FileInfo(source).Length);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(source)!, "*bilgescan-tmp*"));
    }

    [AvaloniaFact]
    public async Task Compress_never_overwrites_the_original_file()
    {
        var (vm, fake) = Create();
        var source = MakeSource(10_000);
        fake.Dialogs.OpenAnswer = [source];
        fake.Dialogs.SaveAnswers.Enqueue(source);

        await vm.CompressPdfCommand.ExecuteAsync(null);

        Assert.Empty(fake.Exporter.PdfCalls);
        Assert.Equal(10_000, new FileInfo(source).Length);
        Assert.True(vm.IsScanMessageError);
    }

    [AvaloniaFact]
    public async Task Cancelling_either_dialog_does_nothing()
    {
        var (vm, fake) = Create();
        await vm.CompressPdfCommand.ExecuteAsync(null); // dosya seçilmedi / nothing picked
        Assert.Empty(fake.Exporter.PdfCalls);

        var source = MakeSource(10_000);
        fake.Dialogs.OpenAnswer = [source];
        fake.Dialogs.SaveAnswers.Enqueue(null); // kaydetme penceresi iptal / save dialog cancelled
        await vm.CompressPdfCommand.ExecuteAsync(null);
        Assert.Empty(fake.Exporter.PdfCalls);
        Assert.Empty(fake.Importer.Calls);
    }

    [AvaloniaFact]
    public async Task A_failed_compression_keeps_everything_and_cleans_up()
    {
        var (vm, fake) = Create();
        fake.Exporter.FailOnCall = 1;
        var source = MakeSource(10_000);
        var target = Path.Combine(Path.GetDirectoryName(source)!, "x.pdf");
        fake.Dialogs.OpenAnswer = [source];
        fake.Dialogs.SaveAnswers.Enqueue(target);

        await vm.CompressPdfCommand.ExecuteAsync(null);

        Assert.False(File.Exists(target));
        Assert.True(vm.IsScanMessageError);
        Assert.Single(fake.Deleted); // içe aktarılan sayfa temizlendi
        Assert.Equal(10_000, new FileInfo(source).Length);
    }
}
