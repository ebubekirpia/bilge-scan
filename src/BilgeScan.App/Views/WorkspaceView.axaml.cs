using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Settings;

namespace BilgeScan.App.Views;

/// <summary>
/// Stüdyo Çalışma Alanı. Kod arkası yalnızca görünüme özgü işleri yapar: raf sütununu açıp kapatma ve
/// genişliğini kaydetme, görünür alan boyutlarını ViewModel'e bildirme, Ctrl/Shift ile sayfa seçimi,
/// dar ekran düzeni ve Ctrl + tekerlek yakınlaştırması.
/// Studio workspace. Code-behind handles view concerns only: shelf column, viewport sizes, Ctrl/Shift
/// selection, compact layout and Ctrl + wheel zoom.
/// </summary>
public sealed partial class WorkspaceView : UserControl
{
    /// <summary>Bu genişliğin altında dar düzen kullanılır / compact layout below this width.</summary>
    public const double CompactWidth = 1400;

    /// <summary>Çok dar pencere: yalnızca simgeler / very narrow window: icon-only labels.</summary>
    public const double NarrowWidth = 1100;

    private const int ShelfColumn = 2;

    /// <summary>Önizleme sütununun en küçük genişliği (px) / minimum preview width.</summary>
    private const double PreviewMinWidth = 320;

    /// <summary>Sürüklemenin başlaması için gereken en az hareket (px) / drag threshold.</summary>
    private const double DragThreshold = 6;

    private MainWindowViewModel? _viewModel;
    private KeyModifiers _modifiers;
    private PageItemViewModel? _pressPage;
    private Point _pressPoint;
    private Control? _dragList;
    private bool _dragging;
    private bool _suppressClick;
    private PageItemViewModel? _dropTarget;
    private bool _dropAfter;
    private readonly ContextMenu _pageMenu = new();
    private Control? _selectionList;
    private IPointer? _selectionPointer;
    private Point _selectionStart;
    private bool _selectionAdditive;

    public WorkspaceView()
    {
        InitializeComponent();
        _pageMenu.Classes.Add("bilgeMenu");
        ShelfSplitter.DragCompleted += (_, _) => SaveShelfWidth();
        if (EmailButton.Flyout is { } emailFlyout)
        {
            emailFlyout.Opened += (_, _) => _viewModel?.RefreshEmailClients();
        }
        Shelf.SizeChanged += (_, e) => _viewModel?.SetShelfViewport(e.NewSize.Width);
        GridList.SizeChanged += (_, e) => _viewModel?.SetGridViewport(e.NewSize.Width - 12);
        PreviewScroll.SizeChanged += (_, e) => _viewModel?.SetViewport(e.NewSize.Width, e.NewSize.Height);
        PreviewScroll.AddHandler(PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel);
        PreviewScroll.AddHandler(DoubleTappedEvent, (_, e) =>
        {
            if (_viewModel?.OpenEditorCommand.CanExecute(null) == true)
            {
                _viewModel.OpenEditorCommand.Execute(null);
                e.Handled = true;
            }
        }, RoutingStrategies.Bubble);
        Root.SizeChanged += (_, e) =>
        {
            Classes.Set("compact", e.NewSize.Width < CompactWidth);
            Classes.Set("narrow", e.NewSize.Width < NarrowWidth);
        };
        BottomBand.LayoutUpdated += (_, _) => AlignSettingsCard();

        // Ctrl/Shift bilgisi tıklamadan önce yakalanır (Click olayı değiştirici taşımaz).
        // Modifiers are captured before the click (Click carries no modifiers).
        foreach (var list in new Control[] { ShelfList, GridList })
        {
            list.AddHandler(PointerPressedEvent, OnListPointerPressed, RoutingStrategies.Tunnel);
            list.AddHandler(KeyDownEvent, (_, e) => _modifiers = e.KeyModifiers, RoutingStrategies.Tunnel);
            list.AddHandler(PointerMovedEvent, OnListPointerMoved, RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
                handledEventsToo: true);
            list.AddHandler(PointerReleasedEvent, OnListPointerReleased, RoutingStrategies.Tunnel);
            list.AddHandler(PointerCaptureLostEvent, (_, _) =>
            {
                EndDrag();
                EndAreaSelection();
            }, RoutingStrategies.Bubble, handledEventsToo: true);
            list.AddHandler(ContextRequestedEvent, OnListContextRequested, RoutingStrategies.Bubble);
            list.AddHandler(DoubleTappedEvent, OnListDoubleTapped, RoutingStrategies.Bubble);
        }
    }

    // ---------------------------------------------------------------- Sürükle-bırak / drag and drop

    private static ShelfCell? CellAt(Visual? visual, out Control? cellControl)
    {
        cellControl = visual?.GetSelfAndVisualAncestors().OfType<Button>().FirstOrDefault(b => b.DataContext is ShelfCell);
        return cellControl?.DataContext as ShelfCell;
    }

    /// <summary>Küçük resme çift tık: sayfayı büyük odak düzenleyicide açar (P007B).</summary>
    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_viewModel is not null && CellAt(e.Source as Visual, out _) is { } cell)
        {
            _viewModel.ActivatePage(cell.Page, toggle: false, extend: false);
            if (_viewModel.OpenEditorCommand.CanExecute(cell.Page))
            {
                _viewModel.OpenEditorCommand.Execute(cell.Page);
                e.Handled = true;
            }
        }
    }

    private void OnListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _modifiers = e.KeyModifiers;
        _suppressClick = false;
        EndDrag();
        if (sender is not Control list || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (CellAt(e.Source as Visual, out _) is { } cell)
        {
            _pressPage = cell.Page;
            _pressPoint = e.GetPosition(list);
            _dragList = list;
        }
        else if (_viewModel?.MoveToStartCommand.CanExecute(null) == true
            && e.Source is Visual source
            && !source.GetSelfAndVisualAncestors().Any(v => v is Button or Avalonia.Controls.Primitives.ScrollBar))
        {
            _selectionList = list;
            _selectionPointer = e.Pointer;
            _selectionStart = e.GetPosition(list);
            _selectionAdditive = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
            e.Pointer.Capture(list);
            e.Handled = true;
        }
    }

    private void OnListPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_selectionList is { } selectionList && ReferenceEquals(sender, selectionList) && e.Pointer == _selectionPointer)
        {
            if (e.GetCurrentPoint(selectionList).Properties.IsLeftButtonPressed)
            {
                DrawAreaSelection(selectionList, e.GetPosition(selectionList));
            }
            e.Handled = true;
            return;
        }

        if (_viewModel is null || _pressPage is null || _dragList is null || !ReferenceEquals(sender, _dragList)
            || !e.GetCurrentPoint(_dragList).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var position = e.GetPosition(_dragList);
        if (!_dragging)
        {
            var delta = position - _pressPoint;
            if (Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold)
            {
                return;
            }

            if (!_viewModel.MoveToStartCommand.CanExecute(null))
            {
                return; // düzenleme şu an yapılamaz (ör. tarama sürüyor) / editing unavailable
            }

            _dragging = true;
            _dragList.Cursor = new Cursor(StandardCursorType.DragMove);
        }

        AutoScroll(_dragList, position);
        _dropTarget = null;
        if (CellAt(_dragList.InputHitTest(position) as Visual, out var control) is { } cell && control is not null
            && !ReferenceEquals(cell.Page, _pressPage))
        {
            _dropTarget = cell.Page;
            _dropAfter = e.GetPosition(control).X > control.Bounds.Width / 2;
        }

        _viewModel.ShowDropTarget(_dropTarget, _dropAfter);
    }

    private void OnListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_selectionList is { } list && ReferenceEquals(sender, list) && e.Pointer == _selectionPointer)
        {
            if (_viewModel is { } vm && vm.MoveToStartCommand.CanExecute(null))
            {
                var area = SelectionRect(list, e.GetPosition(list));
                var hits = area.Width >= DragThreshold || area.Height >= DragThreshold
                    ? list.GetVisualDescendants().OfType<Button>()
                        .Where(b => b.IsEffectivelyVisible && b.DataContext is ShelfCell
                            && b.TranslatePoint(default, list) is { } p && area.Intersects(new Rect(p, b.Bounds.Size)))
                        .Select(b => ((ShelfCell)b.DataContext!).Page).Where(vm.Pages.Contains).Distinct().ToArray()
                    : Array.Empty<PageItemViewModel>();

                foreach (var page in hits)
                {
                    if (!vm.SelectedPages.Contains(page))
                    {
                        vm.SelectedPages.Add(page);
                    }
                }
                if (!_selectionAdditive)
                {
                    foreach (var page in vm.SelectedPages.Where(p => !hits.Contains(p)).ToArray())
                    {
                        vm.SelectedPages.Remove(page);
                    }
                }
            }
            EndAreaSelection();
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }

        if (_dragging && _viewModel is not null && _pressPage is not null)
        {
            // Bırakma işlenir; ardından gelen tıklama sayfayı açmaz / the following click is ignored
            _suppressClick = true;
            if (_dropTarget is { } target)
            {
                _viewModel.DropPages(_pressPage, target, _dropAfter);
            }
        }

        EndDrag();
    }

    private Rect SelectionRect(Control list, Point end)
    {
        var x = Math.Clamp(end.X, 0, list.Bounds.Width);
        var y = Math.Clamp(end.Y, 0, list.Bounds.Height);
        return new Rect(Math.Min(_selectionStart.X, x), Math.Min(_selectionStart.Y, y),
            Math.Abs(x - _selectionStart.X), Math.Abs(y - _selectionStart.Y));
    }

    private void DrawAreaSelection(Control list, Point end)
    {
        var rect = SelectionRect(list, end);
        var box = ReferenceEquals(list, ShelfList) ? ShelfSelectionBox : GridSelectionBox;
        Canvas.SetLeft(box, rect.X);
        Canvas.SetTop(box, rect.Y);
        box.Width = rect.Width;
        box.Height = rect.Height;
        box.IsVisible = rect.Width >= DragThreshold || rect.Height >= DragThreshold;
    }

    private void EndAreaSelection()
    {
        _selectionList = null;
        _selectionPointer = null;
        ShelfSelectionBox.IsVisible = false;
        GridSelectionBox.IsVisible = false;
    }

    private void EndDrag()
    {
        if (_dragList is not null)
        {
            _dragList.Cursor = null;
        }

        _viewModel?.ShowDropTarget(null, after: false);
        _dragging = false;
        _pressPage = null;
        _dragList = null;
        _dropTarget = null;
    }

    private static void AutoScroll(Control list, Point position)
    {
        if (list.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is not { } scroll)
        {
            return;
        }

        const double edge = 36;
        var step = position.Y < edge ? -14 : position.Y > list.Bounds.Height - edge ? 14 : 0;
        if (step != 0)
        {
            scroll.Offset = new Vector(scroll.Offset.X, Math.Max(0, scroll.Offset.Y + step));
        }
    }

    // ---------------------------------------------------------------- Sağ tık menüsü / context menu

    private void OnListContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (_viewModel is null || CellAt(e.Source as Visual, out var control) is not { } cell || control is null)
        {
            return;
        }

        _viewModel.PrepareContextMenu(cell.Page);
        BuildPageMenu(_viewModel);
        // Sayfa ipucu menünün üstüne düşmesin / keep the page tooltip off the menu
        ToolTip.SetIsOpen(control, false);
        _pageMenu.Opened += SuppressTip;
        _pageMenu.Closed += RestoreTip;
        _pageMenu.Open(control);

        void SuppressTip(object? s, RoutedEventArgs a) => ToolTip.SetServiceEnabled(control, false);
        void RestoreTip(object? s, RoutedEventArgs a)
        {
            _pageMenu.Opened -= SuppressTip;
            _pageMenu.Closed -= RestoreTip;
            control.ClearValue(ToolTip.ServiceEnabledProperty);
        }
        e.Handled = true;
    }

    /// <summary>Sağ tık menüsü komutlardan kurulur; etkin olmayanlar soluk görünür / built from the commands.</summary>
    private void BuildPageMenu(MainWindowViewModel vm)
    {
        var loc = Localization.Localizer.Instance;
        MenuItem Item(string key, System.Windows.Input.ICommand command, Services.ShortcutAction? shortcut = null) => new()
        {
            Header = loc[key],
            Command = command,
            InputGesture = shortcut is { } s ? Services.AppShortcuts.Gestures[s] : null,
        };

        var items = new List<object>
        {
            Item("Edit_RotateRight", vm.RotateRightCommand, Services.ShortcutAction.RotateRight),
            Item("Edit_RotateLeft", vm.RotateLeftCommand, Services.ShortcutAction.RotateLeft),
            Item("Edit_Rotate180", vm.Rotate180Command),
            new Separator(),
            Item("Edit_MoveToStart", vm.MoveToStartCommand),
            Item("Edit_MoveBackward", vm.MoveBackwardCommand),
            Item("Edit_MoveForward", vm.MoveForwardCommand),
            Item("Edit_MoveToEnd", vm.MoveToEndCommand),
            Item("Edit_ReverseSelection", vm.ReverseSelectionCommand),
            Item("Edit_ReverseAll", vm.ReverseAllCommand),
            new Separator(),
            Item("Edit_Delete", vm.DeletePagesCommand, Services.ShortcutAction.DeletePages),
            Item("Edit_RestoreOriginal", vm.RestoreOriginalPageCommand),
            new Separator(),
            Item("Edit_Separator", vm.ToggleSeparatorCommand),
            Item("Edit_SplitOff", vm.SplitOffCommand),
            new Separator(),
            Item("Edit_Undo", vm.UndoCommand, Services.ShortcutAction.Undo),
            Item("Edit_Redo", vm.RedoCommand, Services.ShortcutAction.Redo),
            Item("Edit_SelectAll", vm.SelectAllCommand, Services.ShortcutAction.SelectAll),
        };

        if (vm.OpenSinglePageEditorCommand.CanExecute(null))
        {
            items.Insert(0, new Separator());
            items.Insert(0, Item("Ws_EditSinglePage", vm.OpenSinglePageEditorCommand));
        }

        if (vm.RecognizeBarcodesCommand.CanExecute(null))
        {
            items.Insert(0, new Separator());
            items.Insert(0, Item("Barcode_Title", vm.RecognizeBarcodesCommand));
        }

        if (vm.OpenPageSplitCommand.CanExecute(null))
        {
            items.Insert(0, new Separator());
            items.Insert(0, Item("PageSplit_Title", vm.OpenPageSplitCommand));
        }

        if (vm.OpenImageCombineCommand.CanExecute(null))
        {
            items.Insert(0, new Separator());
            items.Insert(0, Item("Combine_Menu", vm.OpenImageCombineCommand));
        }

        _pageMenu.ItemsSource = items;
    }

    /// <summary>Yalnızca testler: son açılan sağ tık menüsü / tests only: the page context menu.</summary>
    internal ContextMenu PageMenu => _pageMenu;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.OcrMenuOpenRequested -= OnOcrMenuOpenRequested;
        }

        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.OcrMenuOpenRequested += OnOcrMenuOpenRequested;
            ApplyShelfLayout();
        }
    }

    /// <summary>
    /// Karşılamadaki "Metin tanıma" aracı (P009B-006): mevcut profil düğmesi menüsünü açar; OCR motoru çalıştırmaz.
    /// Opens the existing profile-button menu (which holds the OCR toggle/language); never runs OCR itself.
    /// </summary>
    private void OnOcrMenuOpenRequested(object? sender, EventArgs e) => ProfileButton.Flyout?.ShowAt(ProfileButton);

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainWindowViewModel.IsThumbnailPanelVisible):
                if (!_viewModel!.IsThumbnailPanelVisible)
                {
                    SaveShelfWidth();
                }

                ApplyShelfLayout();
                break;
            case nameof(MainWindowViewModel.CurrentPage):
            case nameof(MainWindowViewModel.HasSelection):
            case nameof(MainWindowViewModel.ThumbnailSize):
                ScrollShelfToCurrentPage();
                break;
        }
    }

    /// <summary>Raf görünürlüğünü ve genişliğini sütuna uygular / applies shelf visibility and width.</summary>
    private void ApplyShelfLayout()
    {
        if (_viewModel is null)
        {
            return;
        }

        var visible = _viewModel.IsThumbnailPanelVisible;
        var preview = MainGrid.ColumnDefinitions[0];
        var column = MainGrid.ColumnDefinitions[ShelfColumn];
        if (visible)
        {
            // P007B: raf ve önizleme oranla paylaşılır (varsayılan %60 / %40); pencere büyüyüp küçülünce oran korunur
            var ratio = _viewModel.ThumbnailPanelRatio;
            preview.MinWidth = PreviewMinWidth;
            preview.Width = new GridLength(1 - ratio, GridUnitType.Star);
            column.MinWidth = AppSettings.MinPanelWidth;
            column.MaxWidth = double.PositiveInfinity;
            column.Width = new GridLength(ratio, GridUnitType.Star);
        }
        else
        {
            preview.MinWidth = 0;
            preview.Width = new GridLength(1, GridUnitType.Star);
            column.MinWidth = 0;
            column.MaxWidth = 0;
            column.Width = new GridLength(0, GridUnitType.Pixel);
        }

        Shelf.IsVisible = visible;
        ShelfSplitter.IsVisible = visible;
        ShelfGripHost.IsVisible = visible;
    }

    private void SaveShelfWidth()
    {
        if (_viewModel is { IsThumbnailPanelVisible: true })
        {
            var width = MainGrid.ColumnDefinitions[ShelfColumn].ActualWidth;
            var total = MainGrid.ColumnDefinitions[0].ActualWidth + width;
            if (width > 0 && total > 0)
            {
                _viewModel.UpdateShelfRatio(width / total);
                _viewModel.UpdateShelfWidth(width);
            }
        }
    }

    /// <summary>Pencere kapanırken raf genişliği kaydedilir / persists the width on close.</summary>
    public void PersistLayout() => SaveShelfWidth();

    private void ScrollShelfToCurrentPage()
    {
        if (_viewModel?.CurrentPage is not { } page)
        {
            return;
        }

        // Düzen tamamlandıktan sonra kaydırılır (seçim çubuğu görünür alanı değiştirebilir).
        // Scroll after layout: the selection bar may change the viewport.
        Dispatcher.UIThread.Post(() =>
        {
            var index = _viewModel.ShelfRowIndexOf(page);
            if (index >= 0)
            {
                ShelfList.ScrollIntoView(index);
            }
        }, DispatcherPriority.Background);
    }

    private void OnCellClick(object? sender, RoutedEventArgs e)
    {
        if (_suppressClick)
        {
            _suppressClick = false;
            e.Handled = true;
            return;
        }

        if (_viewModel is null || sender is not Control { DataContext: ShelfCell cell } control)
        {
            return;
        }

        var toggle = _modifiers.HasFlag(KeyModifiers.Control) || _modifiers.HasFlag(KeyModifiers.Meta);
        var extend = _modifiers.HasFlag(KeyModifiers.Shift);
        _modifiers = KeyModifiers.None;
        if (control.FindAncestorOfType<ItemsControl>() is { } inner && inner.GetVisualAncestors().Contains(GridList))
        {
            _viewModel.OpenFromGrid(cell.Page, toggle, extend);
        }
        else
        {
            _viewModel.ActivatePage(cell.Page, toggle, extend);
        }

        e.Handled = true;
    }

    /// <summary>Ayar kartını tarama çubuğunun sol kenarına hizalar / aligns the card with the scan dock.</summary>
    private void AlignSettingsCard()
    {
        if (!ScanSettingsCard.IsVisible || ScanDock.TranslatePoint(default, Root) is not { } origin)
        {
            return;
        }

        var left = Math.Max(16, Math.Min(origin.X, Root.Bounds.Width - ScanSettingsCard.Width - 16));
        var bottom = Root.Bounds.Height - origin.Y + 10;
        var margin = new Thickness(left, 0, 0, bottom);
        if (ScanSettingsCard.Margin != margin)
        {
            ScanSettingsCard.Margin = margin;
        }
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_viewModel is not { HasPages: true } vm || !e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        if (e.Delta.Y > 0)
        {
            vm.ZoomInCommand.Execute(null);
        }
        else if (e.Delta.Y < 0)
        {
            vm.ZoomOutCommand.Execute(null);
        }

        e.Handled = true;
    }
}
