using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>
/// P004 belge akışları — SİMÜLASYON (sahte dışa/içe aktarma ve yazdırma hizmetleri). Gerçek PDF/resim motoru
/// BilgeScan.Export.Tests'te, gerçek cihaz kabulü ayrıca raporlanır.
/// P004 document flows with fake services; the real engines are tested in BilgeScan.Export.Tests.
/// </summary>
public class DocumentFlowTests
{
    private static (MainWindowViewModel Vm, FakeDocumentServices Fake, List<AppSettings> Saved) Create(int pages = 10,
        bool showWelcome = false)
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, saved) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: showWelcome, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        if (pages > 0)
        {
            vm.LoadDemoPages(TestHelpers.CreateDemoPages(pages), [3, 4, 3]);
        }

        return (vm, fake, saved);
    }

    /// <summary>Gerçek (demo olmayan) sayfalar içe aktarma yoluyla eklenir / real pages via the fake importer.</summary>
    private static async Task<(MainWindowViewModel Vm, FakeDocumentServices Fake, List<AppSettings> Saved)> CreateRealAsync(
        int pages = 3)
    {
        var (vm, fake, saved) = Create(pages: 0);
        fake.Importer.PageCounts["tarama.pdf"] = pages;
        await vm.ImportPathsAsync([Path.Combine(FakeDocumentServices.NewDir(), "tarama.pdf")]);
        return (vm, fake, saved);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
        {
            await Task.Delay(5);
            TestHelpers.Pump();
        }

        Assert.True(condition());
    }

    // ------------------------------------------------------------ PDF

    [AvaloniaFact]
    public async Task Save_pdf_exports_a_snapshot_marks_saved_names_the_document_and_remembers_the_folder()
    {
        var (vm, fake, saved) = Create();
        vm.Pages[1].Rotate(1);
        var dir = FakeDocumentServices.NewDir();
        var target = Path.Combine(dir, "Fatura Şubat.pdf");
        fake.Dialogs.SaveAnswers.Enqueue(target);

        Assert.True(vm.SavePdfCommand.CanExecute(null));
        Assert.True(vm.IsDocumentDirty);
        await vm.SavePdfCommand.ExecuteAsync(null);

        var (path, pages) = Assert.Single(fake.Exporter.PdfCalls);
        Assert.Equal(target, path);
        Assert.Equal(10, pages.Count);
        Assert.Equal(90, pages[1].Rotation);
        Assert.Equal(vm.Pages.Select(p => p.ImagePath), pages.Select(p => p.ImagePath));
        Assert.False(vm.IsDocumentDirty);
        Assert.Equal("Fatura Şubat", vm.DocumentTitle);
        Assert.Equal(dir, saved[^1].LastSaveFolder);
        Assert.Equal("PDF kaydedildi (10 sayfa)", vm.ScanMessageTitle);
        Assert.True(vm.HasOutputActions);

        vm.OpenOutputCommand.Execute(null);
        vm.ShowOutputInFolderCommand.Execute(null);
        Assert.Equal([target], fake.Dialogs.Opened);
        Assert.Equal([target], fake.Dialogs.Shown);

        // Kaydedilmiş belgede düzenleme yeniden "kaydedilmedi" yapar / edits after saving mark it unsaved
        vm.RotateRightCommand.Execute(null);
        Assert.True(vm.IsDocumentDirty);

        // Sonraki kayıt hatırlanan klasörde açılır / next save starts in the remembered folder
        fake.Dialogs.SaveAnswers.Enqueue(null);
        await vm.SavePdfCommand.ExecuteAsync(null);
        Assert.Equal(dir, fake.Dialogs.SaveRequests[^1].Folder);
        Assert.Equal("Fatura Şubat.pdf", fake.Dialogs.SaveRequests[^1].Suggested);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Cancelling_the_dialog_or_a_failed_save_keeps_the_document_unsaved()
    {
        var (vm, fake, _) = Create();
        fake.Dialogs.SaveAnswers.Enqueue(null);
        await vm.SavePdfCommand.ExecuteAsync(null);
        Assert.Empty(fake.Exporter.PdfCalls);
        Assert.True(vm.IsDocumentDirty);
        Assert.Equal(10, vm.Pages.Count);

        fake.Exporter.FailOnCall = 1;
        var failedDir = FakeDocumentServices.NewDir();
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(failedDir, "a.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);
        Assert.NotEqual(failedDir, vm.Settings.LastSaveFolder); // yazılamayan klasör hatırlanmaz / not remembered
        Assert.True(vm.IsDocumentDirty);
        Assert.Equal(10, vm.Pages.Count);
        Assert.True(vm.IsScanMessageError);
        Assert.Equal("Kaydedilemedi", vm.ScanMessageTitle);
        Assert.Contains("boş alan", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.Contains("Belgeniz değişmedi", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.False(vm.HasOutputActions);
        Assert.False(vm.IsBusy);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task A_running_save_blocks_scan_and_edits_and_escape_cancels_it_safely()
    {
        var (vm, fake, _) = Create();
        fake.Exporter.Gate = new TaskCompletionSource();
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "uzun.pdf"));

        var running = vm.SavePdfCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsBusy);
        Assert.Equal("PDF kaydediliyor…", vm.BusyText);
        foreach (var command in new System.Windows.Input.ICommand[] { vm.RotateRightCommand, vm.DeletePagesCommand,
                     vm.UndoCommand, vm.SaveImagesCommand, vm.PrintCommand, vm.ImportFilesCommand, vm.GoHomeCommand })
        {
            Assert.False(command.CanExecute(null));
        }

        Assert.True(vm.EscapeCommand.CanExecute(null));
        vm.EscapeCommand.Execute(null);
        await running;

        Assert.False(vm.IsBusy);
        Assert.True(vm.IsDocumentDirty);
        Assert.Equal(10, vm.Pages.Count);
        Assert.Equal("Kaydetme iptal edildi", vm.ScanMessageTitle);
        Assert.False(vm.IsScanMessageError);
        Assert.True(vm.RotateRightCommand.CanExecute(null));
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Saving_selected_pages_or_a_group_never_marks_the_document_saved()
    {
        var (vm, fake, _) = Create();
        vm.ActivatePage(vm.Pages[2], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[5], toggle: true, extend: false);
        vm.SetSaveScopeCommand.Execute(SaveScope.SelectedPages);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "secili.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);

        var (_, pages) = Assert.Single(fake.Exporter.PdfCalls);
        Assert.Equal([vm.Pages[2].ImagePath, vm.Pages[5].ImagePath], pages.Select(p => p.ImagePath));
        Assert.True(vm.IsDocumentDirty);
        Assert.Equal("Adsız belge", vm.DocumentTitle);

        vm.SelectedPages.Clear();
        vm.ActivatePage(vm.Pages[4], toggle: false, extend: false);
        vm.SetSaveScopeCommand.Execute(SaveScope.SelectedGroup);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "grup.pdf"));
        await vm.SavePdfCommand.ExecuteAsync(null);
        Assert.Equal(4, fake.Exporter.PdfCalls[^1].Pages.Count); // 2. grup 4 sayfa / group 2 has 4 pages
        Assert.True(vm.IsDocumentDirty);
        vm.Dispose();
    }

    // ------------------------------------------------------------ Resim / images

    [AvaloniaFact]
    public async Task Image_export_uses_the_chosen_format_asks_before_replacing_files_and_never_marks_saved()
    {
        var (vm, fake, _) = Create(pages: 3);
        var dir = FakeDocumentServices.NewDir();
        File.WriteAllText(Path.Combine(dir, "Belge-002.png"), "eski");
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "Belge.png"));

        var running = vm.SaveImagesCommand.ExecuteAsync("png");
        await WaitUntil(() => vm.IsOverwriteConfirmOpen);
        Assert.Contains("Belge-002.png", vm.OverwriteBodyText, StringComparison.Ordinal);
        vm.CancelOverwriteCommand.Execute(null);
        await running;
        Assert.Empty(fake.Exporter.ImageCalls);
        Assert.Equal("eski", File.ReadAllText(Path.Combine(dir, "Belge-002.png")));

        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "Belge.png"));
        running = vm.SaveImagesCommand.ExecuteAsync("png");
        await WaitUntil(() => vm.IsOverwriteConfirmOpen);
        vm.ConfirmOverwriteCommand.Execute(null);
        await running;
        var call = Assert.Single(fake.Exporter.ImageCalls);
        Assert.Equal(ImageExportFormat.Png, call.Format);
        Assert.Equal("3 resim dosyası kaydedildi", vm.ScanMessageTitle);
        Assert.True(vm.IsDocumentDirty);

        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "Kucuk.jpg"));
        await vm.SaveImagesCommand.ExecuteAsync("jpeg-small");
        Assert.Equal((ImageExportFormat.Jpeg, MainWindowViewModel.JpegSmallQuality),
            (fake.Exporter.ImageCalls[^1].Format, fake.Exporter.ImageCalls[^1].Quality));
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "Hepsi.tif"));
        await vm.SaveImagesCommand.ExecuteAsync("tiff");
        Assert.Equal(ImageExportFormat.Tiff, fake.Exporter.ImageCalls[^1].Format);
        Assert.True(vm.IsDocumentDirty);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Image_split_button_defaults_to_high_quality_jpeg_and_remembers_the_last_format()
    {
        var (vm, fake, _) = Create(pages: 2);
        var dir = FakeDocumentServices.NewDir();
        Assert.Equal("jpeg", vm.ImageSaveKind);
        Assert.True(vm.IsImageJpeg);

        // ana düğme: parametre olarak son biçim verilir
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "A.jpg"));
        await vm.SaveImagesCommand.ExecuteAsync(vm.ImageSaveKind);
        Assert.Equal((ImageExportFormat.Jpeg, MainWindowViewModel.JpegHighQuality),
            (fake.Exporter.ImageCalls[^1].Format, fake.Exporter.ImageCalls[^1].Quality));

        // okla seçilen biçim hatırlanır; ana düğme artık onu kullanır
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "B.png"));
        await vm.SaveImagesCommand.ExecuteAsync("png");
        Assert.Equal("png", vm.ImageSaveKind);
        Assert.True(vm.IsImagePng);
        Assert.False(vm.IsImageJpeg);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "C.png"));
        await vm.SaveImagesCommand.ExecuteAsync(vm.ImageSaveKind);
        Assert.Equal(ImageExportFormat.Png, fake.Exporter.ImageCalls[^1].Format);
        Assert.Contains("PNG", vm.SaveImageSplitTip, StringComparison.Ordinal);
        Assert.Equal("png", vm.Settings.ImageSaveKind);
        Assert.Equal("jpeg", new BilgeScan.Core.Settings.AppSettings { ImageSaveKind = "bmp" }.Normalize(BilgeScan.Core.Scanning.PlatformKind.Windows).ImageSaveKind);
        vm.Dispose();
    }

    // ------------------------------------------------------------ Ayrı belge ve ayraç / split-off and separators

    [AvaloniaFact]
    public async Task Split_off_saves_the_selection_as_a_separate_pdf_and_leaves_the_document_unchanged()
    {
        var (vm, fake, _) = Create();
        vm.ActivatePage(vm.Pages[0], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[9], toggle: true, extend: false);
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "ayri.pdf"));
        await vm.SplitOffCommand.ExecuteAsync(null);

        Assert.Equal(2, Assert.Single(fake.Exporter.PdfCalls).Pages.Count);
        Assert.Equal(10, vm.Pages.Count);
        Assert.True(vm.IsDocumentDirty);
        // Adsız belgeye tarihli öneri / an untitled document gets a dated suggestion
        Assert.Matches(@"^Belge \d{4}-\d{2}-\d{2} \d{2}\.\d{2} - ayrı\.pdf$", fake.Dialogs.SaveRequests[^1].Suggested);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Separators_split_the_document_into_pdfs_without_blank_pages_and_are_undoable()
    {
        var (vm, fake, _) = Create();
        Assert.False(vm.SplitPdfCommand.CanExecute(null));
        vm.ActivatePage(vm.Pages[2], toggle: false, extend: false);
        vm.ToggleSeparatorCommand.Execute(null);
        vm.ActivatePage(vm.Pages[6], toggle: false, extend: false);
        vm.ToggleSeparatorCommand.Execute(null);
        vm.ActivatePage(vm.Pages[9], toggle: false, extend: false);
        Assert.False(vm.ToggleSeparatorCommand.CanExecute(null)); // son sayfadan sonra ayraç olmaz / not after the last page
        Assert.True(vm.HasSeparators);
        Assert.True(vm.SplitPdfCommand.CanExecute(null));

        var dir = FakeDocumentServices.NewDir();
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "Dosya.pdf"));
        await vm.SplitPdfCommand.ExecuteAsync(null);

        Assert.Equal(["Dosya-1.pdf", "Dosya-2.pdf", "Dosya-3.pdf"], fake.Exporter.PdfCalls.Select(c => Path.GetFileName(c.Path)));
        Assert.Equal([3, 4, 3], fake.Exporter.PdfCalls.Select(c => c.Pages.Count));
        Assert.Equal(10, fake.Exporter.PdfCalls.Sum(c => c.Pages.Count)); // ayraç sayfa değildir / never a page
        Assert.Equal(10, vm.Pages.Count);
        Assert.Equal("Belge 3 PDF dosyasına bölündü", vm.ScanMessageTitle);

        vm.UndoCommand.Execute(null);
        Assert.False(vm.Pages[6].HasSeparatorAfter);
        Assert.True(vm.Pages[2].HasSeparatorAfter);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task A_failed_split_removes_only_the_parts_it_created()
    {
        var (vm, fake, _) = Create();
        vm.ActivatePage(vm.Pages[4], toggle: false, extend: false);
        vm.ToggleSeparatorCommand.Execute(null);
        var dir = FakeDocumentServices.NewDir();
        fake.Exporter.FailOnCall = 2;
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "Parca.pdf"));
        await vm.SplitPdfCommand.ExecuteAsync(null);

        Assert.Equal([Path.Combine(dir, "Parca-1.pdf")], fake.Deleted);
        Assert.True(vm.IsScanMessageError);
        Assert.Equal(10, vm.Pages.Count);
        vm.Dispose();
    }

    // ------------------------------------------------------------ Yazdırma / printing

    [AvaloniaFact]
    public async Task Printing_needs_confirmation_uses_the_chosen_printer_and_scope_and_failures_keep_the_document()
    {
        var (vm, fake, _) = Create(pages: 4);
        vm.PrintCommand.Execute(null);
        Assert.True(vm.IsPrintDialogOpen);
        Assert.Equal(["Ofis Yazıcısı", "Microsoft Print to PDF"], vm.Printers);
        Assert.Equal("Microsoft Print to PDF", vm.SelectedPrinter);
        Assert.Empty(fake.Printer.Jobs); // onaysız çıktı yok / nothing printed without confirmation

        vm.CancelPrintCommand.Execute(null);
        Assert.Empty(fake.Printer.Jobs);

        vm.ActivatePage(vm.Pages[1], toggle: true, extend: false);
        vm.SetSaveScopeCommand.Execute(SaveScope.SelectedPages);
        vm.PrintCommand.Execute(null);
        vm.SelectedPrinter = "Ofis Yazıcısı";
        await vm.ConfirmPrintCommand.ExecuteAsync(null);
        var job = Assert.Single(fake.Printer.Jobs);
        Assert.Equal("Ofis Yazıcısı", job.Printer);
        Assert.Single(job.Pages);
        Assert.Equal("1 sayfa yazıcıya gönderildi", vm.ScanMessageTitle);
        Assert.True(vm.IsDocumentDirty); // yazdırma kaydetme değildir / printing is not saving

        fake.Printer.Fail = true;
        vm.PrintCommand.Execute(null);
        await vm.ConfirmPrintCommand.ExecuteAsync(null);
        Assert.True(vm.IsScanMessageError);
        Assert.Equal("Yazdırılamadı", vm.ScanMessageTitle);
        Assert.Equal(4, vm.Pages.Count);
        vm.Dispose();
    }

    // ------------------------------------------------------------ İçe aktarma / import

    [AvaloniaFact]
    public async Task Import_from_welcome_creates_a_document_with_one_labelled_group_per_file()
    {
        var (vm, fake, _) = Create(pages: 0, showWelcome: true);
        var dir = FakeDocumentServices.NewDir();
        fake.Importer.PageCounts["sozlesme.pdf"] = 3;
        fake.Dialogs.OpenAnswer = [Path.Combine(dir, "sozlesme.pdf"), Path.Combine(dir, "makbuz.jpg")];
        Assert.True(vm.ImportFilesCommand.CanExecute(null));

        await vm.ImportFilesCommand.ExecuteAsync(null);

        Assert.False(vm.IsWelcomeVisible);
        Assert.Equal(4, vm.Pages.Count);
        Assert.Equal(2, vm.Groups.Count);
        Assert.Equal("sozlesme.pdf", vm.Groups[0].Title);
        Assert.Equal("makbuz.jpg", vm.Groups[1].Title);
        Assert.All(vm.Pages, p => Assert.False(p.IsDemo));
        Assert.All(vm.Pages, p => Assert.Equal(150, p.Dpi));
        Assert.Equal("4 sayfa içe aktarıldı", vm.ScanMessageTitle);
        Assert.True(vm.IsDocumentDirty);
        Assert.False(vm.UndoCommand.CanExecute(null)); // içe aktarma geçmişi kapatır / import closes the history
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Import_in_the_workspace_adds_a_group_and_reports_bad_files_without_losing_good_ones()
    {
        var (vm, fake, _) = Create(pages: 2);
        var dir = FakeDocumentServices.NewDir();
        fake.Importer.Failures["sifreli.pdf"] = ImportErrorKind.PasswordProtected;
        fake.Importer.PageCounts["sifreli.pdf"] = 2;
        fake.Importer.Failures["bozuk.png"] = ImportErrorKind.Corrupt;

        await vm.ImportPathsAsync([Path.Combine(dir, "yeni.png"), Path.Combine(dir, "sifreli.pdf"), Path.Combine(dir, "bozuk.png")]);

        Assert.Equal(3, vm.Pages.Count);
        Assert.Equal("yeni.png", vm.Groups[^1].Title);
        Assert.True(vm.IsScanMessageError);
        Assert.Equal("1 sayfa içe aktarıldı, 2 dosya aktarılamadı", vm.ScanMessageTitle);
        Assert.Contains("sifreli.pdf: parola korumalı PDF", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.Contains("bozuk.png: dosya bozuk veya okunamıyor", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.Single(fake.Deleted); // yarım kalan dosyanın aktarılan sayfası temizlenir / partial pages removed
        vm.Dispose();
    }

    // ------------------------------------------------------------ P020B: parola korumalı PDF / password-protected PDF

    [AvaloniaFact]
    public async Task Password_protected_pdf_retries_a_wrong_password_and_imports_with_the_right_one()
    {
        var (vm, fake, _) = Create(pages: 0);
        var dir = FakeDocumentServices.NewDir();
        fake.Importer.RequiredPasswords["gizli.pdf"] = "dogru";
        fake.Importer.PageCounts["gizli.pdf"] = 2;

        var importTask = vm.ImportPathsAsync([Path.Combine(dir, "gizli.pdf")]);
        await WaitUntil(() => vm.IsPasswordPromptOpen);
        Assert.Equal("gizli.pdf", vm.PasswordPromptFileName);
        Assert.False(vm.PasswordPromptIsRetry);
        Assert.False(vm.ConfirmPasswordPromptCommand.CanExecute(null)); // boş parola ile denenemez / empty is rejected

        vm.PasswordPromptValue = "yanlis";
        vm.ConfirmPasswordPromptCommand.Execute(null);
        await WaitUntil(() => vm.IsPasswordPromptOpen && vm.PasswordPromptIsRetry);

        vm.PasswordPromptValue = "dogru";
        vm.ConfirmPasswordPromptCommand.Execute(null);

        Assert.True(await importTask);
        TestHelpers.Pump();
        Assert.False(vm.IsPasswordPromptOpen);
        Assert.Equal(2, vm.Pages.Count);
        Assert.Equal(2, fake.Importer.PasswordRequests.Count);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Password_protected_pdf_cancel_adds_no_pages_but_keeps_other_imported_files()
    {
        var (vm, fake, _) = Create(pages: 0);
        var dir = FakeDocumentServices.NewDir();
        fake.Importer.RequiredPasswords["gizli.pdf"] = "dogru";
        fake.Importer.PageCounts["gizli.pdf"] = 2;

        var importTask = vm.ImportPathsAsync([Path.Combine(dir, "iyi.png"), Path.Combine(dir, "gizli.pdf")]);
        await WaitUntil(() => vm.IsPasswordPromptOpen);
        vm.CancelPasswordPromptCommand.Execute(null);

        Assert.False(await importTask); // kısmi başarı: bir dosya başarısız / partial success: one file failed
        Assert.Single(vm.Pages);
        Assert.Equal("iyi.png", vm.Groups[0].Title);
        Assert.Contains("gizli.pdf: parola korumalı PDF", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.Empty(fake.Deleted); // parola iptalinde hiç sayfa eklenmedi; silinecek bir şey yok
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Escape_cancels_only_the_password_prompt_and_leaves_other_files_unaffected()
    {
        var (vm, fake, _) = Create(pages: 0);
        var dir = FakeDocumentServices.NewDir();
        fake.Importer.RequiredPasswords["gizli.pdf"] = "dogru";

        var importTask = vm.ImportPathsAsync([Path.Combine(dir, "iyi.png"), Path.Combine(dir, "gizli.pdf")]);
        await WaitUntil(() => vm.IsPasswordPromptOpen);
        Assert.True(vm.EscapeCommand.CanExecute(null));
        vm.EscapeCommand.Execute(null);

        Assert.False(await importTask);
        Assert.False(vm.IsPasswordPromptOpen);
        Assert.Single(vm.Pages);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Importing_on_welcome_with_an_unsaved_document_asks_first_and_saving_continues_the_import()
    {
        var (vm, fake, _) = await CreateRealAsync(pages: 2);
        vm.GoHomeCommand.Execute(null);
        var dir = FakeDocumentServices.NewDir();
        await vm.ImportPathsAsync([Path.Combine(dir, "yeni.pdf")]);
        Assert.True(vm.IsNewDocumentConfirmOpen);
        Assert.Equal(2, vm.Pages.Count);

        // Kayıt başarısız: belge kapanmaz, içe aktarma yapılmaz / failed save keeps the document
        fake.Exporter.FailOnCall = 1;
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "eski.pdf"));
        await vm.SaveThenNewCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.Pages.Count);
        Assert.Equal(["tarama.pdf"], fake.Importer.Calls.Select(Path.GetFileName));

        vm.GoHomeCommand.Execute(null);
        await vm.ImportPathsAsync([Path.Combine(dir, "yeni.pdf")]);
        fake.Exporter.FailOnCall = 0;
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(dir, "eski.pdf"));
        await vm.SaveThenNewCommand.ExecuteAsync(null);
        await WaitUntil(() => fake.Importer.Calls.Count == 2 && !vm.IsBusy);
        Assert.Single(vm.Pages);
        Assert.Equal("yeni.pdf", vm.Groups[0].Title);
        Assert.True(vm.IsDocumentDirty);
        vm.Dispose();
    }

    // ------------------------------------------------------------ Onaylarda kaydet / save in confirmations

    [AvaloniaFact]
    public async Task Exit_save_closes_only_after_a_successful_save()
    {
        var (vm, fake, _) = await CreateRealAsync();
        var exits = 0;
        vm.ExitConfirmed += (_, _) => exits++;

        Assert.False(vm.RequestExit());
        Assert.True(vm.IsExitConfirmOpen);
        Assert.True(vm.SaveAndExitCommand.CanExecute(null));
        fake.Dialogs.SaveAnswers.Enqueue(null); // iptal / cancelled
        await vm.SaveAndExitCommand.ExecuteAsync(null);
        Assert.Equal(0, exits);
        Assert.True(vm.IsDocumentDirty);

        Assert.False(vm.RequestExit());
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "son.pdf"));
        await vm.SaveAndExitCommand.ExecuteAsync(null);
        Assert.Equal(1, exits);
        Assert.False(vm.IsDocumentDirty);
        Assert.True(vm.RequestExit()); // kaydedildi: soru yok / saved: no question
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Closing_the_window_during_a_save_cancels_it_first()
    {
        var (vm, fake, _) = await CreateRealAsync();
        fake.Exporter.Gate = new TaskCompletionSource();
        fake.Dialogs.SaveAnswers.Enqueue(Path.Combine(FakeDocumentServices.NewDir(), "x.pdf"));
        var running = vm.SavePdfCommand.ExecuteAsync(null);
        await WaitUntil(() => vm.IsBusy);
        Assert.False(vm.RequestExit());
        await running;
        Assert.False(vm.IsBusy);
        Assert.True(vm.IsDocumentDirty);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void With_document_services_the_p004_actions_and_compress_are_real_and_ocr_stays_planned()
    {
        var (vm, _, _) = Create();
        foreach (var action in new[] { vm.SavePdfAction, vm.SaveImageAction, vm.PrintAction, vm.SplitPdfAction,
                     vm.SplitOffAction, vm.SeparatorAction })
        {
            Assert.True(action.IsImplemented, action.Id);
        }

        Assert.False(vm.OcrAction.IsImplemented);
        Assert.True(vm.CompressAction.IsImplemented);
        Assert.True(vm.SaveThenNewCommand.CanExecute(null));
        vm.Dispose();
    }
}
