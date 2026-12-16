using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.Tests.Infrastructure;

/// <summary>P006 oturum kurtarma: atomik kayıt, sahiplik kilidi, yarım dosyalar, bozuk kayıt, kullanıcı onaysız silmeme (gerçek dosya sistemi).</summary>
public class SessionRecoveryTests
{
    private static string NewRoot() => Path.Combine(Path.GetTempPath(), "bilgescan-recovery-" + Guid.NewGuid().ToString("N"));

    private static SessionSnapshot Snapshot(IEnumerable<string> files, bool saved = false) => new(
        SessionSnapshot.CurrentVersion, saved, [new SessionGroupEntry(1, null), new SessionGroupEntry(2, "belge.pdf")],
        [.. files.Select((f, i) => new SessionPageEntry(f, 100, 200, 300, i * 90 % 360, null, i < 2 ? 1 : 2, i == 1))]);

    /// <summary>Çökme benzetimi: oturum klasörünü, kilidi tutan süreç yokmuş gibi ayrı bir kopyaya alır.</summary>
    private static string Crash(SessionPageStore store, string root)
    {
        var copy = Path.Combine(root, "19990101-000000-crash" + Guid.NewGuid().ToString("N")[..4]);
        Directory.CreateDirectory(copy);
        foreach (var file in Directory.GetFiles(store.SessionDirectory))
        {
            if (Path.GetFileName(file) != SessionPageStore.LockName)
            {
                File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
            }
        }

        return copy;
    }

    private static string AddPage(SessionPageStore store, byte value = 1) =>
        store.WriteAtomically("jpg", t => File.WriteAllBytes(t, [value, value, value]));

    [Fact]
    public void The_manifest_is_written_atomically_and_round_trips_order_groups_rotation_and_separators()
    {
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var files = new[] { AddPage(store), AddPage(store), AddPage(store) }.Select(Path.GetFileName).ToArray()!;
        Assert.True(store.Write(Snapshot(files!)));
        Assert.DoesNotContain(Directory.GetFiles(store.SessionDirectory), f => f.EndsWith(".yaziliyor", StringComparison.Ordinal));

        var crashed = Crash(store, root);
        var found = Assert.Single(new SessionPageStore(NewRoot()).FindRecoverable().Concat(
            new SessionPageStore(root).FindRecoverable()));
        Assert.Equal(3, found.PageCount);
        Assert.Equal(crashed, found.Directory);

        using var next = new SessionPageStore(root);
        var doc = next.Adopt(found)!;
        Assert.Equal([0, 90, 180], doc.Pages.Select(p => p.Rotation));
        Assert.Equal([1, 1, 2], doc.Pages.Select(p => p.Group));
        Assert.Equal([false, true, false], doc.Pages.Select(p => p.SeparatorAfter));
        Assert.Equal("belge.pdf", doc.Groups[1].Label);
        Assert.All(doc.Pages, p => Assert.StartsWith(next.SessionDirectory, p.ImagePath, StringComparison.Ordinal));
        Assert.False(Directory.Exists(crashed)); // devralınan eski klasör temizlendi
    }

    [Fact]
    public void A_crash_during_or_right_after_adoption_keeps_order_groups_and_rotation_without_waiting_for_the_next_journal_write()
    {
        var root = NewRoot();
        using var first = new SessionPageStore(root);
        var files = new[] { AddPage(first, 1), AddPage(first, 2), AddPage(first, 3) }.Select(Path.GetFileName).ToArray();
        first.Write(Snapshot(files!));
        var crashed = Crash(first, root);

        using var second = new SessionPageStore(root);
        var doc = second.Adopt(Assert.Single(second.FindRecoverable()))!;
        Assert.Equal(3, doc.Pages.Count);

        // Uygulama burada çöktü (arayüz henüz kayıt yazmadı): devralan oturumun kaydı sayfaları sırasıyla taşıyor olmalı
        var afterCrash = Crash(second, root);
        using var third = new SessionPageStore(root);
        var found = Assert.Single(third.FindRecoverable(), r => r.Directory == afterCrash);
        var again = third.Adopt(found)!;
        Assert.Equal([0, 90, 180], again.Pages.Select(p => p.Rotation));
        Assert.Equal([1, 1, 2], again.Pages.Select(p => p.Group));
        Assert.Equal("belge.pdf", again.Groups[1].Label);
    }

    [Fact]
    public void A_second_adoption_preserves_both_documents_in_the_manifest_before_returning()
    {
        var root = NewRoot();
        using var first = new SessionPageStore(root);
        using var second = new SessionPageStore(root);
        Assert.True(first.Write(Snapshot([Path.GetFileName(AddPage(first, 1))!])));
        Assert.True(second.Write(Snapshot([Path.GetFileName(AddPage(second, 2))!])));
        var firstCrash = Crash(first, root);
        var secondCrash = Crash(second, root);
        using var target = new SessionPageStore(root);
        Assert.NotNull(target.Adopt(Assert.Single(target.FindRecoverable(), s => s.Directory == firstCrash)));
        Assert.NotNull(target.Adopt(Assert.Single(target.FindRecoverable(), s => s.Directory == secondCrash)));
        Assert.False(Directory.Exists(firstCrash));
        Assert.False(Directory.Exists(secondCrash));

        var interrupted = Crash(target, root);
        using var next = new SessionPageStore(root);
        var recovered = next.Adopt(Assert.Single(next.FindRecoverable(), s => s.Directory == interrupted))!;
        Assert.Equal(2, recovered.Pages.Count);
        Assert.Equal(new byte[] { 1, 2 }, recovered.Pages.Select(p => File.ReadAllBytes(p.ImagePath)[0]).ToArray());
        Assert.NotEqual(recovered.Pages[0].Group, recovered.Pages[1].Group);
    }

    [Fact]
    public void Two_processes_cannot_adopt_the_same_leftover_and_the_loser_changes_nothing()
    {
        var root = NewRoot();
        using var first = new SessionPageStore(root);
        var file = Path.GetFileName(AddPage(first))!;
        first.Write(Snapshot([file]));
        var crashed = Crash(first, root);

        using var other = new SessionPageStore(root);
        var found = Assert.Single(other.FindRecoverable());
        using (new FileStream(Path.Combine(crashed, SessionPageStore.LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Null(other.Adopt(found)); // başka süreç devralıyor
            Assert.True(File.Exists(Path.Combine(crashed, file)));
        }

        Assert.NotNull(other.Adopt(found)); // kilit bırakılınca devralınabilir
    }

    [Fact]
    public void A_running_session_of_another_process_is_never_offered_cleaned_adopted_or_discarded()
    {
        var root = NewRoot();
        using var running = new SessionPageStore(root);
        var file = Path.GetFileName(AddPage(running))!;
        running.Write(Snapshot([file]));

        using var second = new SessionPageStore(root);
        Assert.Empty(second.FindRecoverable());
        Assert.Equal(0, second.CleanupOrphans());
        Assert.True(File.Exists(Path.Combine(running.SessionDirectory, file)));

        var fake = new RecoverableSession("x", running.SessionDirectory, 1, DateTime.UtcNow);
        Assert.Null(second.Adopt(fake));
        second.Discard(fake);
        Assert.True(Directory.Exists(running.SessionDirectory));
    }

    [Fact]
    public void Unfinished_partial_files_never_count_as_pages_and_a_corrupt_manifest_still_recovers_finished_pages()
    {
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        AddPage(store, 1);
        AddPage(store, 2);
        File.WriteAllBytes(Path.Combine(store.SessionDirectory, "sayfa-00003.jpg.yaziliyor"), [9]);
        File.WriteAllText(Path.Combine(store.SessionDirectory, SessionPageStore.ManifestName), "{ bozuk ");
        var crashed = Crash(store, root);

        var found = Assert.Single(new SessionPageStore(root).FindRecoverable());
        Assert.Equal(2, found.PageCount); // yalnızca tamamlanmış iki dosya
        Assert.Equal(crashed, found.Directory);
    }

    [Fact]
    public void Pages_written_after_the_last_manifest_are_added_but_deleted_older_ones_do_not_come_back()
    {
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var kept = Path.GetFileName(AddPage(store, 1))!;
        var deleted = AddPage(store, 2); // belgeden silinmiş (geri alma geçmişinde kalmış) sayfa
        store.Write(Snapshot([kept]));
        File.SetLastWriteTimeUtc(deleted, DateTime.UtcNow.AddMinutes(-5));
        File.SetLastWriteTimeUtc(Path.Combine(store.SessionDirectory, SessionPageStore.ManifestName), DateTime.UtcNow.AddMinutes(-1));
        var late = AddPage(store, 3); // kayıttan sonra tarandı
        var crashed = Crash(store, root);
        File.SetLastWriteTimeUtc(Path.Combine(crashed, Path.GetFileName(deleted)), DateTime.UtcNow.AddMinutes(-5));

        var found = Assert.Single(new SessionPageStore(root).FindRecoverable());
        using var next = new SessionPageStore(root);
        var doc = next.Adopt(found)!;
        Assert.Equal(2, doc.Pages.Count);
        Assert.Contains(doc.Pages, p => File.ReadAllBytes(p.ImagePath)[0] == 3);
        Assert.DoesNotContain(doc.Pages, p => File.ReadAllBytes(p.ImagePath)[0] == 2);
        Assert.NotEqual(late, doc.Pages[0].ImagePath);
    }

    [Fact]
    public void Recoverable_documents_are_never_deleted_automatically_but_saved_and_empty_leftovers_are()
    {
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var file = Path.GetFileName(AddPage(store))!;
        store.Write(Snapshot([file]));
        var recoverable = Crash(store, root);
        Directory.SetLastWriteTimeUtc(recoverable, DateTime.UtcNow.AddDays(-90)); // çok eski olsa bile

        var savedStore = new SessionPageStore(root);
        var savedFile = Path.GetFileName(AddPage(savedStore))!;
        savedStore.Write(Snapshot([savedFile], saved: true));
        var saved = Crash(savedStore, root);
        var empty = Directory.CreateDirectory(Path.Combine(root, "19990101-000000-empty00")).FullName;
        Directory.SetLastWriteTimeUtc(empty, DateTime.UtcNow.AddDays(-30));

        using var cleaner = new SessionPageStore(root);
        cleaner.CleanupOrphans();
        Assert.True(Directory.Exists(recoverable));
        Assert.False(Directory.Exists(saved));
        Assert.False(Directory.Exists(empty));
        Assert.DoesNotContain(cleaner.FindRecoverable(), r => r.Directory == saved);
        Assert.Single(cleaner.FindRecoverable(), r => r.Directory == recoverable);
    }

    [Fact]
    public void An_old_record_without_the_original_field_still_recovers_normally()
    {
        // Geriye dönük uyumluluk: P018A-R1 öncesi kayıtlarda OriginalFile alanı hiç yoktu (varsayılan null).
        // Backward compatibility: pre-R1 records never had the OriginalFile field (defaults to null).
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var file = Path.GetFileName(AddPage(store))!;
        var oldStyle = new SessionPageEntry(file, 100, 200, 300, 0, null, 1, false); // alan yok, 0/null varsayılan
        store.Write(new SessionSnapshot(SessionSnapshot.CurrentVersion, false, [new SessionGroupEntry(1, null)], [oldStyle]));
        var crashed = Crash(store, root);

        using var next = new SessionPageStore(root);
        var doc = next.Adopt(Assert.Single(next.FindRecoverable()))!;
        var page = Assert.Single(doc.Pages);
        Assert.Null(page.OriginalImagePath);
        Assert.False(Directory.Exists(crashed));
    }

    [Fact]
    public void The_original_raw_file_of_an_auto_corrected_page_travels_with_it_through_adoption_and_is_not_duplicated()
    {
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var raw = Path.GetFileName(AddPage(store, 1))!;
        var corrected = Path.GetFileName(AddPage(store, 2))!;
        var entry = new SessionPageEntry(corrected, 100, 200, 300, 0, null, 1, false, OriginalFile: raw,
            OriginalPixelWidth: 90, OriginalPixelHeight: 190, OriginalDpi: 300);
        store.Write(new SessionSnapshot(SessionSnapshot.CurrentVersion, false, [new SessionGroupEntry(1, null)], [entry]));
        var crashed = Crash(store, root);

        using var next = new SessionPageStore(root);
        var doc = next.Adopt(Assert.Single(next.FindRecoverable()))!;

        // Yalnızca BİR sayfa kurtarılır (özgün dosya, bozuk/geriye dönümlü tarayıcıda ayrı bir sayfa olarak
        // yeniden eklenmez) / exactly one page comes back — the raw file is never re-adopted as a bogus extra page
        var page = Assert.Single(doc.Pages);
        Assert.Equal(90, page.OriginalPixelWidth);
        Assert.NotNull(page.OriginalImagePath);
        Assert.True(File.Exists(page.OriginalImagePath));
        Assert.StartsWith(next.SessionDirectory, page.OriginalImagePath!, StringComparison.Ordinal);
        Assert.NotEqual(page.ImagePath, page.OriginalImagePath);
        Assert.False(Directory.Exists(crashed));
    }

    [Fact]
    public void A_missing_original_file_degrades_gracefully_instead_of_losing_the_page()
    {
        // Özgün dosya zaten yoksa (başka bir şekilde kaybolmuş): sayfanın kendisi yine kurtarılır, yalnızca özgün
        // başvurusu düşer / if the original file is already gone, the page itself still recovers (link just drops).
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var corrected = Path.GetFileName(AddPage(store, 2))!;
        var entry = new SessionPageEntry(corrected, 100, 200, 300, 0, null, 1, false, OriginalFile: "sayfa-09999.jpg");
        store.Write(new SessionSnapshot(SessionSnapshot.CurrentVersion, false, [new SessionGroupEntry(1, null)], [entry]));
        var crashed = Crash(store, root);

        using var next = new SessionPageStore(root);
        var doc = next.Adopt(Assert.Single(next.FindRecoverable()))!;
        var page = Assert.Single(doc.Pages);
        Assert.Null(page.OriginalImagePath);
        Assert.True(File.Exists(page.ImagePath));
        Assert.False(Directory.Exists(crashed));
    }

    // ------------------------------------------------------------ P018A-R2: akıllı tarama çökme güvenliği

    [Fact]
    public void An_auto_correction_file_written_before_the_manifest_commits_never_counts_as_a_second_phantom_page()
    {
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var raw = Path.GetFileName(AddPage(store, 1))!;
        store.Write(Snapshot([raw])); // kayıt yalnızca ham sayfayı anıyor

        // Düzeltme üretildi ama kayıt henüz güncellenmedi — tam bu noktada çökme benzetimi (SİMÜLASYON)
        var correction = store.WriteAutoCorrectionAtomically("jpg", t => File.WriteAllBytes(t, [2, 2, 2]));
        Assert.StartsWith("duzelt-", Path.GetFileName(correction), StringComparison.Ordinal);

        var crashed = Crash(store, root);
        var found = Assert.Single(new SessionPageStore(root).FindRecoverable());
        Assert.Equal(1, found.PageCount); // hayalet ikinci sayfa yok — yalnızca hâlâ kayıttaki ham sayfa
        Assert.Equal(crashed, found.Directory);
    }

    [Fact]
    public void Once_the_manifest_links_an_auto_correction_file_by_name_it_recovers_normally_despite_its_prefix()
    {
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var raw = Path.GetFileName(AddPage(store, 1))!;
        var corrected = Path.GetFileName(store.WriteAutoCorrectionAtomically("jpg", t => File.WriteAllBytes(t, [3, 3, 3])))!;
        var entry = new SessionPageEntry(corrected, 100, 200, 300, 0, null, 1, false, OriginalFile: raw);
        store.Write(new SessionSnapshot(SessionSnapshot.CurrentVersion, false, [new SessionGroupEntry(1, null)], [entry]));
        var crashed = Crash(store, root);

        using var next = new SessionPageStore(root);
        var doc = next.Adopt(Assert.Single(next.FindRecoverable()))!;
        var page = Assert.Single(doc.Pages);
        Assert.NotNull(page.OriginalImagePath);
        Assert.True(File.Exists(page.ImagePath));
        Assert.True(File.Exists(page.OriginalImagePath));
        Assert.False(Directory.Exists(crashed));
    }

    [Fact]
    public void A_missing_corrected_file_recovers_the_raw_page_instead_of_losing_it()
    {
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var raw = Path.GetFileName(AddPage(store, 1))!;

        // Düzeltilmiş dosya hiç yazılmamış/kaybolmuş gibi; kayıt yine de onu (ve hâlâ var olan hamı) anıyor
        var entry = new SessionPageEntry("duzelt-09999.jpg", 50, 60, 150, 90, null, 1, false, OriginalFile: raw,
            OriginalPixelWidth: 100, OriginalPixelHeight: 200, OriginalDpi: 300);
        store.Write(new SessionSnapshot(SessionSnapshot.CurrentVersion, false, [new SessionGroupEntry(1, null)], [entry]));
        var crashed = Crash(store, root);

        using var next = new SessionPageStore(root);
        var doc = next.Adopt(Assert.Single(next.FindRecoverable()))!;
        var page = Assert.Single(doc.Pages);
        Assert.Null(page.OriginalImagePath); // artık kendisi ham; zincir uzamaz
        Assert.True(File.Exists(page.ImagePath));
        Assert.Equal(100, page.PixelWidth);
        Assert.Equal(200, page.PixelHeight);
        Assert.Equal(300, page.Dpi);
        Assert.Equal(90, page.Rotation); // sayfanın kendi döndürmesi korunur
        Assert.False(Directory.Exists(crashed));
    }

    [Fact]
    public void Two_pages_sharing_the_same_original_raw_file_are_adopted_without_duplicating_or_losing_it()
    {
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var raw = Path.GetFileName(AddPage(store, 1))!;
        var correctedA = Path.GetFileName(AddPage(store, 2))!;
        var correctedB = Path.GetFileName(AddPage(store, 3))!;
        var entryA = new SessionPageEntry(correctedA, 100, 200, 300, 0, null, 1, false, OriginalFile: raw);
        var entryB = new SessionPageEntry(correctedB, 100, 200, 300, 0, null, 1, false, OriginalFile: raw);
        store.Write(new SessionSnapshot(SessionSnapshot.CurrentVersion, false, [new SessionGroupEntry(1, null)], [entryA, entryB]));
        var crashed = Crash(store, root);

        using var next = new SessionPageStore(root);
        var doc = next.Adopt(Assert.Single(next.FindRecoverable()))!;
        Assert.Equal(2, doc.Pages.Count);
        Assert.Equal(doc.Pages[0].OriginalImagePath, doc.Pages[1].OriginalImagePath); // aynı ham dosyaya işaret eder
        Assert.True(File.Exists(doc.Pages[0].OriginalImagePath));

        // Yalnızca BİR kopya üretildi: paylaşılan ham dosya iki kez kopyalanıp çiftlenmedi
        var copies = Directory.GetFiles(next.SessionDirectory)
            .Where(f => Path.GetExtension(f) is ".jpg" or ".png")
            .Count(f => File.ReadAllBytes(f).SequenceEqual((byte[])[1, 1, 1]));
        Assert.Equal(1, copies);
        Assert.False(Directory.Exists(crashed));
    }

    [Fact]
    public void A_failed_target_manifest_commit_during_adoption_leaves_the_source_intact_and_cleans_up_staged_copies()
    {
        var root = NewRoot();
        using var first = new SessionPageStore(root);
        var files = new[] { AddPage(first, 1), AddPage(first, 2) }.Select(Path.GetFileName).ToArray();
        first.Write(Snapshot(files!));
        var crashed = Crash(first, root);

        using var second = new SessionPageStore(root);
        var found = Assert.Single(second.FindRecoverable());

        // Hedef kayıt yolunu bir klasörle engelle: Write() başarısız olur ama istisna atmaz (disk/yetki hatası benzetimi)
        second.EnsureCreated();
        Directory.CreateDirectory(Path.Combine(second.SessionDirectory, SessionPageStore.ManifestName));

        Assert.Null(second.Adopt(found)); // devralma güvenle durur, kalıcı kayıt taahhüt edilemedi

        Assert.True(Directory.Exists(crashed)); // kaynak klasöre hiç dokunulmadı
        Assert.Equal(2, Directory.GetFiles(crashed).Count(f => Path.GetFileName(f).StartsWith("sayfa-", StringComparison.Ordinal)));

        // Hedefte yarım kalan kopyalar (kayıtta hiç anılmadı) temizlendi; zararsız bir yetim bile bırakılmadı
        Assert.DoesNotContain(Directory.GetFiles(second.SessionDirectory),
            f => Path.GetFileName(f).StartsWith("sayfa-", StringComparison.Ordinal));
    }

    [Fact]
    public void A_manifest_entry_naming_a_traversal_path_is_silently_ignored_not_recovered()
    {
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var entry = new SessionPageEntry("..", 100, 200, 300, 0, null, 1, false);
        store.Write(new SessionSnapshot(SessionSnapshot.CurrentVersion, false, [new SessionGroupEntry(1, null)], [entry]));
        var crashed = Crash(store, root);

        Assert.Empty(new SessionPageStore(root).FindRecoverable()); // ".." hiçbir zaman sayfa sayılmaz
        Assert.True(Directory.Exists(crashed)); // kurtarılabilir olmasa da kaynak klasöre dokunulmadı
        Assert.True(Directory.Exists(root)); // üst klasör (gezinti hedefi) bozulmadı
    }

    [Fact]
    public void A_manifest_path_with_an_existing_local_basename_cannot_alias_that_file()
    {
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var raw = Path.GetFileName(AddPage(store, 1))!;
        var entry = new SessionPageEntry("../" + raw, 100, 200, 300, 0, null, 1, false);
        Assert.True(store.Write(new SessionSnapshot(SessionSnapshot.CurrentVersion, false, [new SessionGroupEntry(1, null)], [entry])));
        var crashed = Crash(store, root);
        Assert.Empty(new SessionPageStore(root).FindRecoverable());
        Assert.True(File.Exists(Path.Combine(crashed, raw)));
    }

    [Fact]
    public void A_symlinked_file_in_an_unmanifested_folder_is_never_treated_as_a_recoverable_page()
    {
        var root = NewRoot();
        var dir = Path.Combine(root, "19990101-000000-takma00");
        Directory.CreateDirectory(dir);
        var target = Path.Combine(Path.GetTempPath(), "bilgescan-takma-hedef-" + Guid.NewGuid().ToString("N") + ".jpg");
        File.WriteAllBytes(target, [9, 9, 9]);
        var link = Path.Combine(dir, "sayfa-00001.jpg");
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return; // Bu ortamda sembolik bağlantı oluşturulamıyor (yetki/platform) — test anlamsız, atlanır
        }

        Assert.Empty(new SessionPageStore(root).FindRecoverable()); // yabancı bağlantı asla kurtarma kaynağı değildir
    }

    [Fact]
    public void Discard_removes_only_the_chosen_leftover_and_a_failed_manifest_write_leaves_the_pages_intact()
    {
        var root = NewRoot();
        using var store = new SessionPageStore(root);
        var path = AddPage(store);
        var crashed = Crash(store, root);
        using var next = new SessionPageStore(root);
        next.Discard(new RecoverableSession("c", crashed, 1, DateTime.UtcNow));
        Assert.False(Directory.Exists(crashed));
        Assert.True(File.Exists(path)); // başka oturumun dosyası

        // Yazma yetkisi/disk hatası benzetimi: kayıt yolu bir klasör → yazma başarısız, ama istisna atmaz, sayfalar korunur
        Directory.CreateDirectory(Path.Combine(store.SessionDirectory, SessionPageStore.ManifestName));
        Assert.False(store.Write(Snapshot(["sayfa-00001.jpg"])));
        Assert.True(File.Exists(path));
        Assert.DoesNotContain(Directory.GetFiles(store.SessionDirectory), f => f.EndsWith(".yaziliyor", StringComparison.Ordinal));
    }
}

/// <summary>P006 tanılama: çökme kaydı içerik, yol veya hata iletisi taşımaz.</summary>
public class CrashLogTests
{
    [Fact]
    public void The_crash_log_has_type_and_method_names_but_never_the_message_or_paths()
    {
        var ex = new InvalidOperationException("C:\\Users\\ahmet\\Belgeler\\maas-bordrosu.pdf OCR metni: gizli");
        var text = BilgeScan.Infrastructure.CrashLog.Format(ex, "0.1.0-test", DateTimeOffset.UnixEpoch);
        Assert.Contains("System.InvalidOperationException", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ahmet", text, StringComparison.Ordinal);
        Assert.DoesNotContain("maas", text, StringComparison.Ordinal);
        Assert.DoesNotContain("gizli", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_last_ten_crash_files_are_kept_and_writing_never_throws()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-crash-" + Guid.NewGuid().ToString("N"));
        for (var i = 0; i < 12; i++)
        {
            BilgeScan.Infrastructure.CrashLog.TryWrite(dir, new IOException("x"), "v", DateTimeOffset.UnixEpoch.AddMinutes(i));
        }

        Assert.Equal(10, Directory.GetFiles(dir).Length);
        BilgeScan.Infrastructure.CrashLog.TryWrite(Path.Combine(dir, "cokme-20000101-000000.txt", "alt"), new IOException("x"), "v"); // dosyanın altı: yazılamaz
    }
}
