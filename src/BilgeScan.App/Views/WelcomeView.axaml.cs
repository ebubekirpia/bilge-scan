using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using BilgeScan.App.ViewModels;

namespace BilgeScan.App.Views;

/// <summary>
/// Karşılama ekranı. Kod arkası yalnızca görünüm işlerini yapar: tasarımı pencere boyutuna ölçekler,
/// selamlamayı dakikada bir yeniler ve Belge Stüdyosu süsünün hareketlerini yönetir (WelcomeView.Motion.cs).
/// Welcome screen. Scales the design, refreshes the greeting, and drives the Document Studio art's motion.
/// </summary>
public sealed partial class WelcomeView : UserControl
{
    /// <summary>
    /// P009C-013: Golden Master içerik oranına (1672x905, en-boy ~1.8475) hizalandı; önceki 1440x900 (1.6)
    /// arka planı yatayda sıkıştırıyordu. Tasarımın mantıksal boyutu / logical design size, aligned to the
    /// Golden Master content aspect (1672x905, ~1.8475); the former 1440x900 (1.6) compressed the background
    /// horizontally.
    /// </summary>
    public const double DesignWidth = 1672;

    public const double DesignHeight = 905;

    /// <summary>
    /// P009C-013: yeni (daha geniş) tuval oranında 800×480'in doğal oranı ~0.4785'tir; 0.5 bunu YUKARI
    /// zorlayıp taşmaya yol açardı (P009B-007'deki aynı sorun, yeni oranla tekrar hesaplandı). 0.45 taşma
    /// olmadan doğal ölçeğin uygulanmasını sağlar.
    /// At the new (wider) canvas aspect, 800×480's natural ratio is ~0.4785; 0.5 would clamp it UP and
    /// overflow (the same issue as P009B-007, recomputed for the new aspect). 0.45 lets the natural ratio
    /// apply without overflow.
    /// </summary>
    public const double MinScale = 0.45;

    public const double MaxScale = 1.5;

    private readonly DispatcherTimer _greetingTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    public WelcomeView()
    {
        InitializeComponent();
        _greetingTimer.Tick += (_, _) => (DataContext as MainWindowViewModel)?.Welcome.RefreshGreeting();
        Surface.SizeChanged += (_, e) => ApplyScale(e.NewSize);
        InitMotion();
        if (MotionEnabled)
        {
            ScannerBeam.Classes.Add("deviceMotion");
        }
        Onboarding.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && Onboarding.IsVisible)
            {
                Dispatcher.UIThread.Post(() => OnboardingNameBox.Focus());
            }
        };
    }

    /// <summary>Geçerli ölçek (testler için) / current scale (for tests).</summary>
    public double CurrentScale => (Scaler.LayoutTransform as ScaleTransform)?.ScaleX ?? 1;

    /// <summary>s = min(G/1672, Y/905), sınırlı. / Scale factor, clamped.</summary>
    public static double ScaleFor(Size size) =>
        size.Width <= 0 || size.Height <= 0
            ? 1
            : Math.Clamp(Math.Min(size.Width / DesignWidth, size.Height / DesignHeight), MinScale, MaxScale);

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as MainWindowViewModel)?.Welcome.RefreshGreeting();
        _greetingTimer.Start();
        if (Onboarding.IsVisible)
        {
            Dispatcher.UIThread.Post(() => OnboardingNameBox.Focus());
        }

        OnMotionAttached();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _greetingTimer.Stop();
        OnMotionDetached();

        base.OnDetachedFromVisualTree(e);
    }

    private void ApplyScale(Size size)
    {
        var scale = ScaleFor(size);
        if (Math.Abs(scale - CurrentScale) > 0.0005 || Scaler.LayoutTransform is null)
        {
            Scaler.LayoutTransform = new ScaleTransform(scale, scale);
        }
    }

    /// <summary>Kayıtlı profil çipi: profili seçer (aynı profile yeniden basmak hızlı değişiklikleri sıfırlar).</summary>
    private void OnSavedProfileChip(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Avalonia.Controls.Button { DataContext: ViewModels.ProfileRowViewModel row }
            && DataContext is ViewModels.MainWindowViewModel vm)
        {
            vm.SelectProfileChipCommand.Execute(row);
        }
    }
}
