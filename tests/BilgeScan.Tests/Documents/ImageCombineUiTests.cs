using Avalonia.Headless.XUnit;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

public class ImageCombineUiTests
{
    [AvaloniaFact]
    public async Task Preview_and_horizontal_save_keep_source_document()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(3), [3]);
        vm.SelectedPages.Clear();
        Assert.False(vm.OpenImageCombineCommand.CanExecute(null));
        vm.ActivatePage(vm.Pages[2], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[0], toggle: true, extend: false);
        Assert.True(vm.OpenImageCombineCommand.CanExecute(null));
        vm.OpenImageCombineCommand.Execute(null);
        Assert.True(vm.IsImageCombineOpen);
        Assert.Same(vm.Pages[0], vm.CombineFirst);
        Assert.Same(vm.Pages[2], vm.CombineSecond);
        vm.CombineSideBySide = true;
        var target = Path.Combine(FakeDocumentServices.NewDir(), "joined.png");
        fake.Dialogs.SaveAnswers.Enqueue(target);
        Assert.True(vm.SaveCombinedCommand.CanExecute("png"));
        await vm.SaveCombinedCommand.ExecuteAsync("png");
        var call = Assert.Single(fake.Exporter.CombineCalls);
        Assert.Equal(target, call.Path);
        Assert.True(call.Horizontal);
        Assert.Equal(3, vm.Pages.Count);
        Assert.True(vm.IsDocumentDirty);
        Assert.False(vm.IsImageCombineOpen);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Cancel_preview_keeps_pages_and_does_not_export()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(2), [2]);
        vm.SelectedPages.Clear();
        vm.ActivatePage(vm.Pages[0], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[1], toggle: true, extend: false);
        vm.OpenImageCombineCommand.Execute(null);
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.IsImageCombineOpen);
        Assert.Empty(fake.Exporter.CombineCalls);
        Assert.Equal(2, vm.Pages.Count);
        vm.Dispose();
    }
}
