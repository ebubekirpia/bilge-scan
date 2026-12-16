using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>P005 OCR seçenekleri: varsayılan kapalı, bileşen yoksa devre dışı, dil, tek seferlik kayıt (SİMÜLASYON).</summary>
public class OcrOptionTests
{
    private static (MainWindowViewModel Vm, FakeDocumentServices Fake, List<AppSettings> Saved) Create(
        OcrAvailability availability, AppSettings? settings = null)
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        fake.Exporter.OcrAvailability = availability;
        var (vm, saved) = TestHelpers.CreateViewModel(settings ?? AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(3), [3]);
        return (vm, fake, saved);
    }

    private static readonly OcrAvailability _both = new(true, true, true);

    [AvaloniaFact]
    public async Task Ocr_is_off_by_default_even_when_components_exist()
    {
        var (vm, fake, _) = Create(_both);
        Assert.True(vm.IsOcrAvailable);
        Assert.False(vm.IsOcrSettingOn);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "a.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);
        Assert.Null(fake.Exporter.PdfOptions.Single().Ocr);
    }

    [AvaloniaFact]
    public async Task Turning_ocr_on_is_remembered_and_sent_with_the_chosen_language()
    {
        var (vm, fake, saved) = Create(_both);
        vm.ToggleOcrCommand.Execute(null);
        vm.SetOcrLanguageCommand.Execute(OcrLanguage.Turkish);
        Assert.True(saved[^1].PdfOcr);
        Assert.Equal(OcrLanguage.Turkish, saved[^1].PdfOcrLanguage);
        Assert.True(vm.IsOcrLangTurkish);
        Assert.Contains("OCR", vm.PdfProfileTip, StringComparison.Ordinal);

        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "a.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);
        Assert.Equal(OcrLanguage.Turkish, fake.Exporter.PdfOptions.Single().Ocr!.Language);

        vm.ToggleOcrCommand.Execute(null);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "b.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);
        Assert.Null(fake.Exporter.PdfOptions[1].Ocr);
    }

    [AvaloniaFact]
    public void Without_components_ocr_is_disabled_honestly_and_never_requested()
    {
        var (vm, _, _) = Create(OcrAvailability.None, AppSettings.Default with { HasCompletedOnboarding = true, PdfOcr = true });
        Assert.False(vm.IsOcrAvailable);
        Assert.False(vm.IsOcrOn);
        Assert.False(vm.OcrAction.IsImplemented);
        Assert.Contains("bulunamadı", vm.OcrToggleText, StringComparison.Ordinal);
        Assert.False(vm.SaveSearchablePdfCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void Only_installed_languages_can_be_picked()
    {
        var (vm, _, _) = Create(new OcrAvailability(true, false, true));
        Assert.False(vm.CanPickOcrBoth);
        Assert.False(vm.CanPickOcrTurkish);
        Assert.True(vm.CanPickOcrEnglish);
    }

    [AvaloniaFact]
    public async Task The_advanced_menu_item_makes_a_one_off_searchable_save_without_changing_the_setting()
    {
        var (vm, fake, saved) = Create(_both);
        Assert.True(vm.OcrAction.IsImplemented);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "a.pdf"));
        await vm.SaveSearchablePdfCommand.ExecuteAsync(null);
        Assert.NotNull(fake.Exporter.PdfOptions.Single().Ocr);
        Assert.DoesNotContain(saved, s => s.PdfOcr);

        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "b.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);
        Assert.Null(fake.Exporter.PdfOptions[1].Ocr);
    }

    [AvaloniaFact]
    public async Task Ocr_errors_are_reported_in_turkish_and_keep_the_document()
    {
        var (vm, fake, _) = Create(_both);
        vm.ToggleOcrCommand.Execute(null);
        fake.Exporter.FailOnCall = 1;
        fake.Exporter.FailKind = ExportErrorKind.OcrMixedDocument;
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "a.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);
        Assert.Equal(3, vm.Pages.Count);
        Assert.True(vm.IsScanMessageError);
        Assert.Contains("Belge kaydedilmedi", vm.ScanMessageBody, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_default_ocr_off_turkish_english_and_bad_language_is_normalised()
    {
        Assert.False(AppSettings.Default.PdfOcr);
        Assert.Equal(OcrLanguage.TurkishEnglish, AppSettings.Default.PdfOcrLanguage);
        var bad = (AppSettings.Default with { PdfOcrLanguage = (OcrLanguage)99 }).Normalize(BilgeScan.Core.Scanning.PlatformKind.Windows);
        Assert.Equal(OcrLanguage.TurkishEnglish, bad.PdfOcrLanguage);
    }
}
