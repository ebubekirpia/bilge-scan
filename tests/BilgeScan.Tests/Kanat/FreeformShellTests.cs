using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using BilgeScan.App.Views.Kanat;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Kanat;

public sealed class FreeformShellTests
{
    [AvaloniaFact]
    public void Shell_has_no_chrome_and_a_live_close_button()
    {
        var window = new FreeformShellWindow();
        window.Show();
        try
        {
            TestHelpers.Pump();
            Assert.Equal(WindowDecorations.None, window.WindowDecorations);
            Assert.Equal(Brushes.Transparent, window.Background);
            Assert.Contains(WindowTransparencyLevel.Transparent, window.TransparencyLevelHint);
            Assert.IsType<Viewbox>(window.Content);
            var close = TestHelpers.Find<Button>(window, "ShellClose");
            Assert.True(close.IsEnabled);
            TestHelpers.Click(close);
            Assert.False(window.IsVisible);
        }
        finally { if (window.IsVisible) window.Close(); }
    }
}