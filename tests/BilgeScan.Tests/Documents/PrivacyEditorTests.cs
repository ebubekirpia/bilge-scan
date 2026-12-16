using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using BilgeScan.App.Controls;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

public sealed class PrivacyEditorTests
{
    private static (MainWindowViewModel Vm, FakeDocumentServices Fake) Create()
    {
        TestHelpers.ResetGlobals();
        var fake=new FakeDocumentServices();
        var (vm,_)=TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding=true },
            showWelcome:false,deletePageFile:fake.Deleted.Add,documents:fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(1),[1]);
        vm.OpenEditorCommand.Execute(vm.Pages[0]);
        return (vm,fake);
    }

    private static async Task Preview(MainWindowViewModel vm)
    {
        var deadline=DateTime.UtcNow.AddSeconds(5);
        while(vm.IsEditorRendering && DateTime.UtcNow<deadline)
        {
            await Task.Delay(30);
            TestHelpers.Pump();
        }
        Assert.False(vm.IsEditorRendering);
    }

    [AvaloniaFact]
    public async Task Drag_privacy_regions_then_undo_redo_and_apply()
    {
        var (vm,fake)=Create();
        var original=vm.Pages[0];
        var window=TestHelpers.ShowWindow(vm);
        try
        {
            TestHelpers.Click(TestHelpers.Find<Button>(window,"PrivacyMask"));
            TestHelpers.Pump();
            Assert.True(vm.IsEditorPrivacyOverlayVisible);
            var overlay=TestHelpers.Find<PrivacyOverlay>(window,"EditorPrivacy");
            Assert.True(overlay.IsEffectivelyVisible);
            var a=overlay.TranslatePoint(new Point(overlay.Bounds.Width*.2,overlay.Bounds.Height*.25),window)!.Value;
            var b=overlay.TranslatePoint(new Point(overlay.Bounds.Width*.6,overlay.Bounds.Height*.5),window)!.Value;
            window.MouseDown(a,MouseButton.Left);
            window.MouseMove(b);
            window.MouseUp(b,MouseButton.Left);
            TestHelpers.Pump();
            var region=Assert.Single(vm.EditorPrivacyRegions);
            Assert.Equal(PrivacyMode.Mask,region.Mode);
            Assert.InRange(region.Left,.19,.21);
            Assert.InRange(region.Bottom,.49,.51);
            Assert.False(vm.CanApplyEditorPreview);
            await Preview(vm);
            Assert.True(vm.CanApplyEditorPreview);
            Assert.True(overlay.IsEffectivelyVisible);
            vm.EditorUndoCommand.Execute(null);
            Assert.Empty(vm.EditorPrivacyRegions);
            await Preview(vm);
            vm.EditorRedoCommand.Execute(null);
            Assert.Single(vm.EditorPrivacyRegions);
            await Preview(vm);
            vm.StartEditorPrivacyCommand.Execute(PrivacyMode.Pixelate);
            vm.CompleteEditorPrivacy(new CropBox(.65,.65,.85,.85));
            await Preview(vm);
            Assert.Equal(2,vm.EditorPrivacyRegions.Count);
            Assert.True(vm.CanApplyEditorPreview);
            vm.EditorShowOriginal=true;
            Assert.False(vm.CanApplyEditorPreview);
            vm.EditorShowOriginal=false;
            await vm.ApplyEditorCommand.ExecuteAsync(null);
            Assert.False(vm.IsEditorOpen);
            Assert.NotSame(original,vm.Pages[0]);
            Assert.Null(vm.Pages[0].VectorPdfPath);
            Assert.Contains(fake.Enhancer.Calls,c=>c.Options.Privacy?.Count==2);
            vm.UndoCommand.Execute(null);
            Assert.Same(original,vm.Pages[0]);
        }
        finally {window.Close();vm.Dispose();}
    }

    [AvaloniaFact]
    public async Task Other_edits_must_be_applied_first_and_cancel_keeps_source()
    {
        var (vm,_)=Create();
        var original=vm.Pages[0];
        try
        {
            vm.EditorBrightness=20;
            await Preview(vm);
            vm.StartEditorPrivacyCommand.Execute(PrivacyMode.Mask);
            Assert.False(vm.IsEditorPrivacySession);
            Assert.NotNull(vm.EditorPrivacyMessage);
            vm.ResetEditorCommand.Execute(null);
            await Preview(vm);
            vm.StartEditorPrivacyCommand.Execute(PrivacyMode.Blur);
            vm.CompleteEditorPrivacy(new CropBox(.1,.1,.3,.3));
            await Preview(vm);
            Assert.Single(vm.EditorPrivacyRegions);
            vm.CancelEditorCommand.Execute(null);
            Assert.Same(original,vm.Pages[0]);
            Assert.False(vm.CanUndo);
        }
        finally{vm.Dispose();}
    }
}