using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>
/// P019A: PDF'ten bağımsız metin tanıma — SİMÜLASYON (sahte Tesseract tanıyıcısı). Gerçek motor
/// BilgeScan.Export.Tests'te değil; bu özellik hiçbir PDF üretmediği için P004'ün PDF/resim testlerinden ayrıdır.
/// PDF-independent text recognition, with a fake recognizer; never produces a PDF.
/// </summary>
public class TextRecognitionTests
{
    private static (MainWindowViewModel Vm, FakeDocumentServices Fake, List<AppSettings> Saved) Create(int pages = 10)
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, saved) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        if (pages > 0)
        {
            vm.LoadDemoPages(TestHelpers.CreateDemoPages(pages), [3, 4, 3]);
        }

        return (vm, fake, saved);
    }

    [AvaloniaFact]
    public async Task Recognizes_only_the_selected_pages()
    {
        var (vm, fake, _) = Create();
        vm.ActivatePage(vm.Pages[2], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[5], toggle: true, extend: false);
        vm.SetSaveScopeCommand.Execute(SaveScope.SelectedPages);

        await vm.RecognizeTextCommand.ExecuteAsync(null);

        Assert.True(vm.IsRecognizeTextOpen);
        Assert.Equal([vm.Pages[2].ImagePath, vm.Pages[5].ImagePath],
            fake.Recognizer.Calls.Select(c => c.ImagePath));
        Assert.Contains("Örnek satır", vm.RecognizeTextBody, StringComparison.Ordinal);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Recognizes_the_current_scan_group()
    {
        var (vm, fake, _) = Create(); // gruplar: 3, 4, 3 sayfa / groups of 3, 4, 3 pages
        vm.ActivatePage(vm.Pages[4], toggle: false, extend: false); // ikinci grup / second group
        vm.SetSaveScopeCommand.Execute(SaveScope.SelectedGroup);

        await vm.RecognizeTextCommand.ExecuteAsync(null);

        Assert.Equal(4, fake.Recognizer.Calls.Count);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Recognizes_all_pages_by_default_even_when_the_document_is_unsaved()
    {
        var (vm, fake, _) = Create(2);
        Assert.True(vm.IsDocumentDirty); // hiç kaydedilmedi / never saved
        Assert.Equal(SaveScope.AllPages, vm.SaveScope);

        await vm.RecognizeTextCommand.ExecuteAsync(null);

        Assert.Equal(2, fake.Recognizer.Calls.Count);
        Assert.True(vm.IsDocumentDirty); // metin tanıma belgeyi değiştirmez / recognition never touches the document
        Assert.Empty(fake.Exporter.PdfCalls); // hiçbir PDF üretilmedi / no PDF was produced
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Preserves_turkish_characters_and_line_order()
    {
        var (vm, fake, _) = Create(1);
        fake.Recognizer.Results[vm.Pages[0].ImagePath] = new OcrPageResult(1240, 1754,
        [
            new OcrWord("İlk", 10, 10, 60, 30), new OcrWord("satır:", 80, 10, 60, 30), new OcrWord("çöğüşı", 150, 10, 90, 30),
            new OcrWord("İkinci", 10, 60, 90, 30), new OcrWord("satır", 110, 60, 70, 30),
        ]);

        await vm.RecognizeTextCommand.ExecuteAsync(null);

        Assert.Equal("İlk satır: çöğüşı" + Environment.NewLine + "İkinci satır", vm.RecognizeTextBody);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task A_failed_page_is_reported_separately_from_a_genuinely_blank_page()
    {
        var (vm, fake, _) = Create(2);
        fake.Recognizer.Results[vm.Pages[0].ImagePath] = null; // tanıma hatası / recognition failure
        fake.Recognizer.Results[vm.Pages[1].ImagePath] = new OcrPageResult(1240, 1754, []); // gerçekten boş / genuinely blank

        await vm.RecognizeTextCommand.ExecuteAsync(null);

        Assert.Contains("1 boş", vm.RecognizeTextStatusText, StringComparison.Ordinal);
        Assert.Contains("1 tanınamadı", vm.RecognizeTextStatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("Örnek", vm.RecognizeTextBody ?? string.Empty, StringComparison.Ordinal);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Cancelling_keeps_the_document_and_reports_cancellation()
    {
        var (vm, fake, _) = Create(3);
        fake.Recognizer.Gate = new TaskCompletionSource();
        var run = vm.RecognizeTextCommand.ExecuteAsync(null);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.True(vm.IsBusy);
        vm.CancelBusyCommand.Execute(null);
        await run;

        Assert.False(vm.IsRecognizeTextOpen);
        Assert.Contains("iptal", vm.ScanMessageTitle, StringComparison.Ordinal);
        Assert.Equal(3, vm.Pages.Count);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task A_cached_result_is_reused_until_the_page_is_rotated()
    {
        var (vm, fake, _) = Create(1);
        await vm.RecognizeTextCommand.ExecuteAsync(null);
        Assert.Single(fake.Recognizer.Calls);
        vm.CloseRecognizeTextCommand.Execute(null);

        await vm.RecognizeTextCommand.ExecuteAsync(null); // aynı sayfa/döndürme/dil: önbellekten / cache hit
        Assert.Single(fake.Recognizer.Calls);

        vm.CloseRecognizeTextCommand.Execute(null);
        vm.ActivatePage(vm.Pages[0], toggle: false, extend: false);
        Assert.True(vm.RotateRightCommand.CanExecute(null));
        vm.RotateRightCommand.Execute(null);
        Assert.Equal(90, vm.Pages[0].Rotation);
        await vm.RecognizeTextCommand.ExecuteAsync(null);
        Assert.Equal(2, fake.Recognizer.Calls.Count); // döndürme değişti: yeniden tanınır / rotation changed: re-recognized
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Vector_pdf_pages_are_skipped_not_guessed_or_rasterized()
    {
        var (vm, fake, _) = Create(0);
        fake.Importer.VectorFiles.Add("vektor.pdf");
        fake.Importer.PageCounts["vektor.pdf"] = 1;
        await vm.ImportPathsAsync([Path.Combine(FakeDocumentServices.NewDir(), "vektor.pdf"),
            Path.Combine(FakeDocumentServices.NewDir(), "duz.png")]);
        Assert.Equal(2, vm.Pages.Count);

        await vm.RecognizeTextCommand.ExecuteAsync(null);

        Assert.Single(fake.Recognizer.Calls); // vektör sayfa hiç OCR'a verilmedi / the vector page never reached OCR
        Assert.Contains("atlandı", vm.RecognizeTextStatusText, StringComparison.Ordinal);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Saving_as_txt_writes_utf8_and_uses_the_save_dialog_for_a_new_file()
    {
        var (vm, fake, _) = Create(1);
        await vm.RecognizeTextCommand.ExecuteAsync(null);
        var target = Path.Combine(FakeDocumentServices.NewDir(), "tanindi.txt");
        fake.Dialogs.SaveAnswers.Enqueue(target);

        await vm.SaveRecognizedTextCommand.ExecuteAsync(null);

        Assert.Equal(vm.RecognizeTextBody, File.ReadAllText(target, System.Text.Encoding.UTF8));
        Assert.Single(fake.Dialogs.SaveRequests); // dosya adı kullanıcıya sorulur / the file name is asked, never silent
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Saving_word_uses_edited_text_and_preserves_document_state()
    {
        var (vm, fake, _) = Create(2);
        await vm.RecognizeTextCommand.ExecuteAsync(null);
        Assert.True(vm.SaveRecognizedWordCommand.CanExecute(null));
        vm.RecognizeTextBody = "Düzeltilmiş metin & çığ";
        var target = Path.Combine(FakeDocumentServices.NewDir(), "metin.docx");
        fake.Dialogs.SaveAnswers.Enqueue(target);
        await vm.SaveRecognizedWordCommand.ExecuteAsync(null);
        using var zip = System.IO.Compression.ZipFile.OpenRead(target);
        using var input = zip.GetEntry("word/document.xml")!.Open();
        var doc = System.Xml.Linq.XDocument.Load(input);
        System.Xml.Linq.XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        Assert.Equal("Düzeltilmiş metin & çığ", Assert.Single(doc.Descendants(w + "t")).Value);
        Assert.Empty(doc.Descendants(w + "pageBreakBefore"));
        Assert.Equal(2, vm.Pages.Count);
        Assert.True(vm.IsDocumentDirty);
        Assert.Empty(fake.Exporter.PdfCalls);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Unavailable_without_the_recognizer_component_is_reported_honestly()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices { DisableRecognizer = true };
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(1));

        Assert.False(vm.IsTextRecognitionAvailable);
        Assert.False(vm.RecognizeTextCommand.CanExecute(null));
        vm.Dispose();
    }
}
