using Avalonia.Headless.XUnit;
using BilgeScan.App.Services;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Documents;

/// <summary>P006 oturum kurtarma arayüz akışı (SİMÜLASYON günlük; gerçek dosya sistemi testleri SessionRecoveryTests'te).</summary>
public class RecoveryFlowTests
{
    private sealed class FakeJournal : ISessionJournal
    {
        public List<SessionSnapshot> Written { get; } = [];
        public bool WriteSucceeds { get; set; } = true;
        public List<RecoverableSession> Found { get; } = [];
        public RecoveredDocument? Document { get; set; }
        public List<string> Discarded { get; } = [];

        public bool Write(SessionSnapshot snapshot)
        {
            if (WriteSucceeds)
            {
                Written.Add(snapshot);
            }

            return WriteSucceeds;
        }

        public IReadOnlyList<RecoverableSession> FindRecoverable() => Found;

        public RecoveredDocument? Adopt(RecoverableSession session)
        {
            Found.Remove(session);
            return Document;
        }

        public void Discard(RecoverableSession session)
        {
            Discarded.Add(session.Id);
            Found.Remove(session);
        }
    }

    private static (MainWindowViewModel Vm, FakeJournal Journal) Create()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var journal = new FakeJournal();
        var (vm, _) = TestHelpers.CreateViewModel(AppSettings.Default with { HasCompletedOnboarding = true },
            showWelcome: false, documents: fake.Services with { Journal = journal });
        return (vm, journal);
    }

    private static RecoveredDocument TwoGroupDocument(int pages)
    {
        var files = TestHelpers.CreateDemoPages(pages);
        return new RecoveredDocument(
            [new SessionGroupEntry(1, null), new SessionGroupEntry(2, "belge.pdf")],
            [.. files.Select((f, i) => new RecoveredPage(f, 0, 0, 300, i == 1 ? 90 : 0, null, i < 2 ? 1 : 2, i == 0))]);
    }

    [AvaloniaFact]
    public void Nothing_is_asked_when_there_is_nothing_to_recover()
    {
        var (vm, _) = Create();
        using var lifetime = vm;
        vm.CheckRecovery();
        Assert.False(vm.IsRecoveryOpen);
    }

    [AvaloniaFact]
    public async Task Recover_rebuilds_pages_groups_rotation_and_separators_and_marks_the_document_unsaved()
    {
        var (vm, journal) = Create();
        using var lifetime = vm;
        journal.Found.Add(new RecoverableSession("a", "/x/a", 3, DateTime.UtcNow));
        journal.Document = TwoGroupDocument(3);
        vm.CheckRecovery();
        Assert.True(vm.IsRecoveryOpen);
        Assert.True(vm.IsAnyDialogOpen);
        Assert.Contains("3 sayfa", vm.RecoveryBodyText, StringComparison.Ordinal);

        await vm.RecoverDocumentCommand.ExecuteAsync(null);

        Assert.False(vm.IsRecoveryOpen);
        Assert.Equal(3, vm.Pages.Count);
        Assert.Equal([0, 90, 0], vm.Pages.Select(p => p.Rotation));
        Assert.Equal([1, 1, 2], vm.Pages.Select(p => p.Group!.Number));
        Assert.True(vm.Pages[0].HasSeparatorAfter);
        Assert.Equal(2, vm.Groups.Count);
        Assert.True(vm.IsDocumentDirty); // kurtarılan belge hâlâ kaydedilmedi
        Assert.False(vm.IsWelcomeVisible);
        Assert.All(vm.Pages, p => Assert.True(p.PixelWidth > 0 && p.PixelHeight > 0)); // boyutlar dosyadan okundu
    }

    [AvaloniaFact]
    public void The_recovery_dialog_is_actually_shown_by_the_dialog_layer()
    {
        // Gerçek uygulamada yakalanan hata: IsRecoveryOpen değişince katmanı gösteren IsAnyDialogOpen/IsConfirmOpen bildirilmiyordu.
        var (vm, journal) = Create();
        using var lifetime = vm;
        journal.Found.Add(new RecoverableSession("a", "/x/a", 5, DateTime.UtcNow));
        var changed = new List<string>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? string.Empty);

        vm.CheckRecovery();

        Assert.True(vm.IsConfirmOpen);
        Assert.True(vm.IsAnyDialogOpen);
        Assert.Contains(nameof(MainWindowViewModel.IsConfirmOpen), changed);
        Assert.Contains(nameof(MainWindowViewModel.IsAnyDialogOpen), changed);
    }

    [AvaloniaFact]
    public void Delete_needs_two_explicit_clicks_and_later_deletes_nothing()
    {
        var (vm, journal) = Create();
        using var lifetime = vm;
        journal.Found.Add(new RecoverableSession("a", "/x/a", 5, DateTime.UtcNow));
        vm.CheckRecovery();

        vm.DeleteRecoveryCommand.Execute(null); // 1. tıklama yalnızca onay ister
        Assert.True(vm.IsRecoveryDeleteArmed);
        Assert.Empty(journal.Discarded);
        vm.LaterRecoveryCommand.Execute(null); // geri dön: silme iptal, kutu açık
        Assert.False(vm.IsRecoveryDeleteArmed);
        Assert.True(vm.IsRecoveryOpen);

        vm.EscapeCommand.Execute(null); // Esc = şimdi değil
        Assert.False(vm.IsRecoveryOpen);
        Assert.Empty(journal.Discarded);

        vm.CheckRecovery();
        vm.DeleteRecoveryCommand.Execute(null);
        vm.DeleteRecoveryCommand.Execute(null);
        Assert.Equal(["a"], journal.Discarded);
        Assert.False(vm.IsRecoveryOpen);
    }

    [AvaloniaFact]
    public async Task The_journal_writes_only_when_the_document_changed_and_retries_after_a_failed_write()
    {
        var (vm, journal) = Create();
        using var lifetime = vm;
        journal.Found.Add(new RecoverableSession("a", "/x/a", 3, DateTime.UtcNow));
        journal.Document = TwoGroupDocument(3);
        vm.CheckRecovery();
        await vm.RecoverDocumentCommand.ExecuteAsync(null);
        var first = Assert.Single(journal.Written); // kurtarma bitince yeni oturuma hemen yazılır
        Assert.False(first.Saved);
        Assert.Equal([0, 90, 0], first.Pages.Select(p => p.Rotation));
        Assert.Equal(["demo-page-1.png", "demo-page-2.png", "demo-page-3.png"], first.Pages.Select(p => p.File));

        vm.FlushJournal(); // değişiklik yok
        Assert.Single(journal.Written);

        vm.Pages[2].Rotate(1);
        journal.WriteSucceeds = false; // disk dolu
        vm.FlushJournal();
        Assert.Single(journal.Written);
        journal.WriteSucceeds = true; // yer açıldı: aynı değişiklik yeniden denenir
        vm.FlushJournal();
        Assert.Equal(2, journal.Written.Count);
        Assert.Equal(90, journal.Written[1].Pages[2].Rotation);
    }

    [AvaloniaFact]
    public async Task Unreadable_files_are_skipped_but_never_deleted()
    {
        var (vm, journal) = Create();
        using var lifetime = vm;
        var bad = Path.Combine(FakeDocumentServices.NewDir(), "sayfa-00001.jpg");
        File.WriteAllBytes(bad, [1, 2, 3]); // geçerli görüntü değil
        var good = TestHelpers.CreateDemoPages(1)[0];
        journal.Found.Add(new RecoverableSession("a", "/x/a", 2, DateTime.UtcNow));
        journal.Document = new RecoveredDocument([new SessionGroupEntry(1, null)],
            [new RecoveredPage(bad, 0, 0, 300, 0, null, 1, false), new RecoveredPage(good, 0, 0, 300, 0, null, 1, false)]);
        vm.CheckRecovery();

        await vm.RecoverDocumentCommand.ExecuteAsync(null);

        Assert.Single(vm.Pages);
        Assert.True(File.Exists(bad));
    }

    [AvaloniaFact]
    public async Task Journal_timer_writes_changed_pages_and_stops_on_dispose()
    {
        var (vm, journal) = Create();
        using var lifetime = vm;
        journal.Found.Add(new RecoverableSession("a", "/x/a", 3, DateTime.UtcNow));
        journal.Document = TwoGroupDocument(3);
        vm.CheckRecovery();
        Assert.True(vm.IsJournalRunning);
        await vm.RecoverDocumentCommand.ExecuteAsync(null);
        Assert.Single(journal.Written);

        vm.Pages[2].Rotate(1);
        // Exercise the real dispatcher timer, not a manual FlushJournal call.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (journal.Written.Count < 2 && watch.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(25);
        }

        Assert.Equal(2, journal.Written.Count);
        Assert.Equal(90, journal.Written[1].Pages[2].Rotation);
        vm.Dispose();
        Assert.False(vm.IsJournalRunning);
        vm.CheckRecovery();
        Assert.False(vm.IsJournalRunning);
        vm.FlushJournal();
        Assert.Equal(2, journal.Written.Count);
    }
}
