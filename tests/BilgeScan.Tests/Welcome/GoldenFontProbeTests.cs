using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using BilgeScan.App.Views;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Welcome;

public class GoldenFontProbeTests
{
    [AvaloniaFact]
    public void Welcome_uses_embedded_Fraunces_bold_not_a_system_fallback()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish, ThemePreference.Light);
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings
        {
            HasCompletedOnboarding = true, DisplayName = "Ebubekir",
        }, showWelcome: true, clock: new FakeClock(10));
        var window = TestHelpers.ShowWindow(vm, 1672, 905);
        try
        {
            var view = TestHelpers.Find<WelcomeView>(window, "Welcome");
            var greeting = TestHelpers.Find<TextBlock>(view, "GreetingText");
            var face = new Typeface(greeting.FontFamily, FontStyle.Normal, FontWeight.Bold).GlyphTypeface;
            Assert.Contains("Fraunces", face.FamilyName, StringComparison.Ordinal);
            Assert.Equal(FontWeight.Bold, face.Weight);
        }
        finally
        {
            window.Close();
            vm.Dispose();
            TestHelpers.ResetGlobals();
        }
    }
}