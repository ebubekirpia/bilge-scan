using System.Diagnostics;
using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Editing;

/// <summary>
/// P003 sayfa yönetimi: döndürme, silme, taşıma, gruplar, geri al/yinele, hata bütünlüğü, geçici dosyalar.
/// Page management: rotate, delete, move, groups, undo/redo, failure integrity, temporary files.
/// </summary>
public class PageEditingTests
{
    private static readonly ScanDeviceInfo _wia = new(ScanDriverKind.Wia, "wia-1", "Örnek WIA tarayıcı");

    /// <summary>Demo sayfalı belge: gruplar 3 + 4 + 3 / demo document with groups 3 + 4 + 3.</summary>
    private static MainWindowViewModel Demo(int count = 10, int[]? groups = null)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel();
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(count), groups ?? [3, 4, 3]);
        vm.SetShelfViewport(AppSettings.DefaultThumbnailPanelWidth);
        return vm;
    }

    /// <summary>Gerçek dosyalı (simülasyon tarayıcı) belge / document with real page files from the fake scanner.</summary>
    private static async Task<(MainWindowViewModel Vm, FakeScannerService Fake, List<string> Deleted)> Scanned(
        int pagesPerScan = 3, int scans = 1)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var deleted = new List<string>();
        var fake = new FakeScannerService(_wia) { PagesPerScan = pagesPerScan };
        var (vm, _) = TestHelpers.CreateViewModel(scanner: fake, deletePageFile: deleted.Add);
        await vm.RefreshDevicesAsync();
        for (var i = 0; i < scans; i++)
        {
            await vm.StartScanAsync();
        }

        return (vm, fake, deleted);
    }

    private static string Order(MainWindowViewModel vm) =>
        string.Join(",", vm.Pages.Select(p => Path.GetFileNameWithoutExtension(p.ImagePath).Split('-')[^1]));

    private static string Groups(MainWindowViewModel vm) =>
        string.Join("|", vm.Groups.Select(g => $"{g.Number}:{g.Pages.Count}"));

    // ------------------------------------------------------------ Döndürme / rotation

    [AvaloniaFact]
    public void Rotating_one_page_right_left_and_180_is_non_destructive_and_undoable()
    {
        var vm = Demo();
        var page = vm.Pages[1];
        vm.ActivatePage(page, toggle: false, extend: false);
        var bytes = File.ReadAllBytes(page.ImagePath);

        Assert.True(vm.RotateRightCommand.CanExecute(null));
        vm.RotateRightCommand.Execute(null);
        Assert.Equal(90, page.Rotation);
        Assert.Equal(90, vm.PreviewRotation);
        Assert.True(page.IsQuarterTurned);
        Assert.Equal(page.PixelHeight, page.DisplayPixelWidth);
        vm.Rotate180Command.Execute(null);
        Assert.Equal(270, page.Rotation);
        vm.RotateLeftCommand.Execute(null);
        Assert.Equal(180, page.Rotation);
        vm.RotateLeftCommand.Execute(null);
        vm.RotateLeftCommand.Execute(null);
        Assert.Equal(0, page.Rotation);

        // Dosya değişmez (kalite, DPI, bit derinliği korunur) / the file is untouched
        Assert.Equal(bytes, File.ReadAllBytes(page.ImagePath));
        Assert.True(vm.IsDocumentDirty);

        vm.UndoCommand.Execute(null);
        Assert.Equal(90, page.Rotation); // son "sola" geri alındı / the last left turn undone
        vm.UndoCommand.Execute(null);
        Assert.Equal(180, page.Rotation);
        vm.UndoCommand.Execute(null);
        vm.UndoCommand.Execute(null);
        vm.UndoCommand.Execute(null);
        Assert.Equal(0, page.Rotation);
        Assert.False(vm.UndoCommand.CanExecute(null));
        vm.RedoCommand.Execute(null);
        Assert.Equal(90, page.Rotation);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Selected_pages_rotate_together_and_one_undo_reverts_all()
    {
        var vm = Demo();
        vm.ActivatePage(vm.Pages[0], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[4], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[8], toggle: true, extend: false);

        vm.RotateRightCommand.Execute(null);
        Assert.Equal([90, 0, 0, 0, 90, 0, 0, 0, 90, 0], vm.Pages.Select(p => p.Rotation));
        Assert.Equal(3, vm.SelectedPages.Count); // seçim korunur / the selection is kept

        vm.UndoCommand.Execute(null);
        Assert.All(vm.Pages, p => Assert.Equal(0, p.Rotation));
        Assert.Equal(3, vm.SelectedPages.Count);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Rotated_page_fits_the_preview_by_its_displayed_size()
    {
        var vm = Demo();
        vm.SetViewport(1000, 600);
        var page = vm.Pages[0];
        vm.FitPageCommand.Execute(null);
        var portrait = vm.ZoomScale;
        vm.RotateRightCommand.Execute(null);

        // Yatay görünen sayfa genişliğe göre sığar; görüntü kutusu döndürülmeden önceki boyuttadır
        Assert.Equal(BilgeScan.Core.Viewing.ZoomCalculator.FitPage(page.PixelHeight, page.PixelWidth, 1000, 600),
            vm.ZoomScale, 4);
        Assert.NotEqual(portrait, vm.ZoomScale);
        Assert.Equal(page.PixelWidth * vm.ZoomScale, vm.DisplayWidth, 3);
        vm.Dispose();
    }

    // ------------------------------------------------------------ Silme / deletion

    [AvaloniaFact]
    public void Deleting_the_previewed_page_renumbers_and_opens_the_next_page()
    {
        var vm = Demo();
        var deleted = vm.Pages[3];
        var next = vm.Pages[4];
        vm.ActivatePage(deleted, toggle: false, extend: false);

        Assert.True(vm.DeletePagesCommand.CanExecute(null));
        vm.DeletePagesCommand.Execute(null);

        Assert.Equal(9, vm.Pages.Count);
        Assert.DoesNotContain(deleted, vm.Pages);
        Assert.Same(next, vm.CurrentPage);
        Assert.Equal(4, next.Number);
        Assert.Equal(Enumerable.Range(1, 9), vm.Pages.Select(p => p.Number));
        Assert.Equal("/ 9", vm.PageTotalText);
        Assert.Equal("1:3|2:3|3:3", Groups(vm));
        Assert.Equal("1 sayfa silindi", vm.ScanMessageTitle);
        Assert.Equal("Geri almak için Ctrl+Z", vm.ScanMessageBody);

        vm.UndoCommand.Execute(null);
        Assert.Equal(10, vm.Pages.Count);
        Assert.Same(deleted, vm.Pages[3]);
        Assert.Same(vm.Groups[1], deleted.Group);
        Assert.Equal("1:3|2:4|3:3", Groups(vm));
        Assert.Null(vm.ScanMessageTitle);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Deleting_selected_pages_removes_an_emptied_group_and_undo_brings_it_back()
    {
        var vm = Demo();
        foreach (var page in vm.Pages.Take(3).Append(vm.Pages[5]))
        {
            vm.ActivatePage(page, toggle: true, extend: false);
        }

        var first = vm.Groups[0];
        vm.DeletePagesCommand.Execute(null);
        Assert.Equal(6, vm.Pages.Count);
        Assert.DoesNotContain(first, vm.Groups);
        Assert.Equal("2:3|3:3", Groups(vm));
        Assert.Empty(vm.SelectedPages);
        Assert.Equal("4 sayfa silindi", vm.ScanMessageTitle);
        Assert.Equal(4, vm.RetainedPageCount);
        Assert.All(vm.Groups.SelectMany(g => g.Pages), p => Assert.NotNull(p.Thumbnail));

        vm.UndoCommand.Execute(null);
        Assert.Equal("1:3|2:4|3:3", Groups(vm));
        Assert.Same(first, vm.Groups[0]);
        Assert.Equal(0, vm.RetainedPageCount);
        // Geçmişte beklerken bırakılan küçük resimler yeniden okunur / released thumbnails are reloaded
        for (var i = 0; i < 300 && vm.Pages.Any(p => p.Thumbnail is null); i++)
        {
            await Task.Delay(10);
            TestHelpers.Pump();
        }

        Assert.All(vm.Pages, p => Assert.NotNull(p.Thumbnail));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Deleting_every_page_shows_the_empty_document_and_undo_restores_it()
    {
        var vm = Demo();
        vm.IsGridVisible = true;
        vm.SelectAllCommand.Execute(null);
        Assert.Equal(10, vm.SelectedPages.Count);

        vm.DeletePagesCommand.Execute(null);
        Assert.False(vm.HasPages);
        Assert.Null(vm.CurrentPage);
        Assert.Empty(vm.Groups);
        Assert.Empty(vm.ShelfRows);
        Assert.False(vm.IsGridVisible);
        Assert.Equal("henüz sayfa yok", vm.DocumentSubtitle);
        Assert.False(vm.DeletePagesCommand.CanExecute(null));
        Assert.True(vm.UndoCommand.CanExecute(null));

        vm.UndoCommand.Execute(null);
        Assert.Equal(10, vm.Pages.Count);
        Assert.Equal(3, vm.Groups.Count);
        Assert.NotNull(vm.CurrentPage);
        vm.Dispose();
    }

    // ------------------------------------------------------------ Taşıma / moving

    [AvaloniaFact]
    public void Moving_within_a_group_and_across_groups_keeps_the_order_and_group_consistent()
    {
        var vm = Demo();
        var p1 = vm.Pages[0];
        var p6 = vm.Pages[5];

        // Grup içinde: 1. sayfa 3. sayfanın arkasına / within the group
        Assert.True(vm.MovePages([p1], vm.Pages[2], after: true));
        Assert.Equal("2,3,1,4,5,6,7,8,9,10", Order(vm));
        Assert.Equal(3, p1.Number);

        // Gruplar arası: 6. sayfa 2. grubun başından 1. grubun başına / across groups — joins the target group
        Assert.True(vm.MovePages([p6], vm.Pages[0], after: false));
        Assert.Equal("6,2,3,1,4,5,7,8,9,10", Order(vm));
        Assert.Same(vm.Groups[0], p6.Group);
        Assert.Equal("1:4|2:3|3:3", Groups(vm));
        Assert.Equal(Enumerable.Range(1, 10), vm.Pages.Select(p => p.Number));

        // Grubun tüm sayfaları taşınınca grup kalkar / a group emptied by a move is removed
        var third = vm.Groups[2];
        Assert.True(vm.MovePages(third.Pages.ToList(), vm.Pages[0], after: false));
        Assert.DoesNotContain(third, vm.Groups);
        Assert.Equal("8,9,10,6,2,3,1,4,5,7", Order(vm));
        Assert.Equal("1:7|2:3", Groups(vm));

        vm.UndoCommand.Execute(null);
        vm.UndoCommand.Execute(null);
        vm.UndoCommand.Execute(null);
        Assert.Equal("1,2,3,4,5,6,7,8,9,10", Order(vm));
        Assert.Equal("1:3|2:4|3:3", Groups(vm));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Reverse_all_is_undoable_and_preserves_group_sizes()
    {
        using var vm = Demo();
        vm.ReverseAllCommand.Execute(null);
        Assert.Equal("10,9,8,7,6,5,4,3,2,1", Order(vm));
        Assert.Equal("1:3|2:4|3:3", Groups(vm));
        Assert.Equal(1, vm.UndoDepth);
        Assert.Equal(Enumerable.Range(1, 10), vm.Pages.Select(p => p.Number));
        vm.UndoCommand.Execute(null);
        Assert.Equal("1,2,3,4,5,6,7,8,9,10", Order(vm));
        vm.RedoCommand.Execute(null);
        Assert.Equal("10,9,8,7,6,5,4,3,2,1", Order(vm));
    }

    [AvaloniaFact]
    public void Reverse_selection_preserves_other_slots_and_selection()
    {
        using var vm = Demo();
        vm.SelectedPages.Clear();
        Assert.False(vm.ReverseSelectionCommand.CanExecute(null));
        var first = vm.Pages[0];
        var fifth = vm.Pages[4];
        var ninth = vm.Pages[8];
        vm.ActivatePage(first, toggle: true, extend: false);
        vm.ActivatePage(fifth, toggle: true, extend: false);
        vm.ActivatePage(ninth, toggle: true, extend: false);
        Assert.True(vm.ReverseSelectionCommand.CanExecute(null));
        vm.ReverseSelectionCommand.Execute(null);
        Assert.Equal("9,2,3,4,5,6,7,8,1,10", Order(vm));
        Assert.Equal("1:3|2:4|3:3", Groups(vm));
        Assert.Equal(3, vm.SelectedPages.Count);
        Assert.Contains(first, vm.SelectedPages);
        Assert.Contains(ninth, vm.SelectedPages);
        vm.UndoCommand.Execute(null);
        Assert.Equal("1,2,3,4,5,6,7,8,9,10", Order(vm));
    }

    [AvaloniaFact]
    public void Reverse_single_or_duplicate_target_is_noop()
    {
        using var vm = Demo();
        Assert.False(vm.ReversePages([vm.Pages[0], vm.Pages[0]]));
        Assert.Equal(0, vm.UndoDepth);
        Assert.Equal("1,2,3,4,5,6,7,8,9,10", Order(vm));
    }

    [AvaloniaFact]
    public void Moving_a_page_onto_itself_or_into_the_same_place_changes_nothing()
    {
        var vm = Demo();
        Assert.False(vm.MovePages([vm.Pages[2]], vm.Pages[2], after: true));
        Assert.False(vm.MovePages([vm.Pages[2]], vm.Pages[1], after: true)); // zaten orada / already there
        Assert.False(vm.CanUndo);
        Assert.False(vm.IsDocumentDirty && vm.UndoDepth > 0);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Selected_pages_move_together_to_start_end_and_one_step()
    {
        var vm = Demo();
        vm.ActivatePage(vm.Pages[4], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[6], toggle: true, extend: false); // 5 ve 7 / pages 5 and 7

        vm.MoveToStartCommand.Execute(null);
        Assert.Equal("5,7,1,2,3,4,6,8,9,10", Order(vm));
        vm.MoveForwardCommand.Execute(null);
        Assert.Equal("1,5,7,2,3,4,6,8,9,10", Order(vm));
        vm.MoveBackwardCommand.Execute(null);
        Assert.Equal("5,7,1,2,3,4,6,8,9,10", Order(vm));
        vm.MoveToEndCommand.Execute(null);
        Assert.Equal("1,2,3,4,6,8,9,10,5,7", Order(vm));
        Assert.Equal(2, vm.SelectedPages.Count);
        Assert.Equal(Enumerable.Range(1, 10), vm.Pages.Select(p => p.Number));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Dragging_a_selected_page_moves_the_selection_and_an_unselected_page_moves_alone()
    {
        var vm = Demo();
        vm.ActivatePage(vm.Pages[0], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[1], toggle: true, extend: false);

        Assert.True(vm.DropPages(vm.Pages[1], vm.Pages[9], after: true));
        Assert.Equal("3,4,5,6,7,8,9,10,1,2", Order(vm));
        Assert.Same(vm.Groups[^1], vm.Pages[^1].Group);

        vm.SelectedPages.Clear();
        Assert.True(vm.DropPages(vm.Pages[0], vm.Pages[2], after: false));
        Assert.Equal("4,3,5,6,7,8,9,10,1,2", Order(vm));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Drop_marker_follows_the_target_and_clears()
    {
        var vm = Demo();
        vm.ShowDropTarget(vm.Pages[2], after: true);
        Assert.True(vm.Pages[2].IsDropAfter);
        vm.ShowDropTarget(vm.Pages[5], after: false);
        Assert.False(vm.Pages[2].IsDropAfter);
        Assert.True(vm.Pages[5].IsDropBefore);
        vm.ShowDropTarget(null, after: false);
        Assert.All(vm.Pages, p => Assert.False(p.IsDropBefore || p.IsDropAfter));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Right_click_outside_the_selection_opens_that_page_and_inside_keeps_the_selection()
    {
        var vm = Demo();
        vm.ActivatePage(vm.Pages[0], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[1], toggle: true, extend: false);

        vm.PrepareContextMenu(vm.Pages[1]);
        Assert.Equal(2, vm.SelectedPages.Count);
        vm.PrepareContextMenu(vm.Pages[6]);
        Assert.Empty(vm.SelectedPages);
        Assert.Same(vm.Pages[6], vm.CurrentPage);
        Assert.Equal([vm.Pages[6]], vm.EditTargets);
        vm.Dispose();
    }

    // ------------------------------------------------------------ Geri al / undo

    [AvaloniaFact]
    public void Undo_and_redo_walk_mixed_steps_and_a_new_edit_clears_redo()
    {
        var vm = Demo();
        vm.ActivatePage(vm.Pages[0], toggle: false, extend: false);
        vm.RotateRightCommand.Execute(null);                     // 1
        vm.MovePages([vm.Pages[0]], vm.Pages[9], after: true);   // 2
        vm.ActivatePage(vm.Pages[0], toggle: false, extend: false);
        vm.DeletePagesCommand.Execute(null);                     // 3
        var afterAll = Order(vm);
        Assert.Equal(3, vm.UndoDepth);

        vm.UndoCommand.Execute(null);
        vm.UndoCommand.Execute(null);
        vm.UndoCommand.Execute(null);
        Assert.Equal("1,2,3,4,5,6,7,8,9,10", Order(vm));
        Assert.Equal(0, vm.Pages[0].Rotation);

        vm.RedoCommand.Execute(null);
        vm.RedoCommand.Execute(null);
        vm.RedoCommand.Execute(null);
        Assert.Equal(afterAll, Order(vm));
        Assert.Equal(90, vm.Pages[^1].Rotation);

        vm.UndoCommand.Execute(null);
        Assert.True(vm.CanRedo);
        vm.RotateLeftCommand.Execute(null);
        Assert.False(vm.CanRedo); // yeni düzenleme yinelemeyi kapatır / a new edit clears redo
        vm.Dispose();
    }

    [AvaloniaFact]
    public void History_is_limited()
    {
        var vm = Demo();
        vm.ActivatePage(vm.Pages[0], toggle: false, extend: false);
        for (var i = 0; i < MainWindowViewModel.MaxHistorySteps + 15; i++)
        {
            vm.RotateRightCommand.Execute(null);
        }

        Assert.Equal(MainWindowViewModel.MaxHistorySteps, vm.UndoDepth);
        vm.Dispose();
    }

    // ------------------------------------------------------------ Bütünlük / integrity

    [AvaloniaFact]
    public void A_failing_multi_page_operation_leaves_the_document_untouched()
    {
        var vm = Demo();
        vm.SelectAllCommand.Execute(null);
        var before = Order(vm);
        vm.EditFailureInjection = () => throw new IOException("simülasyon hatası");

        Assert.False(vm.MovePages(vm.Pages.Skip(5).ToList(), vm.Pages[0], after: false));
        Assert.False(vm.RotatePages(vm.Pages.ToList(), 1));
        Assert.False(vm.DeletePages(vm.Pages.ToList()));

        Assert.Equal(before, Order(vm));
        Assert.Equal("1:3|2:4|3:3", Groups(vm));
        Assert.All(vm.Pages, p => Assert.Equal(0, p.Rotation));
        Assert.Equal(Enumerable.Range(1, 10), vm.Pages.Select(p => p.Number));
        Assert.False(vm.CanUndo);
        Assert.Equal("İşlem uygulanamadı", vm.ScanMessageTitle);
        Assert.True(vm.IsScanMessageError);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Editing_is_blocked_while_a_scan_is_running()
    {
        var vm = Demo();
        vm.SelectAllCommand.Execute(null);
        vm.SetScanInProgress(true);

        Assert.False(vm.RotateRightCommand.CanExecute(null));
        Assert.False(vm.DeletePagesCommand.CanExecute(null));
        Assert.False(vm.MoveToStartCommand.CanExecute(null));
        Assert.False(vm.UndoCommand.CanExecute(null));
        Assert.False(vm.RotatePages(vm.Pages.ToList(), 1));
        Assert.False(vm.DeletePages(vm.Pages.ToList()));
        Assert.Equal(10, vm.Pages.Count);

        vm.SetScanInProgress(false);
        Assert.True(vm.DeletePagesCommand.CanExecute(null));
        vm.Dispose();
    }

    // ------------------------------------------------------------ Gerçek dosyalar / real files

    [AvaloniaFact]
    public async Task Deleted_page_files_stay_while_undoable_and_go_when_the_history_closes()
    {
        var (vm, _, deleted) = await Scanned();
        var victim = vm.Pages[1];
        Assert.True(vm.DeletePages([victim]));
        Assert.Empty(deleted); // geri alınabilir: dosya duruyor / undoable: the file stays
        Assert.True(File.Exists(victim.ImagePath));

        vm.UndoCommand.Execute(null);
        vm.RedoCommand.Execute(null);
        Assert.Empty(deleted);

        // Yeni tarama geçmişi kapatır: yalnızca silinmiş sayfanın dosyası gider, önceki taramalar korunur
        await vm.StartScanAsync();
        Assert.Equal([victim.ImagePath], deleted);
        Assert.False(vm.CanUndo);
        Assert.Equal(5, vm.Pages.Count);
        Assert.Equal(2, vm.Groups.Count);
        Assert.All(vm.Pages, p => Assert.DoesNotContain(p.ImagePath, deleted));
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Closing_the_document_deletes_pages_kept_for_undo_too()
    {
        var (vm, _, deleted) = await Scanned();
        var all = vm.Pages.Select(p => p.ImagePath).ToList();
        vm.DeletePages([vm.Pages[0]]);
        vm.RotatePages([vm.Pages[0]], 1);

        vm.Dispose(); // belge kapanışı / document closed
        Assert.Equal(all.Order(), deleted.Order());
    }

    [AvaloniaFact]
    public async Task Undo_history_disk_budget_drops_the_oldest_steps()
    {
        var (vm, _, deleted) = await Scanned(pagesPerScan: 4);
        var big = vm.Pages[0];
        Assert.True(big.FileBytes > 0);
        vm.DeletePages([big]);
        Assert.Empty(deleted);

        // Bütçe aşılırsa en eski adım düşer ve dosya silinir (sınır burada yapay olarak aşılır)
        var field = typeof(PageItemViewModel).GetField("_fileBytes",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        field.SetValue(big, MainWindowViewModel.MaxRetainedDeletedBytes + 1);
        vm.RotatePages([vm.Pages[0]], 1);
        Assert.Equal([big.ImagePath], deleted);
        Assert.Equal(1, vm.UndoDepth);
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task Edited_document_accepts_new_scans_in_a_new_group()
    {
        var (vm, _, _) = await Scanned(pagesPerScan: 3, scans: 2);
        vm.MovePages([vm.Pages[5]], vm.Pages[0], after: false);
        vm.RotatePages([vm.Pages[0]], 1);
        vm.DeletePages([vm.Pages[2]]);
        Assert.Equal("1:3|2:2", Groups(vm));

        await vm.StartScanAsync();
        Assert.Equal("1:3|2:2|3:3", Groups(vm));
        Assert.Equal(8, vm.Pages.Count);
        Assert.Equal(90, vm.Pages[0].Rotation);
        Assert.Equal(Enumerable.Range(1, 8), vm.Pages.Select(p => p.Number));
        Assert.True(vm.IsDocumentDirty);
        vm.Dispose();
    }

    // ------------------------------------------------------------ Performans / performance

    [AvaloniaTheory]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(250)]
    public void Large_documents_edit_quickly(int count)
    {
        var vm = Demo(count, [count / 2, count - (count / 2)]);
        var times = new Dictionary<string, long>();
        void Measure(string name, Action action)
        {
            var watch = Stopwatch.StartNew();
            action();
            times[name] = watch.ElapsedMilliseconds;
        }

        Measure("tümünü seç", () => vm.SelectAllCommand.Execute(null));
        Measure("tümünü döndür", () => vm.RotateRightCommand.Execute(null));
        Measure("yarısını taşı", () => vm.MovePages(vm.Pages.Skip(count / 2).ToList(), vm.Pages[0], after: false));
        Measure("geri al", () => vm.UndoCommand.Execute(null));
        Measure("yinele", () => vm.RedoCommand.Execute(null));
        Measure("tümünü sil", () => vm.DeletePages(vm.Pages.ToList()));
        Measure("silmeyi geri al", () => vm.UndoCommand.Execute(null));

        Assert.Equal(count, vm.Pages.Count);
        Assert.All(times, t => Assert.True(t.Value < 2000, $"{count} sayfa, {t.Key}: {t.Value} ms"));
        File.AppendAllText(Path.Combine(Path.GetTempPath(), "bilgescan-p003-performans.txt"),
            $"{count} sayfa: {string.Join(", ", times.Select(t => $"{t.Key} {t.Value} ms"))}{Environment.NewLine}");
        vm.Dispose();
    }
}
