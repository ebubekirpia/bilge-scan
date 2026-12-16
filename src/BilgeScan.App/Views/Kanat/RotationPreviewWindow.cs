using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.App.Views.Kanat;

/// <summary>Small confirmation surface; no document is written until the user confirms.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "Closed owns and disposes the cancellation source and preview bitmap.")]
internal sealed class RotationPreviewWindow : Window
{
    private readonly RotationPreviewSource _source;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly LayoutTransformControl _rotation;
    private readonly TextBlock _position = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _angleText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _prev;
    private readonly Button _next;
    private readonly Button _left;
    private readonly Button _right;
    private readonly Button _save;
    private Bitmap? _bitmap;
    private int _index = -1;
    private int _angle;
    private bool _busy;
    private bool _failed;
    private bool _closing;
    private int _lastIndex = -1;
    private static string L(string key) => Localizer.Instance["Quick_" + key];

    internal RotationPreviewWindow(RotationPreviewSource source, QuickOperation initial, int files)
    {
        _source = source;
        _angle = initial == QuickOperation.RotateLeft ? 270 : 90;
        Title = L("RotatePreview");
        Width = 440; Height = 510; MinWidth = 360; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        _rotation = new LayoutTransformControl { Child = _image, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center };
        var preview = new Border { Background = Brushes.White, Padding = new Thickness(8),
            CornerRadius = new CornerRadius(8), ClipToBounds = true,
            Child = new Viewbox { Stretch = Stretch.Uniform, Child = _rotation } };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto,Auto"), Margin = new Thickness(16), RowSpacing = 10 };
        layout.Children.Add(new TextBlock { Text = Localizer.Instance.Format("Quick_RotateAllHint", files), TextWrapping = TextWrapping.Wrap });
        Grid.SetRow(preview, 1); layout.Children.Add(preview);
        _prev = Make("RotationPrevious", "‹", async () => await LoadAsync(_index - 1));
        _next = Make("RotationNext", "›", async () => await LoadAsync(_index + 1));
        var navigation = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
        navigation.Children.Add(_prev);
        _position.Name = "RotationPosition"; Grid.SetColumn(_position, 1); navigation.Children.Add(_position);
        Grid.SetColumn(_next, 2); navigation.Children.Add(_next);
        Grid.SetRow(navigation, 2); layout.Children.Add(navigation);
        _left = Make("RotationLeft", L("Left"), () => Change(-90));
        _right = Make("RotationRight", L("Right"), () => Change(90));
        var turns = new WrapPanel { ItemSpacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        turns.Children.Add(_left); turns.Children.Add(_angleText); turns.Children.Add(_right);
        Grid.SetRow(turns, 3); layout.Children.Add(turns);
        _save = Make("RotationSave", L("RotateSave"), () =>
        {
            if (_busy || _failed || _index < 0 || _angle == 0) return;
            Close(_angle switch { 90 => QuickOperation.RotateRight, 180 => QuickOperation.Rotate180, _ => QuickOperation.RotateLeft });
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Make("RotationCancel", L("Cancel"), () => Close()));
        buttons.Children.Add(_save);
        Grid.SetRow(buttons, 4); layout.Children.Add(buttons);
        Content = layout;
        Opened += async (_, _) => await LoadAsync(0);
        Closing += (_, e) =>
        {
            if (_busy) { e.Cancel = true; _closing = true; _lifetime.Cancel(); }
        };
        Closed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            _image.Source = null;
            _bitmap?.Dispose();
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Refresh();
    }

    private static Button Make(string name, string label, Action action)
    {
        var button = new Button { Name = name, Content = label, MinHeight = 34, Padding = new Thickness(10, 6) };
        button.Click += (_, _) => action();
        return button;
    }

    private void Change(int delta)
    {
        _angle = (_angle + delta + 360) % 360;
        Refresh();
    }

    private void Refresh()
    {
        _rotation.LayoutTransform = new RotateTransform(_angle);
        _angleText.Text = $"{_angle}°";
        var ready = !_busy && !_failed && _index >= 0;
        _prev.IsEnabled = ready && _index > 0;
        _next.IsEnabled = ready && (_lastIndex < 0 || _index < _lastIndex);
        _left.IsEnabled = _right.IsEnabled = ready;
        _save.IsEnabled = ready && _angle != 0;
    }

    private async Task LoadAsync(int index)
    {
        if (_busy || index < 0) return;
        _busy = true; Refresh();
        try
        {
            var page = await _source.GetAsync(index, _lifetime.Token);
            if (page is null)
            {
                _lastIndex = _index;
                if (_index < 0) { _failed = true; _position.Text = L("Failed"); }
                return;
            }
            using var stream = File.OpenRead(page.Thumbnail);
            var bitmap = new Bitmap(stream);
            var old = _bitmap;
            _bitmap = bitmap; _image.Source = bitmap; old?.Dispose();
            _index = index;
            _position.Text = $"{page.FileName} · {Localizer.Instance.Format("Quick_RotatePage", page.PageNumber)}";
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failed = true; _position.Text = L("Failed");
        }
        finally
        {
            _busy = false;
            Refresh();
            if (_closing) Close();
        }
    }
}
