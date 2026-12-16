using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using BilgeScan.App.Views.Kanat;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;
using System.Security.Cryptography;

namespace BilgeScan.Tests.Kanat;

public sealed class KanatOperationsTests
{
    [AvaloniaTheory]
    [InlineData(ThemePreference.Light)]
    [InlineData(ThemePreference.Dark)]
    public void All_operations_follow_selection_and_keep_the_approved_shell(ThemePreference theme)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, theme);
        var window = new FreeformShellWindow(files: TestHelpers.CreateDemoPages(2));
        window.Show();
        try
        {
            TestHelpers.Pump();
            var buttons = window.GetVisualDescendants().OfType<FeatherHitButton>().ToArray();
            Assert.Equal(12, buttons.Length);
            Assert.Equal(11, buttons.Count(b => b.IsEnabled));
            Assert.True(TestHelpers.Find<Button>(window, "KanatCombinePdf").IsEnabled);
            var list = TestHelpers.Find<ListBox>(window, "KanatFiles");
            Assert.Equal(2, list.Items.Count);
            list.SelectedIndex = 0;
            TestHelpers.Click(TestHelpers.Find<Button>(window, "KanatDown"));
            Assert.Equal(1, list.SelectedIndex);
            TestHelpers.Click(TestHelpers.Find<Button>(window, "KanatRemove"));
            Assert.Single(list.Items);
            Assert.False(TestHelpers.Find<Button>(window, "KanatCombinePdf").IsEnabled);
            Assert.Equal(9, buttons.Count(b => b.IsEnabled));
            var dir = Environment.GetEnvironmentVariable("BILGESCAN_SCREENSHOT_DIR");
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(Path.Combine(dir, "Kanat-R3-" + theme + ".png"), PngBitmapEncoderOptions.Default);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Pdf_feather_creates_real_pdf_without_changing_the_source()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bilge-kanat-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var source = Path.Combine(dir, "input.png");
        File.Copy(TestHelpers.CreateDemoPages(1)[0], source);
        var before = SHA256.HashData(File.ReadAllBytes(source));
        var window = new FreeformShellWindow(files: [source]);
        window.Show();
        try
        {
            TestHelpers.Pump();
            var pdf = TestHelpers.Find<FeatherHitButton>(window, "Feather1");
            var output = TestHelpers.Find<Button>(window, "KanatOutput");
            Assert.False(output.IsEnabled);
            TestHelpers.Click(pdf);
            var until = DateTime.UtcNow.AddSeconds(15);
            while (!output.IsEnabled && DateTime.UtcNow < until)
            {
                await Task.Delay(50);
                TestHelpers.Pump();
            }
            Assert.True(output.IsEnabled, TestHelpers.Find<TextBlock>(window, "KanatStatus").Text);
            var result = Assert.Single(Directory.GetFiles(dir, "*.pdf"));
            Assert.StartsWith("%PDF-", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(result).AsSpan(0, 5)), StringComparison.Ordinal);
            Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(source)));
        }
        finally { window.Close(); Directory.Delete(dir, true); }
    }
}