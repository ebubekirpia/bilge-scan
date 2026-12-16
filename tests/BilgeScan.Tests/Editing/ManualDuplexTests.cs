using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Editing;

/// <summary>
/// P018C1 elle çift taraflı (duplex) birleştirme: eşit sayım kuralı, önizleme/vazgeç, normal/ters arka sırası,
/// isteğe bağlı 180° arka döndürme, geri al/yinele, ilişkisiz gruplar, özgün bağlantı/kurtarma sırası ve otomatik
/// kaydetmenin tetiklenmemesi.
/// Manual duplex assembly: equal-count rule, preview/cancel, normal/reversed back order, optional 180° back
/// rotation, undo/redo, unrelated groups, original link/recovery order, and no autosave triggered.
/// </summary>
public class ManualDuplexTests
{
    private static MainWindowViewModel Demo(int count, int[] groups)
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel();
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(count), groups);
        return vm;
    }

    /// <summary>Belgedeki sayfaların kaynak dosya sırası (demo sayfa numarası) / source file order of the pages.</summary>
    private static string Order(MainWindowViewModel vm) =>
        string.Join(",", vm.Pages.Select(p => Path.GetFileNameWithoutExtension(p.ImagePath).Split('-')[^1]));

    [AvaloniaFact]
    public void One_plus_one_interleaves_the_two_single_page_groups()
    {
        var vm = Demo(2, [1, 1]);
        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0];
        vm.DuplexBackSource = vm.DuplexSourceOptions[1];

        Assert.True(vm.CanApplyManualDuplex);
        vm.ApplyManualDuplexCommand.Execute(null);

        Assert.Equal("1,2", Order(vm));
        Assert.Single(vm.Groups); // tek grup altında birleşti / merged into one group
        Assert.Equal(2, vm.Groups[0].Pages.Count);
        Assert.False(vm.IsManualDuplexOpen);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Three_plus_three_in_normal_order_interleaves_front_back_front_back()
    {
        var vm = Demo(6, [3, 3]);
        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0];
        vm.DuplexBackSource = vm.DuplexSourceOptions[1];
        vm.DuplexReverseBackOrder = false;

        Assert.Equal(["1 · ön", "4 · arka", "2 · ön", "5 · arka", "3 · ön", "6 · arka"], vm.DuplexPreviewLabels);
        vm.ApplyManualDuplexCommand.Execute(null);

        Assert.Equal("1,4,2,5,3,6", Order(vm));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Three_plus_three_reversed_pairs_fronts_with_backs_in_reverse_order()
    {
        var vm = Demo(6, [3, 3]);
        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0];
        vm.DuplexBackSource = vm.DuplexSourceOptions[1];
        vm.DuplexReverseBackOrder = true;

        Assert.Equal(["1 · ön", "6 · arka", "2 · ön", "5 · arka", "3 · ön", "4 · arka"], vm.DuplexPreviewLabels);
        vm.ApplyManualDuplexCommand.Execute(null);

        Assert.Equal("1,6,2,5,3,4", Order(vm));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Rotating_the_backs_180_degrees_rotates_only_the_back_pages_non_destructively()
    {
        var vm = Demo(6, [3, 3]);
        var backBytes = vm.Pages.Skip(3).Select(p => File.ReadAllBytes(p.ImagePath)).ToList();
        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0];
        vm.DuplexBackSource = vm.DuplexSourceOptions[1];
        vm.DuplexRotateBack180 = true;

        Assert.Equal("4 · arka · 180°", vm.DuplexPreviewLabels[1]);
        vm.ApplyManualDuplexCommand.Execute(null);

        var fronts = vm.Pages.Where((_, i) => i % 2 == 0).ToList();
        var backs = vm.Pages.Where((_, i) => i % 2 == 1).ToList();
        Assert.All(fronts, p => Assert.Equal(0, p.Rotation));
        Assert.All(backs, p => Assert.Equal(180, p.Rotation));

        // Dosyalar değişmedi (tahribatsız) / the files themselves are untouched
        for (var i = 0; i < backs.Count; i++)
        {
            Assert.Equal(backBytes[i], File.ReadAllBytes(backs[i].ImagePath));
        }

        vm.Dispose();
    }

    [AvaloniaFact]
    public void Cancel_closes_the_dialog_without_changing_anything()
    {
        var vm = Demo(6, [3, 3]);
        var before = Order(vm);
        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0];
        vm.DuplexBackSource = vm.DuplexSourceOptions[1];
        Assert.NotEmpty(vm.DuplexPreviewLabels);

        vm.CancelManualDuplexCommand.Execute(null);

        Assert.False(vm.IsManualDuplexOpen);
        // Even a stale programmatic command after cancel must not mutate the document.
        vm.ApplyManualDuplexCommand.Execute(null);
        Assert.Equal(before, Order(vm));
        Assert.Equal(2, vm.Groups.Count);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Unequal_counts_are_explained_and_refused()
    {
        var vm = Demo(5, [3, 2]);
        var before = Order(vm);
        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0];
        vm.DuplexBackSource = vm.DuplexSourceOptions[1];

        Assert.True(vm.DuplexHasMismatch);
        Assert.False(vm.CanApplyManualDuplex);
        Assert.Contains("3", vm.DuplexMismatchText, StringComparison.Ordinal);
        Assert.Contains("2", vm.DuplexMismatchText, StringComparison.Ordinal);
        Assert.Empty(vm.DuplexPreviewLabels);

        vm.ApplyManualDuplexCommand.Execute(null); // CanExecute false; the method's own guard also refuses
        Assert.Equal(before, Order(vm));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void A_document_with_only_one_source_cannot_open_the_tool()
    {
        var vm = Demo(3, [3]);
        Assert.False(vm.OpenManualDuplexCommand.CanExecute(null));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Picking_the_same_source_for_fronts_and_backs_is_refused()
    {
        var vm = Demo(6, [3, 3]);
        var before = Order(vm);
        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0];
        vm.DuplexBackSource = vm.DuplexSourceOptions[0];

        Assert.True(vm.DuplexIsSameSource);
        Assert.False(vm.CanApplyManualDuplex);
        Assert.Empty(vm.DuplexPreviewLabels);

        vm.ApplyManualDuplexCommand.Execute(null);
        Assert.Equal(before, Order(vm));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Overlapping_selection_sources_are_refused()
    {
        var vm = Demo(6, [3, 3]);
        var before = Order(vm);
        // Seçim: sayfa 2, 3, 4 — sayısı ön (3) ile eşit ama ilk ikisi 1. grupla (ön) örtüşüyor
        vm.ActivatePage(vm.Pages[1], toggle: false, extend: false);
        vm.ActivatePage(vm.Pages[2], toggle: true, extend: false);
        vm.ActivatePage(vm.Pages[3], toggle: true, extend: false);
        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0]; // 1. grup (sayfa 1,2,3)
        vm.DuplexBackSource = vm.DuplexSourceOptions[^1]; // geçerli seçim (sayfa 2,3,4)

        Assert.False(vm.CanApplyManualDuplex);
        Assert.Empty(vm.DuplexPreviewLabels);

        vm.ApplyManualDuplexCommand.Execute(null);
        Assert.Equal(before, Order(vm));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Unrelated_groups_are_left_untouched()
    {
        var vm = Demo(6, [2, 2, 2]);
        var untouchedGroup = vm.Groups[2];
        var untouchedPages = untouchedGroup.Pages.ToList();
        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0];
        vm.DuplexBackSource = vm.DuplexSourceOptions[1];
        vm.ApplyManualDuplexCommand.Execute(null);

        Assert.Equal(2, vm.Groups.Count); // birleşen grup + dokunulmayan grup
        Assert.Same(untouchedGroup, vm.Groups[1]);
        Assert.Equal(untouchedPages, untouchedGroup.Pages);
        Assert.Equal("1,3,2,4,5,6", Order(vm));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Apply_is_a_single_atomic_step_for_undo_and_redo()
    {
        var vm = Demo(6, [3, 3]);
        var before = Order(vm);
        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0];
        vm.DuplexBackSource = vm.DuplexSourceOptions[1];
        vm.ApplyManualDuplexCommand.Execute(null);
        var after = Order(vm);
        Assert.Equal("1,4,2,5,3,6", after);

        Assert.True(vm.UndoCommand.CanExecute(null));
        vm.UndoCommand.Execute(null);
        Assert.Equal(before, Order(vm));
        Assert.Equal(2, vm.Groups.Count);

        vm.RedoCommand.Execute(null);
        Assert.Equal(after, Order(vm));
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Pages_keep_their_identity_and_metadata_after_assembly()
    {
        var vm = Demo(6, [3, 3]);
        var front1 = vm.Pages[0];
        var back1 = vm.Pages[3];
        var frontPath = front1.ImagePath;
        var backPath = back1.ImagePath;
        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0];
        vm.DuplexBackSource = vm.DuplexSourceOptions[1];
        vm.ApplyManualDuplexCommand.Execute(null);

        Assert.Same(front1, vm.Pages[0]); // aynı sayfa nesnesi, kopyalanmadı/rasterize edilmedi
        Assert.Same(back1, vm.Pages[1]);
        Assert.Equal(frontPath, vm.Pages[0].ImagePath); // özgün dosya bağlantısı korundu
        Assert.Equal(backPath, vm.Pages[1].ImagePath);
        Assert.Equal(150, vm.Pages[0].Dpi); // meta veri değişmedi
        Assert.Equal(0, vm.Pages[0].Rotation);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void The_recovery_snapshot_reflects_the_final_assembled_order()
    {
        var vm = Demo(6, [3, 3]);
        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0];
        vm.DuplexBackSource = vm.DuplexSourceOptions[1];
        vm.ApplyManualDuplexCommand.Execute(null);

        Assert.Equal("1,4,2,5,3,6", Order(vm));
        var snapshot = vm.BuildSnapshot();
        var snapshotOrder = string.Join(",", snapshot.Pages.Select(p => p.File.Split('-')[^1].Split('.')[0]));
        Assert.Equal(Order(vm), snapshotOrder);
        vm.Dispose();
    }

    [AvaloniaFact]
    public void Applying_never_exports_enhances_or_autosaves_anything()
    {
        var fake = new FakeDocumentServices();
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var (vm, _) = TestHelpers.CreateViewModel(documents: fake.Services);
        vm.LoadDemoPages(TestHelpers.CreateDemoPages(6), [3, 3]);

        vm.OpenManualDuplexCommand.Execute(null);
        vm.DuplexFrontSource = vm.DuplexSourceOptions[0];
        vm.DuplexBackSource = vm.DuplexSourceOptions[1];
        vm.ApplyManualDuplexCommand.Execute(null);

        Assert.Equal("1,4,2,5,3,6", Order(vm));
        Assert.Empty(fake.Exporter.PdfCalls);
        Assert.Empty(fake.Exporter.ImageCalls);
        Assert.Empty(fake.Enhancer.Calls);
        Assert.Empty(fake.Deleted);
        vm.Dispose();
    }
}
