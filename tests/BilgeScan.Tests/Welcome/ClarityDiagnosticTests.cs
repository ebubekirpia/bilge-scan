using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Welcome;

/// <summary>
/// P007B-R3 tanı ölçümü (varsayılan olarak atlanır; BILGESCAN_DIAG=1 ile çalışır): karşılama ekranı farklı pencere boyutu ve
/// DPI ölçeğinde çizilir; küçük yazı ve logo bölgelerinin keskinlik ölçütü (en koyu piksel / kenar bandı) kaydedilir.
/// Diagnostic measurement (skipped unless BILGESCAN_DIAG=1): welcome rendered at several window sizes and DPI scales.
/// </summary>
public class ClarityDiagnosticTests
{
    [AvaloniaTheory]
    [InlineData(1440, 900, 1.0)]
    [InlineData(1366, 768, 1.0)]
    [InlineData(1100, 700, 1.0)]
    [InlineData(1920, 1080, 1.0)]
    [InlineData(1440, 900, 1.25)]
    [InlineData(1366, 768, 1.5)]
    [InlineData(1100, 700, 2.0)]
    public void Measure_text_and_logo_sharpness(double w, double h, double dpi)
    {
        if (Environment.GetEnvironmentVariable("BILGESCAN_DIAG") != "1")
        {
            return;
        }

        TestHelpers.ResetGlobals(LanguagePreference.Turkish, ThemePreference.Light);
        var settings = new AppSettings { Language = LanguagePreference.Turkish, Theme = ThemePreference.Light, HasCompletedOnboarding = true, DisplayName = "Test" };
        var (vm, _) = TestHelpers.CreateViewModel(settings, showWelcome: true, clock: new FakeClock(10));
        var window = TestHelpers.ShowWindow(vm, w, h);
        var impl = window.PlatformImpl!;
        impl.GetType().GetMethod("SetRenderScaling", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.Invoke(impl, [dpi]);
        TestHelpers.Pump(); TestHelpers.Pump();
        var dir = Environment.GetEnvironmentVariable("BILGESCAN_SCREENSHOT_DIR") ?? Path.Combine(AppContext.BaseDirectory, "diag");
        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame()!;
        var tag = $"{w}x{h}@{dpi:0.00}";
        frame.Save(Path.Combine(dir, $"diag_{tag}.png"), PngBitmapEncoderOptions.Default);
        var lines = new List<string>();
        foreach (var name in new[] { "FooterVersion", "PiaLogo" })
        {
            var c = TestHelpers.Find<Control>(window, name);
            var tl = c.TranslatePoint(default, window)!.Value;
            var br = c.TranslatePoint(new Point(c.Bounds.Width, c.Bounds.Height), window)!.Value;
            var s = window.RenderScaling;
            var x0 = (int)Math.Floor(tl.X * s) - 2; var y0 = (int)Math.Floor(tl.Y * s) - 2;
            var x1 = (int)Math.Ceiling(br.X * s) + 2; var y1 = (int)Math.Ceiling(br.Y * s) + 2;
            lines.Add($"{tag} {name} rect={x0},{y0},{x1},{y1} scale={s}");
            using var ms = new MemoryStream(); frame.Save(ms, PngBitmapEncoderOptions.Default); ms.Position = 0;
            using var bmp = SkiaSharp.SKBitmap.Decode(ms);
            var vals = new List<int>();
            for (var y = Math.Max(0, y0); y < Math.Min(bmp.Height, y1); y++)
                for (var x = Math.Max(0, x0); x < Math.Min(bmp.Width, x1); x++)
                {
                    var p = bmp.GetPixel(x, y); vals.Add((p.Red + p.Green + p.Blue) / 3);
                }
            vals.Sort();
            if (vals.Count > 0)
            {
                var bg = vals[^1];
                var darkest = vals[0];
                var ink = vals.Count(v => v < bg - 0.85 * (bg - darkest));
                var mid = vals.Count(v => v >= bg - 0.85 * (bg - darkest) && v < bg - 0.1 * (bg - darkest));
                lines.Add($"   min={darkest} p1={vals[vals.Count / 100]} bg={bg} inkPx={ink} edgePx={mid} edgeRatio={(double)mid / Math.Max(1, ink + mid):0.00}");
            }
        }

        File.AppendAllLines(Path.Combine(dir, "diag.txt"), lines);
        window.Close(); vm.Dispose(); TestHelpers.ResetGlobals();
    }
}
