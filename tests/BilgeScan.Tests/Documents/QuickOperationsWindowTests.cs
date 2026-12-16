using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using BilgeScan.App.Views;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

public sealed class QuickOperationsWindowTests
{
    [AvaloniaTheory]
    [InlineData(ThemePreference.Light)]
    [InlineData(ThemePreference.Dark)]
    public void Independent_panel_shows_actions_for_the_selected_files(ThemePreference theme)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, theme);
        var paths = TestHelpers.CreateDemoPages(2);
        var window = new QuickOperationsWindow(paths);
        window.Show();
        TestHelpers.Pump();
        try
        {
            var buttons = window.GetVisualDescendants().OfType<Button>().ToList();
            var editor = buttons.Single(b => b.Classes.Contains("quickPrimary"));
            var scroll = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Content is StackPanel);
            Assert.DoesNotContain(editor, scroll.GetVisualDescendants());
            Assert.True(editor.IsEnabled);
            Assert.True(editor.Bounds.Width > 0);
            Assert.True(buttons.Single(b => Equals(b.Content, "Sola döndür")).IsEnabled);
            Assert.True(buttons.Single(b => Equals(b.Content, "Sağa döndür")).IsEnabled);
            Assert.True(buttons.Single(b => Equals(b.Content, "Tek PDF yap")).IsEnabled);
            Assert.False(buttons.Single(b => Equals(b.Content, "PDF sayfalarını ayır")).IsEnabled);
            Assert.True(buttons.Single(b => Equals(b.Content, "Resimleri birleştir (PNG)")).IsEnabled);
        }
        finally { window.Close(); }
    }
}
