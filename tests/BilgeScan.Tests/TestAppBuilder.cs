using Avalonia;
using Avalonia.Headless;
using BilgeScan.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

// Localizer ve Application.Current süreç genelinde tekildir; testler sırayla çalışır.
// Localizer and Application.Current are process-wide singletons; tests run sequentially.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace BilgeScan.Tests;

/// <summary>
/// Görünmez (headless) Avalonia uygulaması. Gerçek Skia çizimi kullanılır; böylece ekran görüntüleri
/// gerçek uygulamanın tema ve yazı tipleriyle üretilir.
/// Headless Avalonia app using real Skia rendering, so screenshots use the real theme and fonts.
/// </summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App.App>()
            .UseSkia()
            .UseHarfBuzz()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
