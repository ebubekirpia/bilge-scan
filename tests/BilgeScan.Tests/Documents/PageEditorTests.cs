using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia;
using Avalonia.VisualTree;
using BilgeScan.App.ViewModels;
using BilgeScan.App.Views;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>P007B büyük odak düzenleyici (SİMÜLASYON iyileştirici ile): açma, önizleme, geri al/yinele, uygula, vazgeç.</summary>
public class PageEditorTests
{
    private static (MainWindowViewModel Vm, FakeDocumentServices Fake, IReadOnlyList<string> Sources) Create(int pages = 3)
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
    public void Opening_the_editor_blocks_other_commands_and_escape_cancels_without_changing_anything()
    {
        var (vm, _, _) = Create();
        var original = vm.Pages[1];
        vm.OpenEditorCommand.Execute(original);
        Assert.True(vm.IsEditorOpen);
        Assert.True(vm.IsAnyDialogOpen);
        Assert.Same(original, vm.EditorPage);
        Assert.NotNull(vm.EditorPreview);
        Assert.Contains("2", vm.EditorTitle, StringComparison.Ordinal);

        vm.EditorBrightness = 30;
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.IsEditorOpen);
        Assert.Null(vm.EditorPage);
        Assert.Same(original, vm.Pages[1]);
        Assert.False(vm.CanUndo);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Undo_and_redo_inside_the_editor_walk_through_the_edit_steps()
    {
        var (vm, _, _) = Create();
        vm.OpenEditorCommand.Execute(vm.Pages[0]);
        Assert.False(vm.CanEditorUndo);

        vm.SetEditorModeCommand.Execute(EnhanceColorMode.Grayscale);
        vm.EditorRotateRightCommand.Execute(null);
        vm.EditorContrast = 25;
        vm.CommitEditorHistoryCommand.Execute(null);
        Assert.True(vm.CanEditorUndo);

        vm.EditorUndoCommand.Execute(null); // kontrast geri
        Assert.Equal(0, vm.EditorContrast);
        Assert.Equal(1, vm.EditorTurns);
        vm.EditorUndoCommand.Execute(null); // dönüş geri
        Assert.Equal(0, vm.EditorTurns);
        Assert.Equal(EnhanceColorMode.Grayscale, vm.EditorMode);
        vm.EditorRedoCommand.Execute(null);
        Assert.Equal(1, vm.EditorTurns);
        Assert.True(vm.CanEditorRedo);

        vm.ResetEditorCommand.Execute(null);
        Assert.Equal(EnhanceColorMode.Keep, vm.EditorMode);
        Assert.Equal(0, vm.EditorTurns);
        await Task.Delay(50);
        vm.CancelEditorCommand.Execute(null);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Apply_runs_the_engine_once_with_the_crop_box_and_is_one_undo_step()
    {
        var (vm, fake, sources) = Create();
        var originals = vm.Pages.ToList();
        vm.OpenEditorCommand.Execute(originals[1]);
        vm.EditorContrast = 20;
        vm.CommitEditorHistoryCommand.Execute(null);
        vm.ToggleEditorCropCommand.Execute(null);
        vm.CompleteEditorCrop(new CropBox(0.1, 0.1, 0.9, 0.8));
        vm.EditorRotateRightCommand.Execute(null);
        await vm.ApplyEditorCommand.ExecuteAsync(null);

        var call = Assert.Single(fake.Enhancer.Calls, c => c.Options.Box is not null);
        Assert.Equal(sources[1], call.Path);
        Assert.Equal(20, call.Options.Contrast);
        Assert.Equal(new CropBox(0.1, 0.1, 0.9, 0.8), call.Options.Box);
        Assert.False(vm.IsEditorOpen);
        Assert.Equal(3, vm.Pages.Count);
        Assert.NotSame(originals[1], vm.Pages[1]);
        Assert.Equal(90, vm.Pages[1].Rotation);
        Assert.True(File.Exists(sources[1])); // özgün korunur

        vm.UndoCommand.Execute(null);
        Assert.Same(originals[1], vm.Pages[1]);
        Assert.Equal(0, vm.Pages[1].Rotation);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Background_cleanup_is_explicit_undoable_and_preserves_the_original()
    {
        var (vm, fake, sources) = Create();
        var page = vm.Pages[0];
        vm.OpenEditorCommand.Execute(page);
        Assert.False(vm.EditorBackgroundCleanup);
        vm.EditorBackgroundCleanup = true;
        vm.EditorUndoCommand.Execute(null);
        Assert.False(vm.EditorBackgroundCleanup);
        vm.EditorRedoCommand.Execute(null);
        Assert.True(vm.EditorBackgroundCleanup);
        await vm.ApplyEditorCommand.ExecuteAsync(null);
        Assert.Contains(fake.Enhancer.Calls, c => c.Options.BackgroundCleanup);
        Assert.NotSame(page, vm.Pages[0]);
        Assert.Equal(sources[0], vm.Pages[0].OriginalImagePath);
        Assert.True(File.Exists(sources[0]));
        vm.UndoCommand.Execute(null);
        Assert.Same(page, vm.Pages[0]);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Document_detection_allows_manual_corners_and_undoable_application()
    {
        var (vm, fake, sources) = Create();
        var page = vm.Pages[0];
        vm.OpenEditorCommand.Execute(page);
        await vm.DetectEditorDocumentCommand.ExecuteAsync(null);
        Assert.True(vm.IsEditingDocumentCorners);
        Assert.True(vm.EditorDocumentQuad!.IsValid);
        var quad = new DocumentQuad(new(.1, .1), new(.8, .15), new(.9, .9), new(.08, .85));
        vm.EditorDocumentQuad = quad;
        vm.CommitEditorHistoryCommand.Execute(null);
        Assert.False(vm.CanApplyEditorPreview);
        await vm.ToggleDocumentPreviewCommand.ExecuteAsync(null);
        Assert.False(vm.IsEditingDocumentCorners);
        Assert.True(vm.CanApplyEditorPreview);
        await vm.ApplyEditorCommand.ExecuteAsync(null);
        Assert.Contains(fake.Enhancer.Calls, c => c.Options.Perspective == quad);
        Assert.Equal(sources[0], vm.Pages[0].OriginalImagePath);
        vm.UndoCommand.Execute(null);
        Assert.Same(page, vm.Pages[0]);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Single_page_editor_command_opens_current_page_without_double_click()
    {
        var (vm, _, _) = Create();
        Assert.True(vm.OpenSinglePageEditorCommand.CanExecute(null));
        vm.OpenSinglePageEditorCommand.Execute(null);
        Assert.True(vm.IsEditorOpen);
        Assert.Same(vm.CurrentPage, vm.EditorPage);
        vm.CancelEditorCommand.Execute(null);
        vm.SelectAllCommand.Execute(null);
        Assert.False(vm.OpenSinglePageEditorCommand.CanExecute(null));
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Rotation_only_applies_without_producing_a_new_file()
    {
        var (vm, fake, _) = Create();
        var page = vm.Pages[0];
        vm.OpenEditorCommand.Execute(page);
        vm.EditorRotateLeftCommand.Execute(null);
        await vm.ApplyEditorCommand.ExecuteAsync(null);
        Assert.Same(page, vm.Pages[0]);
        Assert.Equal(270, page.Rotation);
        Assert.Empty(fake.Enhancer.Created);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Deskew_is_unavailable_on_sideways_pages_and_changing_the_frame_clears_the_crop_box()
    {
        var (vm, _, _) = Create();
        vm.OpenEditorCommand.Execute(vm.Pages[0]);
        Assert.True(vm.IsEditorDeskewEnabled);
        vm.EditorDeskew = true;
        vm.CompleteEditorCrop(new CropBox(0.2, 0.2, 0.8, 0.8));
        Assert.True(vm.HasEditorCrop);
        vm.EditorAutoCrop = true; // kadraj değişti
        Assert.False(vm.HasEditorCrop);

        vm.EditorRotateRightCommand.Execute(null);
        Assert.False(vm.IsEditorDeskewEnabled);
        Assert.False(vm.EditorDeskew);
        vm.CancelEditorCommand.Execute(null);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Compare_shows_the_original_and_double_clicking_a_thumbnail_opens_the_editor()
    {
        var (vm, _, _) = Create();
        var window = TestHelpers.ShowWindow(vm);
        var cell = TestHelpers.Find<ItemsControl>(window, "ShelfList").GetVisualDescendants().OfType<Button>()
            .First(b => b.Classes.Contains("thumbCell"));
        var center = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        TestHelpers.Pump();
        Assert.True(vm.IsEditorOpen);
        var editor = window.GetVisualDescendants().OfType<PageEditorView>().Single();
        Assert.True(editor.IsEffectivelyVisible);

        Assert.True(editor.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "EditorRotateRightButton").IsEffectivelyEnabled);
        Assert.True(editor.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "EditorRotateLeftButton").IsEffectivelyEnabled);
        var original = vm.EditorPreview;
        vm.EditorShowOriginal = true;
        Assert.Same(original, vm.EditorPreview); // henüz düzenleme yok: aynı görüntü
        vm.EditorShowOriginal = false;
        window.Close();
        vm.Dispose();
    }
}
