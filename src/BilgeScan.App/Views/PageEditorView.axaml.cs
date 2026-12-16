using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using BilgeScan.App.ViewModels;

namespace BilgeScan.App.Views;

/// <summary>Büyük odak düzenleyici görünümü: görüntüyü pencereye sığdırır, yakınlaştırır ve döndürür.</summary>
public partial class PageEditorView : UserControl
{
    private MainWindowViewModel? _vm;

    public PageEditorView()
    {
        InitializeComponent();
        EditorScroll.SizeChanged += (_, _) => UpdateSurface();
        EditorPrivacy.Completed += (_, box) => _vm?.CompleteEditorPrivacy(box);
        EditorCrop.Completed += (_, box) => _vm?.CompleteEditorCrop(box);
        DocumentCorners.Completed += (_, _) => _vm?.CommitEditorHistoryCommand.Execute(null);
        foreach (var slider in new[] { EditorBrightnessSlider, EditorContrastSlider, EditorFreeAngleSlider })
        {
            slider.AddHandler(PointerReleasedEvent, OnSliderDone, RoutingStrategies.Bubble | RoutingStrategies.Tunnel,
                handledEventsToo: true);
            slider.AddHandler(KeyUpEvent, OnSliderDone, RoutingStrategies.Bubble, handledEventsToo: true);
            slider.AddHandler(PointerCaptureLostEvent, OnSliderDone, RoutingStrategies.Bubble, handledEventsToo: true);
        }

        EditorCompareButton.AddHandler(PointerPressedEvent, (_, _) => SetCompare(true), RoutingStrategies.Tunnel,
            handledEventsToo: true);
        EditorCompareButton.AddHandler(PointerReleasedEvent, (_, _) => SetCompare(false), RoutingStrategies.Bubble | RoutingStrategies.Tunnel,
            handledEventsToo: true);
        EditorCompareButton.AddHandler(PointerCaptureLostEvent, (_, _) => SetCompare(false), RoutingStrategies.Bubble,
            handledEventsToo: true);
        EditorCompareButton.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is Key.Space or Key.Enter)
            {
                SetCompare(true);
            }
        }, RoutingStrategies.Tunnel);
        EditorCompareButton.AddHandler(KeyUpEvent, (_, _) => SetCompare(false), RoutingStrategies.Tunnel);
        EditorCompareButton.LostFocus += (_, _) => SetCompare(false);
        AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => Attach();
    }

    private void SetCompare(bool on)
    {
        if (_vm is not null && _vm.EditorShowOriginal != on)
        {
            _vm.EditorShowOriginal = on;
        }
    }

    private void OnSliderDone(object? sender, RoutedEventArgs e) => _vm?.CommitEditorHistoryCommand.Execute(null);

    private void Attach()
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }

        _vm = DataContext as MainWindowViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainWindowViewModel.EditorPreview):
            case nameof(MainWindowViewModel.EditorZoom):
            case nameof(MainWindowViewModel.EditorRotationAngle):
            case nameof(MainWindowViewModel.EditorPage):
                UpdateSurface();
                break;
            case nameof(MainWindowViewModel.IsEditorOpen):
                if (_vm?.IsEditorOpen == true)
                {
                    UpdateSurface();
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => Focus(), Avalonia.Threading.DispatcherPriority.Background);
                }

                break;
        }
    }

    /// <summary>Görüntüyü görünüm alanına sığdırır (yakınlaştırma çarpanıyla) ve açıya göre döndürür.</summary>
    private void UpdateSurface()
    {
        if (_vm?.EditorPreview is not { } bitmap)
        {
            return;
        }

        var angle = _vm.EditorRotationAngle;
        EditorRotator.LayoutTransform = angle == 0 ? null : new RotateTransform(angle);
        var viewport = EditorScroll.Bounds.Size;
        var availW = Math.Max(40, viewport.Width - 24);
        var availH = Math.Max(40, viewport.Height - 24);
        if (angle % 180 != 0)
        {
            (availW, availH) = (availH, availW);
        }

        var aspect = (double)bitmap.PixelSize.Width / Math.Max(1, bitmap.PixelSize.Height);
        var width = Math.Min(availW, availH * aspect);
        var height = width / aspect;
        EditorSurface.Width = Math.Max(20, width * _vm.EditorZoom);
        EditorSurface.Height = Math.Max(20, height * _vm.EditorZoom);
    }

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null || e.Source is TextBox)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (ctrl && e.Key == Key.Z && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            _vm.EditorUndoCommand.Execute(null);
            e.Handled = true;
        }
        else if (ctrl && (e.Key == Key.Y || (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Shift))))
        {
            _vm.EditorRedoCommand.Execute(null);
            e.Handled = true;
        }
        else if (ctrl && e.Key is Key.OemPlus or Key.Add)
        {
            _vm.EditorZoomInCommand.Execute(null);
            e.Handled = true;
        }
        else if (ctrl && e.Key is Key.OemMinus or Key.Subtract)
        {
            _vm.EditorZoomOutCommand.Execute(null);
            e.Handled = true;
        }
        else if (ctrl && e.Key is Key.D0 or Key.NumPad0)
        {
            _vm.EditorZoomFitCommand.Execute(null);
            e.Handled = true;
        }
    }
}
