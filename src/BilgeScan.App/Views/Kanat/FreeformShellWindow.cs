using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SkiaSharp;

namespace BilgeScan.App.Views.Kanat;

// P030J R1: only an isolated shell. The approved artwork is not redrawn.
// No registration, processing, installation, or update changes.
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The Window Closed event owns and disposes both artwork buffers.")]
internal sealed class FreeformShellWindow : Window
{
    internal const string ArtworkUri = "avares://BilgeScan/Assets/KanatFreeform/01-Kanat-Bos-Seffaf.png";
    internal const int ArtWidth = 1448;
    internal const int ArtHeight = 1086;
    private readonly Bitmap _art;
    private readonly SKBitmap _mask;
    private bool _opened;
    private bool _queued;
    private bool _closed;
    private (int Width, int Height) _regionSize;
    internal bool NativeShapeApplied { get; private set; }

    public FreeformShellWindow(bool showFeathers = false, IEnumerable<string>? files = null)
    {
        Title = "Bilge Kanat - Serbest Form";
        Width = 930;
        Height = Width * ArtHeight / ArtWidth;
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        using (var stream = AssetLoader.Open(new Uri(ArtworkUri)))
            _art = new Bitmap(stream);
        using (var stream = AssetLoader.Open(new Uri(ArtworkUri)))
            _mask = SKBitmap.Decode(stream) ?? throw new InvalidOperationException("Kanat mask unavailable");
        if (_mask.Width != ArtWidth || _mask.Height != ArtHeight)
            throw new InvalidOperationException("Kanat artwork dimensions changed");

        var canvas = new Canvas { Width = ArtWidth, Height = ArtHeight };
        canvas.Children.Add(new Image { Source = _art, Width = ArtWidth, Height = ArtHeight, Stretch = Stretch.Fill, IsHitTestVisible = false });
        if (files is not null) _ = new KanatOperations(this, canvas, files);
        else if (showFeathers) FeatherPreviewLayout.Add(canvas);
        var drag = new Border { Width = 460, Height = 67, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeAll) };
        Canvas.SetLeft(drag, 505); Canvas.SetTop(drag, 58);
        drag.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
                e.Handled = true;
            }
        };
        canvas.Children.Add(drag);
        var close = new Button
        {
            Name = "ShellClose", Content = "×", Width = 46, Height = 46, FontSize = 30,
            Foreground = new SolidColorBrush(Color.Parse("#654023")), Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(close, "Close");
        ToolTip.SetTip(close, "ESC");
        close.Click += (_, _) => Close();
        Canvas.SetLeft(close, 970); Canvas.SetTop(close, 73);
        canvas.Children.Add(close);
        Content = new Viewbox { Stretch = Stretch.Uniform, Child = canvas };

        Opened += (_, _) =>
        {
            _opened = true;
            if (Screens.ScreenFromWindow(this) is { } screen)
            {
                var maxWidth = Math.Min((screen.WorkingArea.Width / screen.Scaling) - 24,
                    ((screen.WorkingArea.Height / screen.Scaling) - 24) * ArtWidth / ArtHeight);
                if (maxWidth > 0)
                {
                    Width = Math.Min(930, maxWidth);
                    Height = Width * ArtHeight / ArtWidth;
                }
            }
            QueueShape();
        };
        SizeChanged += (_, _) => QueueShape();
        PositionChanged += (_, _) => QueueShape();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _art.Dispose();
            _mask.Dispose();
        };
    }

    private void QueueShape()
    {
        if (!_opened || _queued || _closed) return;
        _queued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _queued = false;
            if (_closed) return;
            var width = (int)Math.Round(ClientSize.Width * RenderScaling);
            var height = (int)Math.Round(ClientSize.Height * RenderScaling);
            if (width <= 0 || height <= 0) return;
            if (OperatingSystem.IsWindows() && TryGetPlatformHandle() is { HandleDescriptor: "HWND" } handle && _regionSize != (width, height))
            {
                NativeShapeApplied = KanatNativeRegion.Apply(handle.Handle, _mask, width, height);
                if (NativeShapeApplied) _regionSize = (width, height);
            }
            var log = Environment.GetEnvironmentVariable("BILGESCAN_KANAT_SHELL_LOG");
            if (!string.IsNullOrWhiteSpace(log))
            {
                try { File.WriteAllText(log, $"Transparency={ActualTransparencyLevel}; NativeShape={NativeShapeApplied}; Client={width}x{height}; DPI={RenderScaling:F2}"); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }, DispatcherPriority.Loaded);
    }
}