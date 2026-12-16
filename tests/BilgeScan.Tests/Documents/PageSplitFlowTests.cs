using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Settings;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Naps2;
using BilgeScan.Infrastructure.Storage;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

public class PageSplitFlowTests
{
    [AvaloniaFact]
    public async Task Split_replaces_one_page_in_same_group_and_undo_redo_restore_order()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var fake = new FakeDocumentServices();
        var dir = FakeDocumentServices.NewDir();
        using var store = new SessionPageStore(Path.Combine(dir, "sessions"));
        var context = ImageContextFactory.CreateForCurrentPlatform()!;
        var enhancer = new Naps2ImageEnhancer(context, store);
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: SessionPageStore.TryDelete,
            documents: fake.Services with { Enhancer = enhancer, DeleteFile = SessionPageStore.TryDelete });
        using (vm)
        {
            fake.Importer.PageCounts["synthetic.png"] = 3;
            Assert.True(await vm.ImportPathsAsync([Path.Combine(dir, "synthetic.png")]));
            var original = vm.Pages.ToArray();
            var source = original[1];
            vm.ActivatePage(source, toggle: false, extend: false);
            source.HasSeparatorAfter = true;
            source.Rotation = 90;
            Assert.True(vm.OpenPageSplitCommand.CanExecute(null));
            vm.OpenPageSplitCommand.Execute(null);
            Assert.True(vm.IsPageSplitOpen);
            vm.SplitPercent = 40;
            await vm.ApplyPageSplitCommand.ExecuteAsync(null);
            Assert.False(vm.IsPageSplitOpen);
            Assert.Equal(4, vm.Pages.Count);
            Assert.Single(vm.Groups);
            Assert.Same(original[0], vm.Pages[0]);
            Assert.Same(original[2], vm.Pages[3]);
            var first = vm.Pages[1];
            var second = vm.Pages[2];
            Assert.False(first.HasSeparatorAfter);
            Assert.True(second.HasSeparatorAfter);
            Assert.Equal(90, first.Rotation);
            Assert.Equal(source.Dpi, first.Dpi);
            Assert.True(File.Exists(source.ImagePath));
            vm.UndoCommand.Execute(null);
            Assert.Equal(original, vm.Pages.ToArray());
            vm.RedoCommand.Execute(null);
            Assert.Same(first, vm.Pages[1]);
            Assert.Same(second, vm.Pages[2]);
        }
    }
}
