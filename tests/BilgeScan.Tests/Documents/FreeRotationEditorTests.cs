using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

public class FreeRotationEditorTests
{
    [AvaloniaFact]
    public async Task Free_angle_is_previewed_undoable_and_applied_in_one_document_step()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        using (vm)
        {
            vm.LoadDemoPages(TestHelpers.CreateDemoPages(1), [1]);
            var original=vm.Pages[0];
            vm.OpenEditorCommand.Execute(original);
            vm.EditorFreeAngle=12.3;
            vm.CommitEditorHistoryCommand.Execute(null);
            Assert.False(vm.IsEditorDeskewEnabled);
            Assert.False(vm.CanApplyEditorPreview);
            vm.EditorUndoCommand.Execute(null);
            Assert.Equal(0,vm.EditorFreeAngle);
            vm.EditorRedoCommand.Execute(null);
            Assert.Equal(12.3,vm.EditorFreeAngle,4);
            for(int i=0;i<300 && !vm.CanApplyEditorPreview;i++)
            {
                await Task.Delay(10);
                TestHelpers.Pump();
            }
            Assert.True(vm.CanApplyEditorPreview);
            Assert.Contains(fake.Enhancer.Calls,c=>Math.Abs(c.Options.RotationDegrees-12.3)<.0001);
            await vm.ApplyEditorCommand.ExecuteAsync(null);
            Assert.False(vm.IsEditorOpen);
            Assert.NotSame(original,vm.Pages[0]);
            Assert.Equal(1,vm.UndoDepth);
            vm.UndoCommand.Execute(null);
            Assert.Same(original,vm.Pages[0]);
        }
    }
}
