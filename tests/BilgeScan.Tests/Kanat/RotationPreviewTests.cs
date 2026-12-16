using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using BilgeScan.App.Services;
using BilgeScan.App.Views.Kanat;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Kanat;

public class RotationPreviewTests
{
    private static async Task WaitFor(Func<bool> ready)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!ready() && DateTime.UtcNow < until)
        {
            await Task.Delay(30);
            TestHelpers.Pump();
        }
        Assert.True(ready());
    }

    [AvaloniaFact]
    public async Task Dialog_previews_multiple_pdf_pages_and_confirms_angle_without_writing_output()
    {
        TestHelpers.ResetGlobals();
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-rotation-preview-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var owner = new Window();
        try
        {
            var demo = TestHelpers.CreateDemoPages(2);
            var a = Path.Combine(dir,"a.png");
            var b = Path.Combine(dir,"b.png");
            File.Copy(demo[0],a); File.Copy(demo[1],b);
            var pdf = Assert.Single(await QuickOperationRunner.RunAsync(QuickOperation.MergePdf, [a,b], false, TestContext.Current.CancellationToken));
            var original = File.ReadAllBytes(pdf);
            var files = Directory.GetFiles(dir).Length;
            owner.Show();
            await using var source = new RotationPreviewSource([pdf]);
            var dialog = new RotationPreviewWindow(source, QuickOperation.RotateRight, 1);
            var result = dialog.ShowDialog<QuickOperation?>(owner);
            var save = TestHelpers.Find<Button>(dialog,"RotationSave");
            await WaitFor(() => save.IsEnabled);
            Assert.Contains("1", TestHelpers.Find<TextBlock>(dialog,"RotationPosition").Text, StringComparison.Ordinal);
            TestHelpers.Click(TestHelpers.Find<Button>(dialog,"RotationNext"));
            await WaitFor(() => save.IsEnabled && TestHelpers.Find<TextBlock>(dialog,"RotationPosition").Text!.EndsWith('2'));
            TestHelpers.Click(TestHelpers.Find<Button>(dialog,"RotationPrevious"));
            await WaitFor(() => save.IsEnabled && TestHelpers.Find<TextBlock>(dialog,"RotationPosition").Text!.EndsWith('1'));
            TestHelpers.Click(TestHelpers.Find<Button>(dialog,"RotationLeft"));
            Assert.False(save.IsEnabled); // zero must not write a duplicate file
            TestHelpers.Click(TestHelpers.Find<Button>(dialog,"RotationRight"));
            TestHelpers.Click(TestHelpers.Find<Button>(dialog,"RotationRight"));
            Assert.True(save.IsEnabled);
            Assert.Equal(files, Directory.GetFiles(dir).Length);
            TestHelpers.Click(save);
            Assert.Equal(QuickOperation.Rotate180, await result);
            Assert.Equal(files, Directory.GetFiles(dir).Length);
            Assert.Equal(original,File.ReadAllBytes(pdf));
            var output = Assert.Single(await QuickOperationRunner.RunAsync(QuickOperation.Rotate180, [pdf], false, TestContext.Current.CancellationToken));
            Assert.NotEqual(pdf,output);
            Assert.Equal(original,File.ReadAllBytes(pdf));
        }
        finally { owner.Close(); Directory.Delete(dir,true); }
    }

    [AvaloniaFact]
    public async Task Cancelling_image_preview_keeps_original_and_removes_scratch()
    {
        TestHelpers.ResetGlobals();
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-preview-cancel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir,"a.png");
        File.Copy(TestHelpers.CreateDemoPages(1)[0],path);
        var before = File.ReadAllBytes(path);
        var owner = new Window();
        string? thumbnail = null;
        try
        {
            owner.Show();
            await using (var source = new RotationPreviewSource([path]))
            {
                var dialog = new RotationPreviewWindow(source, QuickOperation.RotateLeft, 1);
                var result = dialog.ShowDialog<QuickOperation?>(owner);
                await WaitFor(() => TestHelpers.Find<Button>(dialog,"RotationSave").IsEnabled);
                thumbnail = (await source.GetAsync(0, TestContext.Current.CancellationToken))!.Thumbnail;
                Assert.True(File.Exists(thumbnail));
                TestHelpers.Click(TestHelpers.Find<Button>(dialog,"RotationCancel"));
                Assert.Null(await result);
            }
            Assert.False(File.Exists(thumbnail));
            Assert.Single(Directory.GetFiles(dir));
            Assert.Equal(before,File.ReadAllBytes(path));
        }
        finally { owner.Close(); Directory.Delete(dir,true); }
    }
}
