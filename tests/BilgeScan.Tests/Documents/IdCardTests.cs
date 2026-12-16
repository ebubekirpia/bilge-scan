using Avalonia.Headless.XUnit;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

public class IdCardTests
{
    [AvaloniaFact]
    public async Task Exactly_two_selected_pages_export_in_document_order_without_modifying_document()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(documents: fake.Services);
        var sources = TestHelpers.CreateDemoPages(3);
        vm.LoadDemoPages(sources, [3]);
        var originals = vm.Pages.ToList();
        vm.SelectedPages.Clear();
        Assert.False(vm.SaveIdCardPdfCommand.CanExecute(null));
        vm.ActivatePage(vm.Pages[2], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[0], toggle: true, extend: false);
        Assert.True(vm.SaveIdCardPdfCommand.CanExecute(null));
        var target = Path.Combine(FakeDocumentServices.NewDir(), "card.pdf");
        fake.Dialogs.SaveAnswers.Enqueue(target);
        var dirty = vm.IsDocumentDirty;
        await vm.SaveIdCardPdfCommand.ExecuteAsync(null);
        var call = Assert.Single(fake.Exporter.IdCardCalls);
        Assert.Equal(target, call.Path);
        Assert.Equal(new[] { sources[0], sources[2] }, call.Pages.Select(p => p.ImagePath));
        Assert.Equal(originals, vm.Pages);
        Assert.Equal(dirty, vm.IsDocumentDirty);
        Assert.Empty(fake.Exporter.PdfCalls);
        Assert.False(vm.CanUndo);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Cancelling_save_does_not_export_or_change_document()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(2), [2]);
        vm.SelectedPages.Clear();
        vm.ActivatePage(vm.Pages[0], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[1], toggle: true, extend: false);
        fake.Dialogs.SaveAnswers.Enqueue(null);
        await vm.SaveIdCardPdfCommand.ExecuteAsync(null);
        Assert.Empty(fake.Exporter.IdCardCalls);
        Assert.Equal(2, vm.Pages.Count);
        vm.Dispose();
    }
}
