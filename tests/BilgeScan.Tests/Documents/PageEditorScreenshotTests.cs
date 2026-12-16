using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>Büyük odak düzenleyicinin görüntüleri (gerçek Skia çizimi, SİMÜLASYON iyileştirici).</summary>
public class PageEditorScreenshotTests
{
    [AvaloniaTheory]
    [InlineData("40_duzenleyici_tr_acik", 1440, 860, false)]
    [InlineData("41_duzenleyici_kirpma_tr_acik", 1440, 860, true)]
    [InlineData("42_duzenleyici_1100x700_tr_acik", 1100, 700, true)]
    public async Task Capture_editor(string name, double width, double height, bool crop)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, ThemePreference.Light);
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, deletePageFile: fake.Deleted.Add, documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(3), [3]);
        var window = TestHelpers.ShowWindow(vm, width, height);
        vm.OpenEditorCommand.Execute(vm.Pages[0]);
        if (crop)
        {
            vm.ToggleEditorCropCommand.Execute(null);
            vm.CompleteEditorCrop(new CropBox(0.12, 0.1, 0.85, 0.8));
        }

        vm.EditorContrast = 20;
        await Task.Delay(400);
        TestHelpers.Pump();
        TestHelpers.Pump();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        var dir = Environment.GetEnvironmentVariable("BILGESCAN_SCREENSHOT_DIR");
        dir = string.IsNullOrWhiteSpace(dir) ? Path.Combine(AppContext.BaseDirectory, "screenshots") : dir;
        Directory.CreateDirectory(dir);
        frame!.Save(Path.Combine(dir, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        window.Close();
        vm.Dispose();
    }
}
