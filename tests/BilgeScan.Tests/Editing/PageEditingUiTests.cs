using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BilgeScan.App.ViewModels;
using BilgeScan.App.Views;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Editing;

/// <summary>P003 sayfa yönetimi gerçek pencerede: kısayollar, sağ tık, sürükle-bırak / page management in a window.</summary>
public class PageEditingUiTests
{
    private static (MainWindowViewModel Vm, MainWindow Window) Open(int pages = 10)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel();
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(pages), [3, 4, 3]);
        var window = TestHelpers.ShowWindow(vm);
        return (vm, window);
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        TestHelpers.Pump();
    }

    private static Button Cell(Visual root, string listName, int number) =>
        TestHelpers.Find<ItemsControl>(root, listName).GetVisualDescendants().OfType<Button>()
            .Single(b => b.Classes.Contains("thumbCell") && b.DataContext is ShelfCell c && c.Page.Number == number);

    private static Point Center(Control control, Window window, double fx = 0.5) =>
        control.TranslatePoint(new Point(control.Bounds.Width * fx, control.Bounds.Height / 2), window)!.Value;

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseMove(from);
        Dispatcher.UIThread.RunJobs();
        window.MouseDown(from, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        var mid = new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2);
        window.MouseMove(mid, RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
        window.MouseUp(to, MouseButton.Left);
        TestHelpers.Pump();
    }

    private static string Order(MainWindowViewModel vm) =>
        string.Join(",", vm.Pages.Select(p => Path.GetFileNameWithoutExtension(p.ImagePath).Split('-')[^1]));

    [AvaloniaFact]
    public void Keyboard_select_all_rotate_delete_undo_and_redo_work_on_the_document()
    {
        var (vm, window) = Open();
        Cell(window, "ShelfList", 2).Focus();
        TestHelpers.Pump();

        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        Assert.Equal(10, vm.SelectedPages.Count);
        Press(window, PhysicalKey.R, RawInputModifiers.Control);
        Assert.All(vm.Pages, p => Assert.Equal(90, p.Rotation));
        Press(window, PhysicalKey.L, RawInputModifiers.Control);
        Assert.All(vm.Pages, p => Assert.Equal(0, p.Rotation));

        vm.SelectedPages.Clear();
        vm.ActivatePage(vm.Pages[0], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[1], toggle: true, extend: false);
        Press(window, PhysicalKey.Delete);
        Assert.Equal(8, vm.Pages.Count);
        Assert.Contains("2 sayfa silindi", TestHelpers.VisibleTexts(window));

        Press(window, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(10, vm.Pages.Count);
        Press(window, PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal(8, vm.Pages.Count);

        // F tuşları bozulmadı / F keys still work
        Press(window, PhysicalKey.F7);
        Assert.False(vm.IsThumbnailPanelVisible);
        Press(window, PhysicalKey.F7);
        Assert.True(vm.IsThumbnailPanelVisible);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Editing_shortcuts_do_not_touch_pages_while_typing_or_in_dialogs()
    {
        var (vm, window) = Open();
        vm.ActivatePage(vm.Pages[3], toggle: false, extend: false);
        var goTo = TestHelpers.Find<TextBox>(window, "GoToBox");
        goTo.Focus();
        TestHelpers.Pump();

        Press(window, PhysicalKey.Delete);
        Press(window, PhysicalKey.A, RawInputModifiers.Control);
        Press(window, PhysicalKey.R, RawInputModifiers.Control);
        Press(window, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(10, vm.Pages.Count);
        Assert.Empty(vm.SelectedPages);
        Assert.All(vm.Pages, p => Assert.Equal(0, p.Rotation));

        // İletişim kutusu açıkken / while a dialog is open
        Cell(window, "ShelfList", 4).Focus();
        vm.RotatePages([vm.Pages[0]], 1);
        vm.OpenSettingsCommand.Execute(null);
        TestHelpers.Pump();
        Assert.False(vm.UndoCommand.CanExecute(null));
        Assert.False(vm.DeletePagesCommand.CanExecute(null));
        Press(window, PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(90, vm.Pages[0].Rotation);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Selection_tools_rotate_and_delete_the_selection()
    {
        var (vm, window) = Open();
        TestHelpers.Click(Cell(window, "ShelfList", 2), RawInputModifiers.Control);
        TestHelpers.Click(Cell(window, "ShelfList", 3), RawInputModifiers.Control);

        TestHelpers.Click(TestHelpers.Find<Button>(window, "RotateRightButton"));
        Assert.Equal([0, 90, 90, 0], vm.Pages.Take(4).Select(p => p.Rotation));
        TestHelpers.Click(TestHelpers.Find<Button>(window, "RotateLeftButton"));
        Assert.All(vm.Pages, p => Assert.Equal(0, p.Rotation));
        TestHelpers.Click(TestHelpers.Find<Button>(window, "DeleteButton"));
        Assert.Equal(8, vm.Pages.Count);
        Assert.Equal("8", TestHelpers.Find<TextBlock>(window, "ShelfCountText").Text);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Rotation_shows_on_the_thumbnail_and_the_preview_without_changing_the_file()
    {
        var (vm, window) = Open();
        vm.ActivatePage(vm.Pages[0], toggle: false, extend: false);
        vm.RotateRightCommand.Execute(null);
        TestHelpers.Pump();

        var cell = Cell(window, "ShelfList", 1);
        var angle = cell.GetVisualDescendants().OfType<LayoutTransformControl>().Single().LayoutTransform as RotateTransform;
        Assert.Equal(90, angle!.Angle);
        var preview = TestHelpers.Find<LayoutTransformControl>(window, "PreviewRotation");
        Assert.Equal(90, ((RotateTransform)preview.LayoutTransform!).Angle);
        // Önizleme yatay görünür / the preview shows landscape
        Assert.True(preview.Bounds.Width > preview.Bounds.Height);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Dragging_a_thumbnail_on_the_shelf_reorders_pages()
    {
        var (vm, window) = Open();
        var from = Center(Cell(window, "ShelfList", 1), window);
        var to = Center(Cell(window, "ShelfList", 3), window, fx: 0.85); // 3. sayfanın arkasına / after page 3

        Drag(window, from, to);
        Assert.Equal("2,3,1,4,5,6,7,8,9,10", Order(vm));
        Assert.All(vm.Pages, p => Assert.False(p.IsDropBefore || p.IsDropAfter));
        // Bırakma sayfa açma tıklaması sayılmaz / the drop is not a click
        Assert.Empty(vm.SelectedPages);
        Assert.True(vm.CanUndo);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Dragging_in_the_all_pages_grid_moves_pages_across_groups()
    {
        var (vm, window) = Open();
        vm.ToggleGridCommand.Execute(null);
        TestHelpers.Pump();
        var from = Center(Cell(window, "GridList", 9), window);
        var to = Center(Cell(window, "GridList", 1), window, fx: 0.15); // 1. sayfanın önüne / before page 1

        Drag(window, from, to);
        Assert.Equal("9,1,2,3,4,5,6,7,8,10", Order(vm));
        Assert.Same(vm.Groups[0], vm.Pages[0].Group);
        Assert.True(vm.IsGridVisible); // ızgara açık kalır / the grid stays open
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Drag_from_empty_shelf_margin_selects_pages_without_reordering()
    {
        var (vm, window) = Open();
        var list = TestHelpers.Find<ItemsControl>(window, "ShelfList");
        var from = list.TranslatePoint(new Point(3, 3), window)!.Value;
        var to = Center(Cell(window, "ShelfList", 2), window);
        Drag(window, from, to);

        Assert.Contains(vm.Pages[0], vm.SelectedPages);
        Assert.Contains(vm.Pages[1], vm.SelectedPages);
        Assert.Equal("1,2,3,4,5,6,7,8,9,10", Order(vm));
        Assert.False(TestHelpers.Find<Border>(window, "ShelfSelectionBox").IsVisible);
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Right_click_preserves_two_image_selection_and_offers_combine()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(3), [3]);
        var window = TestHelpers.ShowWindow(vm);
        vm.ActivatePage(vm.Pages[0], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[1], toggle: true, extend: false);
        TestHelpers.Pump();
        var point = Center(Cell(window, "ShelfList", 2), window);
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Right);
        window.MouseUp(point, MouseButton.Right);
        TestHelpers.Pump();
        var view = window.GetVisualDescendants().OfType<WorkspaceView>().Single();
        Assert.Equal(2, vm.SelectedPages.Count);
        var item = Assert.Single(view.PageMenu.Items.OfType<MenuItem>(), i => ReferenceEquals(i.Command, vm.OpenImageCombineCommand));
        Assert.True(item.Command!.CanExecute(null));
        view.PageMenu.Close();
        window.Close();
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Right_click_opens_the_page_menu_with_working_actions()
    {
        var (vm, window) = Open();
        var cell = Cell(window, "ShelfList", 5);
        var point = Center(cell, window);
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Right);
        window.MouseUp(point, MouseButton.Right);
        TestHelpers.Pump();

        Assert.Same(vm.Pages[4], vm.CurrentPage);
        var view = window.GetVisualDescendants().OfType<WorkspaceView>().Single();
        var items = view.PageMenu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(
            ["Sağa döndür", "Sola döndür", "180° döndür", "Başa taşı", "Bir öne taşı", "Bir geriye taşı", "Sona taşı", "Seçili sayfaları ters sırala", "Tüm sayfaları ters sırala",
                "Sil", "Özgünü geri yükle (otomatik düzeltmeyi geri al)", "Ayraç ekle / kaldır", "Ayrı belge olarak kaydet…", "Geri al", "Yinele", "Tümünü seç"],
            items.Select(i => (string)i.Header!));
        Assert.True(view.PageMenu.IsOpen);
        Assert.Equal(Color.Parse("#FFFDF8"), Assert.IsAssignableFrom<ISolidColorBrush>(view.PageMenu.Background).Color);
        Assert.Equal(new CornerRadius(10), view.PageMenu.CornerRadius);
        Assert.False(items.Single(i => (string)i.Header! == "Özgünü geri yükle (otomatik düzeltmeyi geri al)").Command!.CanExecute(null));

        items.Single(i => (string)i.Header! == "Başa taşı").Command!.Execute(null);
        Assert.Equal("5,1,2,3,4,6,7,8,9,10", Order(vm));
        Assert.False(items.Single(i => (string)i.Header! == "Yinele").Command!.CanExecute(null));
        view.PageMenu.Close();
        window.Close();
        vm.Dispose();
    }
}
