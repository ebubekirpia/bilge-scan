using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>
/// P019C: ham taramalar için yerel, düzenlenebilir tablo tanıma — SİMÜLASYON (sahte Tesseract tanıyıcısı).
/// Local, editable table recognition for raw scans, with a fake recognizer.
/// </summary>
public class TableUiTests
{
    private static (MainWindowViewModel Vm, FakeDocumentServices Fake, List<AppSettings> Saved) Create(int pages = 1)
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, saved) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        if (pages > 0)
        {
            vm.LoadDemoPages(TestHelpers.CreateDemoPages(pages), [pages]);
        }

        return (vm, fake, saved);
    }

    private static OcrPageResult TwoColumnTable(int rowOffset = 0) => new(1240, 1754,
    [
        new OcrWord("Ad", 10, 10 + rowOffset, 80, 30), new OcrWord("Tutar", 160, 10 + rowOffset, 80, 30),
        new OcrWord("Çağlar", 10, 110 + rowOffset, 80, 30), new OcrWord("1.234,56", 160, 110 + rowOffset, 80, 30),
    ]);

    [AvaloniaFact]
    public async Task Opening_the_table_reuses_the_cached_ocr_result_and_never_produces_a_pdf()
    {
        var (vm, fake, _) = Create();
        await vm.RecognizeTextCommand.ExecuteAsync(null); // ilk OCR çağrısı / first OCR call, populates the cache
        vm.CloseRecognizeTextCommand.Execute(null);

        await vm.OpenTableCommand.ExecuteAsync(null);

        Assert.Single(fake.Recognizer.Calls); // önbellekten: ikinci bir OCR çağrısı yok / cache hit: no second OCR call
        Assert.True(vm.IsTableOpen);
        Assert.Empty(fake.Exporter.PdfCalls);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task A_page_with_no_recurring_columns_gets_an_explicit_limitation_and_a_small_empty_grid()
    {
        // Varsayılan sahte OCR sonucu: sözcükler arasında büyük/yinelenen bir boşluk yok (düz yazı gibi).
        // Default fake OCR result: no large/recurring gap between words (prose-like).
        var (vm, _, _) = Create();

        await vm.OpenTableCommand.ExecuteAsync(null);

        Assert.Single(vm.TablePages);
        var page = vm.TablePages[0];
        Assert.NotNull(page.LimitationText);
        Assert.Single(page.Rows);
        Assert.Single(page.Rows[0]);
        Assert.Equal(string.Empty, page.Rows[0][0].Value);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Recognizes_a_table_per_page_and_exports_every_page_as_its_own_worksheet()
    {
        var (vm, fake, _) = Create(2);
        fake.Recognizer.Results[vm.Pages[0].ImagePath] = TwoColumnTable();
        fake.Recognizer.Results[vm.Pages[1].ImagePath] = TwoColumnTable();

        await vm.OpenTableCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.TablePages.Count);
        Assert.All(vm.TablePages, p => Assert.Null(p.LimitationText));
        Assert.Equal(["Ad", "Tutar"], vm.TablePages[0].Rows[0].Select(c => c.Value));
        Assert.Equal(["Çağlar", "1.234,56"], vm.TablePages[0].Rows[1].Select(c => c.Value));

        var target = Path.Combine(FakeDocumentServices.NewDir(), "tablo.xlsx");
        fake.Dialogs.SaveAnswers.Enqueue(target);
        await vm.SaveTableXlsxCommand.ExecuteAsync(null);

        using var zip = System.IO.Compression.ZipFile.OpenRead(target);
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet1.xml"));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
        Assert.True(vm.IsDocumentDirty); // tablo dışa aktarma belgeyi değiştirmez; belge hâlâ kaydedilmedi / unaffected document state
        Assert.Empty(fake.Exporter.PdfCalls);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Csv_export_writes_only_the_displayed_page_and_edited_values()
    {
        var (vm, fake, _) = Create(2);
        fake.Recognizer.Results[vm.Pages[0].ImagePath] = TwoColumnTable();
        fake.Recognizer.Results[vm.Pages[1].ImagePath] = TwoColumnTable(rowOffset: 300);

        await vm.OpenTableCommand.ExecuteAsync(null);
        vm.SelectedTablePage = vm.TablePages[1];
        vm.SelectedTablePage.Rows[1][1].Value = "9.999,00"; // kullanıcı düzeltmesi / user correction

        var target = Path.Combine(FakeDocumentServices.NewDir(), "tablo.csv");
        fake.Dialogs.SaveAnswers.Enqueue(target);
        await vm.SaveTableCsvCommand.ExecuteAsync(null);

        var text = System.Text.Encoding.UTF8.GetString((await File.ReadAllBytesAsync(target))[3..]);
        Assert.Contains("9.999,00", text, StringComparison.Ordinal);
        Assert.DoesNotContain("1.234,56", text, StringComparison.Ordinal); // yalnızca görüntülenen sayfa / only the displayed page
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Add_and_remove_row_and_column_keep_the_grid_rectangular_and_never_go_below_one()
    {
        var (vm, fake, _) = Create();
        fake.Recognizer.Results[vm.Pages[0].ImagePath] = TwoColumnTable();
        await vm.OpenTableCommand.ExecuteAsync(null);
        var page = vm.SelectedTablePage!;
        Assert.Equal(2, page.Rows.Count);

        vm.AddTableRowCommand.Execute(null);
        Assert.Equal(3, page.Rows.Count);
        Assert.Equal(2, page.Rows[2].Count); // yeni satır aynı sütun sayısında / new row matches the column count

        vm.AddTableColumnCommand.Execute(null);
        Assert.All(page.Rows, row => Assert.Equal(3, row.Count));

        while (vm.RemoveTableRowCommand.CanExecute(null))
        {
            vm.RemoveTableRowCommand.Execute(null);
        }

        Assert.Single(page.Rows); // en az bir satır kalır / at least one row remains
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Cancelling_keeps_the_document_and_reports_cancellation()
    {
        var (vm, fake, _) = Create(3);
        fake.Recognizer.Gate = new TaskCompletionSource();
        var run = vm.OpenTableCommand.ExecuteAsync(null);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.True(vm.IsBusy);
        vm.CancelBusyCommand.Execute(null);
        await run;

        Assert.False(vm.IsTableOpen);
        Assert.Equal(3, vm.Pages.Count);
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

        Assert.False(vm.OpenTableCommand.CanExecute(null));
        vm.Dispose();
    }
}
