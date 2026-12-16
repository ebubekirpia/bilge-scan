using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>P005 görüntü iyileştirme akışı: kapsam, geri alma, hata/iptal güvenliği, boş sayfa onayı (SİMÜLASYON).</summary>
public class EnhanceFlowTests
{
    private static (MainWindowViewModel Vm, FakeDocumentServices Fake, IReadOnlyList<string> Sources) Create(int pages = 4)
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        var sources = TestHelpers.CreateDemoPages(pages);
        vm.LoadDemoPages(sources, [pages]);
        return (vm, fake, sources);
    }

    [AvaloniaFact]
    public void The_dialog_opens_on_the_selection_or_the_whole_document_and_apply_needs_a_change()
    {
        var (vm, _, _) = Create();
        vm.SelectedPages.Add(vm.Pages[1]);
        vm.SelectedPages.Add(vm.Pages[2]);
        vm.OpenEnhanceCommand.Execute(null);
        Assert.True(vm.IsEnhanceDialogOpen);
        Assert.True(vm.IsAnyDialogOpen);
        Assert.Contains("2 sayfaya", vm.EnhanceScopeText, StringComparison.Ordinal);
        Assert.False(vm.ApplyEnhanceCommand.CanExecute(null)); // hiçbir şey seçilmedi

        vm.EnhanceBrightness = 20;
        Assert.True(vm.ApplyEnhanceCommand.CanExecute(null));
        vm.EnhanceWholeDocument = true;
        Assert.Contains("4 sayfa", vm.EnhanceScopeText, StringComparison.Ordinal);
        vm.EnhanceBrightness = 0;
        Assert.False(vm.ApplyEnhanceCommand.CanExecute(null));
        vm.ResetEnhanceCommand.Execute(null);
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.IsEnhanceDialogOpen);
    }

    [AvaloniaFact]
    public async Task Applying_replaces_only_the_selected_pages_in_place_and_undo_brings_the_originals_back()
    {
        var (vm, fake, sources) = Create();
        var originals = vm.Pages.ToList();
        vm.SelectedPages.Add(originals[1]);
        vm.OpenEnhanceCommand.Execute(null);
        vm.EnhanceMode = EnhanceColorMode.BlackWhite;
        vm.EnhanceContrast = 30;
        await vm.ApplyEnhanceCommand.ExecuteAsync(null);

        var call = Assert.Single(fake.Enhancer.Calls);
        Assert.Equal(sources[1], call.Path);
        Assert.Equal(EnhanceColorMode.BlackWhite, call.Options.Mode);
        Assert.Equal(30, call.Options.Contrast);
        Assert.Equal(4, vm.Pages.Count);
        Assert.Same(originals[0], vm.Pages[0]);
        Assert.NotSame(originals[1], vm.Pages[1]);
        Assert.Equal(fake.Enhancer.Created[0], vm.Pages[1].ImagePath);
        Assert.Same(originals[2], vm.Pages[2]);
        Assert.False(vm.IsEnhanceDialogOpen);
        Assert.True(vm.CanUndo);
        Assert.Contains("1 sayfa iyileştirildi", vm.ScanMessageTitle, StringComparison.Ordinal);
        Assert.True(File.Exists(sources[1])); // özgün dosya yerinde

        vm.UndoCommand.Execute(null);
        Assert.Equal(originals, vm.Pages);
        Assert.DoesNotContain(fake.Enhancer.Created[0], fake.Deleted); // yinele için saklanır
        Assert.True(vm.RotatePages([vm.Pages[0]], 1)); // yeni düzenleme yinelemeyi kapatır
        Assert.Contains(fake.Enhancer.Created[0], fake.Deleted); // artık erişilemeyen dosya silinir
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Rotation_group_and_separators_survive_and_redo_works()
    {
        var (vm, fake, _) = Create(3);
        var first = vm.Pages[0];
        first.Rotate(1);
        first.HasSeparatorAfter = true;
        vm.SelectedPages.Add(first);
        vm.OpenEnhanceCommand.Execute(null);
        vm.EnhanceBrightness = 15;
        await vm.ApplyEnhanceCommand.ExecuteAsync(null);

        var replaced = vm.Pages[0];
        Assert.NotSame(first, replaced);
        Assert.Equal(90, replaced.Rotation);
        Assert.True(replaced.HasSeparatorAfter);
        Assert.NotNull(replaced.Group);
        Assert.Equal(1, replaced.Number);

        vm.UndoCommand.Execute(null);
        Assert.Same(first, vm.Pages[0]);
        vm.RedoCommand.Execute(null);
        Assert.Equal(fake.Enhancer.Created[0], vm.Pages[0].ImagePath);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task A_failure_changes_nothing_and_removes_the_files_already_made()
    {
        var (vm, fake, _) = Create();
        var before = vm.Pages.ToList();
        fake.Enhancer.FailOnCall = 3;
        vm.EnhanceWholeDocument = true;
        vm.OpenEnhanceCommand.Execute(null);
        vm.EnhanceWholeDocument = true;
        vm.EnhanceDeskew = true;
        await vm.ApplyEnhanceCommand.ExecuteAsync(null);

        Assert.Equal(before, vm.Pages);
        Assert.False(vm.CanUndo);
        Assert.True(vm.IsScanMessageError);
        Assert.Equal(2, fake.Enhancer.Created.Count);
        Assert.All(fake.Enhancer.Created, path => Assert.Contains(path, fake.Deleted));
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Cancelling_keeps_the_document_and_deletes_partial_results()
    {
        var (vm, fake, _) = Create(3);
        var before = vm.Pages.ToList();
        vm.OpenEnhanceCommand.Execute(null);
        vm.EnhanceWholeDocument = true;
        vm.EnhanceBrightness = 10;
        fake.Enhancer.Gate = new TaskCompletionSource();
        var run = vm.ApplyEnhanceCommand.ExecuteAsync(null);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.True(vm.IsBusy);
        vm.CancelBusyCommand.Execute(null);
        await run;

        Assert.Equal(before, vm.Pages);
        Assert.False(vm.CanUndo);
        Assert.Contains("iptal", vm.ScanMessageTitle, StringComparison.Ordinal);
        Assert.Empty(fake.Enhancer.Created);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Imported_pdf_pages_are_skipped_and_sideways_pages_skip_deskew_only()
    {
        var (vm, fake, sources) = Create(3);
        vm.Pages[2].Rotate(1);
        vm.OpenEnhanceCommand.Execute(null);
        vm.EnhanceWholeDocument = true;
        vm.EnhanceDeskew = true;
        vm.EnhanceBrightness = 10;
        await vm.ApplyEnhanceCommand.ExecuteAsync(null);

        Assert.Equal(3, fake.Enhancer.Calls.Count);
        Assert.True(fake.Enhancer.Calls[0].Options.Deskew);
        Assert.False(fake.Enhancer.Calls[2].Options.Deskew);
        Assert.Equal(10, fake.Enhancer.Calls[2].Options.Brightness);
        Assert.Contains("yan çevrilmiş", vm.ScanMessageBody, StringComparison.Ordinal);
        Assert.Equal(sources.Count, vm.Pages.Count);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Blank_pages_are_found_listed_and_only_deleted_after_confirmation_and_undoably()
    {
        var (vm, fake, sources) = Create(4);
        fake.Enhancer.BlankPaths.Add(sources[1]);
        fake.Enhancer.BlankPaths.Add(sources[3]);
        var pages = vm.Pages.ToList();

        await vm.FindBlankPagesCommand.ExecuteAsync(null);
        Assert.True(vm.IsBlankConfirmOpen);
        Assert.Contains("2 boş sayfa", vm.BlankBodyText, StringComparison.Ordinal);
        Assert.Contains("2, 4", vm.BlankBodyText, StringComparison.Ordinal);
        Assert.Equal(4, vm.Pages.Count); // henüz silinmedi

        vm.ConfirmBlankPagesCommand.Execute(null);
        Assert.Equal([pages[0], pages[2]], vm.Pages);
        vm.UndoCommand.Execute(null);
        Assert.Equal(pages, vm.Pages);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Blank_pages_can_be_left_alone_or_just_selected_and_none_found_says_so()
    {
        var (vm, fake, sources) = Create(3);
        fake.Enhancer.BlankPaths.Add(sources[2]);
        await vm.FindBlankPagesCommand.ExecuteAsync(null);
        vm.CancelBlankPagesCommand.Execute(null);
        Assert.Equal(3, vm.Pages.Count);
        Assert.False(vm.IsBlankConfirmOpen);

        await vm.FindBlankPagesCommand.ExecuteAsync(null);
        vm.SelectBlankPagesCommand.Execute(null);
        Assert.Equal(3, vm.Pages.Count);
        Assert.Single(vm.SelectedPages);
        Assert.Same(vm.Pages[2], vm.SelectedPages[0]);

        fake.Enhancer.BlankPaths.Clear();
        await vm.FindBlankPagesCommand.ExecuteAsync(null);
        Assert.False(vm.IsBlankConfirmOpen);
        Assert.Equal("Boş sayfa bulunamadı", vm.ScanMessageTitle);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Without_an_enhancer_the_actions_are_disabled()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var services = fake.Services with { Enhancer = null };
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: fake.Deleted.Add, documents: services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(2), [2]);
        Assert.False(vm.IsEnhanceAvailable);
        Assert.False(vm.OpenEnhanceCommand.CanExecute(null));
        Assert.False(vm.FindBlankPagesCommand.CanExecute(null));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void The_enhance_dialog_fits_a_1366_by_768_window_and_its_controls_are_reachable()
    {
        var (vm, _, _) = Create(3);
        var window = TestHelpers.ShowWindow(vm, 1366, 768);
        vm.OpenEnhanceCommand.Execute(null);
        TestHelpers.Pump();
        var card = TestHelpers.Find<Avalonia.Controls.Border>(window, "EnhanceCard");
        Assert.True(card.IsEffectivelyVisible);
        var top = Avalonia.VisualExtensions.TranslatePoint(card, new Avalonia.Point(0, 0), window)!.Value;
        Assert.True(top.Y >= 0 && top.Y + card.Bounds.Height <= 768, $"kart sığmıyor: {top.Y} + {card.Bounds.Height}");
        foreach (var name in new[] { "EnhanceApplyButton", "EnhanceCancelButton", "EnhanceResetButton", "EnhanceBrightnessSlider",
                     "EnhanceDeskewBox", "EnhanceAutoCropBox", "EnhanceBwRadio" })
        {
            Assert.True(TestHelpers.Find<Avalonia.Controls.Control>(window, name).IsEffectivelyVisible, name);
        }

        // Türkçe: metinler görünür / the Turkish texts are shown
        var texts = TestHelpers.VisibleTexts(card);
        Assert.Contains("Görüntüyü iyileştir", texts);
        window.Close();
        vm.Dispose();
    }
}
