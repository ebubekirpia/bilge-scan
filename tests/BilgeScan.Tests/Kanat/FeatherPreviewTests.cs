using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using BilgeScan.App.Views.Kanat;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Kanat;

public sealed class FeatherPreviewTests
{
    [AvaloniaFact]
    public void All_twelve_regions_receive_their_own_clicks_without_rectangular_overlap()
    {
        var window = new FreeformShellWindow(showFeathers: true);
        window.Show();
        try
        {
            TestHelpers.Pump();
            var canvas = (Canvas)((Viewbox)window.Content!).Child!;
            var buttons = canvas.Children.OfType<FeatherHitButton>().ToArray();
            Assert.Equal(12, buttons.Length);
            var points = new Point[] { new(285,306), new(275,401), new(282,492), new(310,580), new(300,680), new(390,745),
                new(1167,306), new(1167,402), new(1153,492), new(1138,580), new(1114,660), new(1100,748) };
            var clicked = new List<int>();
            for (var i = 0; i < buttons.Length; i++)
            {
                var id = i;
                buttons[i].Click += (_, _) => clicked.Add(id);
            }
            for (var i = 0; i < points.Length; i++)
            {
                var local = canvas.TranslatePoint(points[i], buttons[i])!.Value;
                Assert.True(buttons[i].HitTest(local), $"Label {i} outside polygon");
                var point = canvas.TranslatePoint(points[i], window)!.Value;
                window.MouseMove(point);
                TestHelpers.Pump();
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                TestHelpers.Pump();
                Assert.Equal(i + 1, clicked.Count);
                Assert.Equal(i, clicked[^1]);
            }
            var outside = new Point(buttons[0].Bounds.Width - 3, 3);
            Assert.False(buttons[0].HitTest(outside));
            var p = buttons[0].TranslatePoint(outside, window)!.Value;
            window.MouseMove(p);
            window.MouseDown(p, MouseButton.Left);
            window.MouseUp(p, MouseButton.Left);
            TestHelpers.Pump();
            Assert.Equal(12, clicked.Count);
            var dir = Environment.GetEnvironmentVariable("BILGESCAN_SCREENSHOT_DIR");
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(Path.Combine(dir, "Kanat-R2.png"), PngBitmapEncoderOptions.Default);
            }
        }
        finally { window.Close(); }
    }
}