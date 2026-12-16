using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Workspace;

/// <summary>P007B: raf araçları — temizle (onaylı, geri alınabilir), son grubu seç, raf oranı.</summary>
public sealed class ShelfToolsTests
{
    [AvaloniaFact]
    public void Clear_asks_first_shows_the_page_count_and_can_be_undone()
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel();
        try
        {
            vm.LoadDemoPages(TestHelpers.CreateDemoPages(5), [5]);
            Assert.True(vm.ClearShelfCommand.CanExecute(null));
            vm.ClearShelfCommand.Execute(null);
            Assert.True(vm.IsClearConfirmOpen);
            Assert.Contains("5 sayfa", vm.ClearBodyText, StringComparison.Ordinal);
            Assert.Equal(5, vm.Pages.Count); // onaydan önce hiçbir şey silinmez

            vm.CancelClearCommand.Execute(null);
            Assert.False(vm.IsClearConfirmOpen);
            Assert.Equal(5, vm.Pages.Count);

            vm.ClearShelfCommand.Execute(null);
            vm.ConfirmClearCommand.Execute(null);
            Assert.Empty(vm.Pages);

            Assert.True(vm.UndoCommand.CanExecute(null));
            vm.UndoCommand.Execute(null);
            Assert.Equal(5, vm.Pages.Count);
        }
        finally
        {
            vm.Dispose();
        }
    }

    [AvaloniaFact]
    public void Select_last_group_selects_exactly_the_pages_of_the_last_scan()
    {
        TestHelpers.ResetGlobals();
        var (vm, _) = TestHelpers.CreateViewModel();
        try
        {
            vm.LoadDemoPages(TestHelpers.CreateDemoPages(9), [4, 3, 2]);
            vm.SelectLastGroupCommand.Execute(null);
            Assert.Equal(2, vm.SelectedPages.Count);
            Assert.All(vm.SelectedPages, p => Assert.Same(vm.Groups[^1], p.Group));
            Assert.Equal(vm.Pages[^2], vm.CurrentPage);
        }
        finally
        {
            vm.Dispose();
        }
    }

    [Fact]
    public void Default_shelf_ratio_is_sixty_percent_and_the_last_ratio_is_remembered_and_clamped()
    {
        Assert.Equal(0.6, AppSettings.Default.ThumbnailPanelRatio);
        Assert.Equal(0.8, (AppSettings.Default with { ThumbnailPanelRatio = 5 }).Normalize(PlatformKind.Windows).ThumbnailPanelRatio);
        Assert.Equal(0.25, (AppSettings.Default with { ThumbnailPanelRatio = 0.01 }).Normalize(PlatformKind.Windows).ThumbnailPanelRatio);
        Assert.Equal(0.6, (AppSettings.Default with { ThumbnailPanelRatio = double.NaN }).Normalize(PlatformKind.Windows).ThumbnailPanelRatio);
        var (vm, saved) = TestHelpers.CreateViewModel();
        vm.UpdateShelfRatio(0.7);
        Assert.Equal(0.7, saved[^1].ThumbnailPanelRatio, 3);
        vm.Dispose();
    }
}
