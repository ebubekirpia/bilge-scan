using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>R2 (OI-41): korunamayan PDF özellikleri kayıt öncesi bildirilir; varsayılan iptal; OCR sınırlaması açıkça söylenir.</summary>
public class FeatureLossTests
{
    private static async Task<(MainWindowViewModel Vm, FakeDocumentServices Fake)> CreateWithImport(
        PdfFeatureLoss lost, bool vector = false, AppSettings? settings = null)
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(settings ?? AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        var source = Path.Combine(FakeDocumentServices.NewDir(), "Form.pdf");
        File.WriteAllBytes(source, "%PDF-1.4"u8.ToArray());
        fake.Importer.Lost["Form.pdf"] = lost;
        if (vector)
        {
            fake.Importer.VectorFiles.Add("Form.pdf");
        }

        await vm.ImportPathsAsync([source]);
        return (vm, fake);
    }

    [AvaloniaFact]
    public async Task Imported_pages_carry_the_lost_features_of_their_source()
    {
        var (vm, _) = await CreateWithImport(PdfFeatureLoss.Forms | PdfFeatureLoss.Bookmarks);
        Assert.All(vm.Pages, p => Assert.Equal(PdfFeatureLoss.Forms | PdfFeatureLoss.Bookmarks, p.LostFeatures));
    }

    [AvaloniaFact]
    public async Task Saving_pages_with_lost_features_asks_first_and_cancel_is_the_default()
    {
        var (vm, fake) = await CreateWithImport(PdfFeatureLoss.Forms | PdfFeatureLoss.Signature);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "a.pdf"));
        var save = vm.SavePdfCommand.ExecuteAsync(null);
        Assert.True(vm.IsLossConfirmOpen);
        Assert.True(vm.IsAnyDialogOpen);
        Assert.Contains("Form alanları", vm.LossBodyText, StringComparison.Ordinal);
        Assert.Contains("imza", vm.LossBodyText, StringComparison.Ordinal);
        Assert.DoesNotContain("Yer imleri", vm.LossBodyText, StringComparison.Ordinal);
        Assert.Empty(fake.Dialogs.SaveRequests); // dosya seçimi henüz yok / nothing asked yet

        vm.EscapeCommand.Execute(null); // Esc = vazgeç
        await save;
        Assert.False(vm.IsLossConfirmOpen);
        Assert.Empty(fake.Exporter.PdfCalls);
        Assert.Empty(fake.Dialogs.SaveRequests);
    }

    [AvaloniaFact]
    public async Task Choosing_save_anyway_writes_the_file()
    {
        var (vm, fake) = await CreateWithImport(PdfFeatureLoss.InternalLinks);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "a.pdf"));
        var save = vm.SavePdfCommand.ExecuteAsync(null);
        Assert.True(vm.IsLossConfirmOpen);
        vm.AcceptLossCommand.Execute(null);
        await save;
        Assert.Single(fake.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task Cancel_button_writes_nothing_and_the_document_stays_unsaved()
    {
        var (vm, fake) = await CreateWithImport(PdfFeatureLoss.Bookmarks);
        var save = vm.SavePdfCommand.ExecuteAsync(null);
        vm.CancelLossCommand.Execute(null);
        await save;
        Assert.Empty(fake.Exporter.PdfCalls);
        Assert.True(vm.HasPages);
    }

    [AvaloniaFact]
    public async Task Pages_without_lost_features_save_without_any_question()
    {
        var (vm, fake) = await CreateWithImport(PdfFeatureLoss.None);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "a.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);
        Assert.False(vm.IsLossConfirmOpen);
        Assert.Single(fake.Exporter.PdfCalls);
    }

    [AvaloniaFact]
    public async Task Compress_asks_about_the_source_features_and_cancel_creates_nothing()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(2), [2]);
        var source = Path.Combine(FakeDocumentServices.NewDir(), "Rapor.pdf");
        File.WriteAllBytes(source, new byte[1000]);
        fake.Importer.Lost["Rapor.pdf"] = PdfFeatureLoss.Forms;
        fake.Dialogs.OpenAnswer = [source];
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(Path.GetDirectoryName(source)!, "Rapor-kucuk.pdf"));
        var run = vm.CompressPdfCommand.ExecuteAsync(null);
        Assert.True(vm.IsLossConfirmOpen);
        vm.CancelLossCommand.Execute(null);
        await run;
        Assert.Empty(fake.Exporter.PdfCalls);
        Assert.Empty(fake.Dialogs.SaveRequests);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(source)!, "Rapor-kucuk.pdf")));
    }

    [AvaloniaFact]
    public async Task Ocr_save_preserves_imported_vector_pages_and_reports_unverified_coverage()
    {
        var (vm, fake) = await CreateWithImport(PdfFeatureLoss.None, vector: true,
            AppSettings.Default with { HasCompletedOnboarding = true, PdfOcr = true });
        fake.Exporter.OcrAvailability = new OcrAvailability(true, true, true);
        var vectorPath = Assert.Single(vm.Pages).VectorPdfPath;
        Assert.NotNull(vectorPath);
        var raster = Path.Combine(FakeDocumentServices.NewDir(), "scan.png");
        File.WriteAllBytes(raster, [1, 2, 3]);
        await vm.ImportPathsAsync([raster]);
        Assert.Equal(2, vm.Pages.Count);
        Assert.True(vm.IsOcrOn);
        fake.Exporter.PdfResultOverride = new PdfExportResult(2000, 800, OcrPages: 1, OcrPreservedPages: 1);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "a.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);
        var call = Assert.Single(fake.Exporter.PdfCalls);
        Assert.Single(fake.Dialogs.SaveRequests);
        Assert.Equal(2, call.Pages.Count);
        Assert.Equal(vectorPath, call.Pages[0].VectorPdfPath);
        Assert.Null(call.Pages[1].VectorPdfPath);
        Assert.NotNull(Assert.Single(fake.Exporter.PdfOptions).Ocr);
        Assert.False(vm.IsScanMessageError);
        Assert.Contains("metin tanındı", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.Contains("metin kapsamı doğrulanmadı", vm.ScanMessageBody, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Mixed_ocr_still_asks_before_losing_pdf_features_and_cancel_writes_nothing()
    {
        var (vm, fake) = await CreateWithImport(PdfFeatureLoss.Forms, vector: true,
            AppSettings.Default with { HasCompletedOnboarding = true, PdfOcr = true });
        fake.Exporter.OcrAvailability = new OcrAvailability(true, true, true);
        var save = vm.SavePdfCommand.ExecuteAsync(null);
        Assert.True(vm.IsLossConfirmOpen);
        Assert.Empty(fake.Dialogs.SaveRequests);
        vm.CancelLossCommand.Execute(null);
        await save;
        Assert.Empty(fake.Exporter.PdfCalls);
        Assert.True(vm.HasPages);
    }
}
