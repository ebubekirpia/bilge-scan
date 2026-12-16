using System.Globalization;
using System.Text.Json;
using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Storage;

/// <summary>
/// Bir uygulama oturumunun taranmış sayfa dosyaları. Tam çözünürlüklü görüntüler bellekte değil bu klasörde durur.
/// <list type="bullet">
/// <item>Her oturumun kendi klasörü vardır: <c>sessions/yyyyMMdd-HHmmss-xxxx</c>.</item>
/// <item>Normal kapanışta oturum klasörü silinir; çökme sonrası klasör oturum kurtarma (P006) için kalır.</item>
/// <item>Açılışta <see cref="MaxOrphanAge"/> süresinden eski artık klasörler silinir (birikme önlenir).</item>
/// <item>Dosyalar önce geçici adla yazılır, sonra yeniden adlandırılır: yarım dosya sayfa sayılmaz.</item>
/// </list>
/// Page files of one app session; deleted on normal exit, kept after a crash for recovery (P006).
/// </summary>
public sealed class SessionPageStore : IDisposable, ISessionJournal
{
    /// <summary>İçeriksiz (sayfa/görüntü/metin yok) çöp klasörler bu süreden sonra silinir; kurtarılabilir belge ASLA otomatik silinmez.</summary>
    public static readonly TimeSpan MaxOrphanAge = TimeSpan.FromDays(14);

    public const string ManifestName = "oturum.json";
    public const string LockName = "kilit";
    private const string PartialSuffix = ".yaziliyor";

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    private FileStream? _lock;

    private readonly object _gate = new();
    private int _counter;
    private bool _disposed;

    public SessionPageStore(string sessionsRoot, TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionsRoot);
        SessionsRoot = sessionsRoot;
        var now = (clock ?? TimeProvider.System).GetLocalNow();
        var suffix = Guid.NewGuid().ToString("N")[..6];
        SessionDirectory = Path.Combine(sessionsRoot,
            now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + suffix);
    }

    public string SessionsRoot { get; }

    public string SessionDirectory { get; }

    /// <summary>NAPS2'nin kendi geçici dosyaları için alt klasör / temp folder for NAPS2 itself.</summary>
    public string TempDirectory => Path.Combine(SessionDirectory, "tmp");

    /// <summary>Klasörleri oluşturur (ilk sayfadan önce) / creates the folders before the first page.</summary>
    public void EnsureCreated()
    {
        Directory.CreateDirectory(SessionDirectory);
        Directory.CreateDirectory(TempDirectory);
        AcquireLock();
    }

    /// <summary>
    /// Bu sürecin oturum klasörünü işaretler: kilit dosyası süreç yaşadığı sürece açık tutulur. Başka bir süreç (veya sonraki
    /// açılış) kilidi alabiliyorsa oturum sahipsizdir (çökme/kapanma). Süreç ölünce işletim sistemi kilidi bırakır.
    /// </summary>
    private void AcquireLock()
    {
        if (_lock is not null)
        {
            return;
        }

        try
        {
            _lock = new FileStream(Path.Combine(SessionDirectory, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, 1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kilit alınamazsa uygulama yine çalışır; yalnızca diğer süreçlere karşı koruma zayıflar
            _lock = null;
        }
    }

    /// <summary>Oturum kaydını (oturum.json) atomik yazar: önce geçici dosya, sonra yerine taşı. Hata atmaz.</summary>
    public bool Write(SessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var temp = Path.Combine(SessionDirectory, ManifestName + PartialSuffix);
        try
        {
            EnsureCreated();
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(snapshot, _json));
            File.Move(temp, Path.Combine(SessionDirectory, ManifestName), overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Disk dolu / yazma yetkisi yok: belge ve sayfa dosyaları etkilenmez; sonraki yazma yeniden dener
            TryDelete(temp);
            return false;
        }
    }

    private static bool IsLiveSession(string dir)
    {
        var lockPath = Path.Combine(dir, LockName);
        if (!File.Exists(lockPath))
        {
            return false;
        }

        try
        {
            using var probe = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool IsPageImage(string path) =>
        Path.GetFileName(path).StartsWith("sayfa-", StringComparison.Ordinal)
        && Path.GetExtension(path) is ".jpg" or ".png";

    /// <summary>
    /// P018A-R2: kayıttaki bir dosya adının güvenle oturum klasörüne ait, var olan, sıradan bir dosyaya işaret
    /// ettiğini doğrular — yol gezintisi (<c>..</c>), mutlak/iç içe yol bileşeni veya yeniden ayrıştırma noktası
    /// (sembolik bağlantı) ASLA kabul edilmez. <paramref name="name"/> zaten <see cref="Path.GetFileName(string)"/>
    /// ile süzülmüş olmalı. Strictly validates that a manifest-listed name is a safe, existing, ordinary file
    /// inside the session folder — never a traversal (<c>..</c>), an absolute/nested path component, or a
    /// reparse point (symlink/junction alias). <paramref name="name"/> must already be filtered through
    /// <see cref="Path.GetFileName(string)"/>.
    /// </summary>
    private static bool IsSafeSessionFile(string dir, string? name)
    {
        if (string.IsNullOrEmpty(name) || name is "." or ".."
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || name.Contains('/', StringComparison.Ordinal) || name.Contains('\\', StringComparison.Ordinal) || name.Contains(':', StringComparison.Ordinal)
            || name.EndsWith('.') || name.EndsWith(' '))
        {
            return false;
        }

        try
        {
            var full = Path.GetFullPath(Path.Combine(dir, name));
            var dirFull = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!full.StartsWith(dirFull, StringComparison.OrdinalIgnoreCase))
            {
                return false; // savunma amaçlı: yukarıdaki denetimler zaten bunu engeller / defence in depth
            }

            var info = new FileInfo(full);
            return info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    private static SessionSnapshot? ReadManifest(string dir)
    {
        try
        {
            var path = Path.Combine(dir, ManifestName);
            if (!File.Exists(path))
            {
                return null;
            }

            var snapshot = JsonSerializer.Deserialize<SessionSnapshot>(File.ReadAllBytes(path), _json);
            return snapshot is { Groups: not null, Pages: not null } ? snapshot : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // Bozuk kayıt: sayfa dosyaları yine de kurtarılır (dosya listesinden)
            return null;
        }
    }

    /// <summary>Kurtarılacak sayfa dosyaları: kayıttakiler (varsa) + kayıttan SONRA yazılmış tamamlanmış dosyalar.</summary>
    private static List<SessionPageEntry> CollectPages(string dir, SessionSnapshot? manifest)
    {
        var pages = new List<SessionPageEntry>();
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var manifestTime = DateTime.MinValue;
        if (manifest is not null)
        {
            manifestTime = File.GetLastWriteTimeUtc(Path.Combine(dir, ManifestName));
            foreach (var entry in manifest.Pages)
            {
                var name = entry.File;
                listed.Add(name);
                if (entry.VectorFile is { } vector)
                {
                    listed.Add(vector);
                }

                // Yol gezintisi/mutlak yol asla kabul edilmez; yalnızca oturum klasöründeki düz dosya adı / strictly
                // session-local file names (never an absolute path or traversal); the raw original is listed here
                // too so the fallback scan below never re-adopts it as a bogus extra page.
                var originalName = entry.OriginalFile;
                if (originalName is { Length: 0 })
                {
                    originalName = null;
                }

                if (originalName is not null)
                {
                    listed.Add(originalName);
                }

                var vectorName = entry.VectorFile;
                var derivativeOk = IsSafeSessionFile(dir, name) && (vectorName is null || IsSafeSessionFile(dir, vectorName));

                // Düzeltilmiş dosyanın kendisi kayıp ama ham (özgün) görüntü hâlâ güvenle erişilebilirse, sayfa
                // kaybolmaz: ham görüntü sayfanın KENDİSİ olarak kurtarılır (düzeltme kaybı, veri kaybı değil).
                // Missing raw must never imply the derivative is safe — this only runs the other way around.
                var hasOriginal = originalName is not null && IsSafeSessionFile(dir, originalName);
                if (derivativeOk)
                {
                    pages.Add(entry with
                    {
                        File = name,
                        VectorFile = vectorName,
                        OriginalFile = hasOriginal ? originalName : null,
                        OriginalPixelWidth = hasOriginal ? entry.OriginalPixelWidth : 0,
                        OriginalPixelHeight = hasOriginal ? entry.OriginalPixelHeight : 0,
                        OriginalDpi = hasOriginal ? entry.OriginalDpi : 0,
                    });
                }
                else if (hasOriginal && vectorName is null)
                {
                    pages.Add(new SessionPageEntry(originalName!, entry.OriginalPixelWidth, entry.OriginalPixelHeight,
                        entry.OriginalDpi > 0 ? entry.OriginalDpi : entry.Dpi, entry.Rotation, null, entry.Group,
                        entry.SeparatorAfter, entry.Lost));
                }
            }
        }

        // Kayıt güncel olmayabilir (sayfa yazıldı, kayıt henüz yazılmadı): sonradan gelen tamamlanmış sayfalar eklenir.
        // Kayıttan eski ama kayıtta olmayan dosyalar silinmiş/geri alma geçmişindeki sayfalardır; geri getirilmez.
        // Akıllı tarama düzeltmesinin ürettiği dosyalar ("duzelt-" öneki) burada ASLA görülmez: bağımsız bir sayfa
        // gibi yeniden eklenmeleri, hâlâ kayıtta duran ham sayfanın yanında hayalet bir ikinci sayfa oluşturur.
        // Auto-correction output ("duzelt-" prefix) is never seen here: re-adding it as an independent page would
        // create a phantom duplicate alongside its still-listed raw page.
        foreach (var file in Directory.EnumerateFiles(dir).Where(IsPageImage).OrderBy(f => f, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            if (listed.Contains(name) || (manifest is not null && File.GetLastWriteTimeUtc(file) <= manifestTime))
            {
                continue;
            }

            try
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                {
                    continue; // yabancı bağlantı/takma ad asla kurtarma kaynağı olamaz / never a recovery source
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            pages.Add(new SessionPageEntry(name, 0, 0, 300, 0, null, 0, false));
        }

        return pages;
    }

    /// <summary>Çalışmayan oturumlardaki kurtarılabilir belgeleri listeler (en yenisi önce). Kaydedilmiş/boş oturumlar burada çıkmaz.</summary>
    public IReadOnlyList<RecoverableSession> FindRecoverable()
    {
        var result = new List<RecoverableSession>();
        if (!Directory.Exists(SessionsRoot))
        {
            return result;
        }

        foreach (var dir in Directory.EnumerateDirectories(SessionsRoot))
        {
            if (IsSelf(dir) || IsLiveSession(dir))
            {
                continue;
            }

            try
            {
                var manifest = ReadManifest(dir);
                if (manifest?.Saved == true)
                {
                    continue; // Kullanıcı zaten kaydetmiş; temizlik CleanupOrphans'ta
                }

                var count = CollectPages(dir, manifest).Count;
                if (count > 0)
                {
                    result.Add(new RecoverableSession(Path.GetFileName(dir), dir, count, Directory.GetLastWriteTimeUtc(dir)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Okunamayan klasör atlanır, silinmez
            }
        }

        return result.OrderByDescending(r => r.LastWriteUtc).ToList();
    }

    private bool IsSelf(string dir) =>
        string.Equals(Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(SessionDirectory).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Kurtarılabilir oturumun sayfa dosyalarını bu oturumun klasörüne KOPYALAR (taşımaz), hedef kaydı taahhüt
    /// eder, ancak ANCAK ondan sonra eski klasörü siler. Herhangi bir aşamada (kopyalama veya kayıt yazma) kesinti
    /// olursa eski klasör ve dosyaları HİÇ dokunulmamış gibi yerinde kalır — bir sonraki açılış yine önerir; hedefte
    /// kalan yarım kopyalar zararsız yetimlerdir (kayıtta hiç anılmazlar).
    /// Copies (never moves) the leftover session's page files into this session's folder, commits the target
    /// manifest, and ONLY THEN discards the old folder. An interruption at any stage (copy or manifest write)
    /// leaves the old folder exactly as if adoption never started — it is offered again next start; any half-made
    /// copies in the target are harmless orphans never referenced by a manifest.
    /// </summary>
    public RecoveredDocument? Adopt(RecoverableSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (IsLiveSession(session.Directory) || !Directory.Exists(session.Directory))
        {
            return null;
        }

        var manifest = ReadManifest(session.Directory);
        var entries = CollectPages(session.Directory, manifest);
        if (entries.Count == 0)
        {
            return null;
        }

        // Aynı anda başlayan başka bir süreç aynı belgeyi devralmasın: devralma süresince eski oturumun kilidi tutulur
        FileStream? claim;
        try
        {
            claim = new FileStream(Path.Combine(session.Directory, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, 1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        RecoveredDocument? result = null;
        try
        {
            EnsureCreated();

            // A second recovery must commit alongside the current document, not discard
            // its source while relying on a later UI journal write.
            var targetManifestPath = Path.Combine(SessionDirectory, ManifestName);
            var existing = ReadManifest(SessionDirectory);
            if (File.Exists(targetManifestPath) && existing is null)
            {
                return null;
            }

            var existingPages = CollectPages(SessionDirectory, existing);
            var existingGroups = existing?.Groups.ToList() ?? [];
            var incomingGroups = manifest?.Groups ?? [];
            var usedGroups = existingGroups.Select(g => g.Number).Concat(existingPages.Select(p => p.Group)).ToHashSet();
            var groupMap = new Dictionary<int, int>();
            foreach (var number in incomingGroups.Select(g => g.Number).Concat(entries.Select(e => e.Group)).Distinct())
            {
                var mapped = number;
                if (usedGroups.Contains(mapped))
                {
                    mapped = 1;
                    while (usedGroups.Contains(mapped))
                    {
                        mapped++;
                    }
                }

                usedGroups.Add(mapped);
                groupMap[number] = mapped;
            }

            var recoveredGroups = incomingGroups.Select(g => g with { Number = groupMap[g.Number] }).ToList();

            // Adoption copies remain invisible to fallback enumeration until committed.
            string StagedPath(string extension) =>
                Path.Combine(SessionDirectory, "adopt-" + Guid.NewGuid().ToString("N") + extension);

            // Birden çok sayfa aynı özgün dosyaya başvurabilir (savunmacı: normal akışta olmaz); yalnızca bir kez
            // kopyalanır / defensive de-duplication in case more than one entry shares the same original file.
            var originalTargets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string? PlanOriginal(SessionPageEntry e)
            {
                if (e.OriginalFile is not { } o)
                {
                    return null;
                }

                if (!originalTargets.TryGetValue(o, out var target))
                {
                    target = StagedPath(Path.GetExtension(o));
                    originalTargets[o] = target;
                }

                return target;
            }

            var plan = entries.Select(e => (Entry: e with { Group = groupMap[e.Group] },
                Target: StagedPath(Path.GetExtension(e.File)),
                VectorTarget: e.VectorFile is { } v ? StagedPath(Path.GetExtension(v)) : null,
                OriginalTarget: PlanOriginal(e))).ToList();

            // Aşama 1: KOPYALA — kaynak bu adım boyunca bozulmadan kalır. Phase 1: COPY — the source stays intact.
            var staged = new List<string>();
            var copiedOriginals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var (entry, target, vectorTarget, originalTarget) in plan)
                {
                    File.Copy(Path.Combine(session.Directory, entry.File), target, overwrite: false);
                    staged.Add(target);
                    if (entry.VectorFile is { } vector && vectorTarget is not null)
                    {
                        File.Copy(Path.Combine(session.Directory, vector), vectorTarget, overwrite: false);
                        staged.Add(vectorTarget);
                    }

                    if (entry.OriginalFile is { } original && originalTarget is not null && copiedOriginals.Add(original))
                    {
                        File.Copy(Path.Combine(session.Directory, original), originalTarget, overwrite: false);
                        staged.Add(originalTarget);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Yarım kopyalar temizlenir; kaynağa hiçbir şey yapılmadı / partial copies cleaned up, source untouched
                foreach (var path in staged)
                {
                    TryDelete(path);
                }

                return null;
            }

            // Aşama 2: hedef kaydı taahhüt et — yalnızca TÜM dosyalar güvenle kopyalandıktan SONRA. Bu oturumun
            // zaten kendi kaydı varsa (ör. önceki bir devralmadan) körü körüne üzerine yazılmaz; çağıran hemen
            // sonra kendi günlüğünü (gerçek belge durumunu) yazar. Phase 2: commit the target manifest — only once
            // every file is safely copied. An existing manifest of this session's own document is never blindly
            // overwritten; the caller flushes its real document state right after.
            {
                var committed = Write(new SessionSnapshot(SessionSnapshot.CurrentVersion, false, [.. existingGroups, .. recoveredGroups],
                    [.. existingPages, .. plan.Select(p => p.Entry with
                    {
                        File = Path.GetFileName(p.Target),
                        VectorFile = p.VectorTarget is null ? null : Path.GetFileName(p.VectorTarget),
                        OriginalFile = p.OriginalTarget is null ? null : Path.GetFileName(p.OriginalTarget),
                    })]));
                if (!committed)
                {
                    // Günlük yazılamadı: devralma güvenle durur, kaynak dokunulmadı, kopyalar zararsız yetim kalır
                    foreach (var path in staged)
                    {
                        TryDelete(path);
                    }

                    return null;
                }
            }

            var pages = plan.Select(p => new RecoveredPage(p.Target, p.Entry.PixelWidth, p.Entry.PixelHeight,
                p.Entry.Dpi, p.Entry.Rotation, p.VectorTarget, p.Entry.Group, p.Entry.SeparatorAfter, p.Entry.Lost,
                p.OriginalTarget, p.Entry.OriginalPixelWidth, p.Entry.OriginalPixelHeight, p.Entry.OriginalDpi)).ToList();
            result = new RecoveredDocument(recoveredGroups, pages);
            return result;
        }
        finally
        {
            // Kaynağı silmeden (Discard) ÖNCE kilit mutlaka bırakılır; hedef artık kalıcı/eksiksizse (Aşama 3)
            // eski klasör ancak bundan sonra bırakılır. The lock is always released before discarding the source;
            // only once the target is durable/complete (Phase 3) is the old folder discarded, and only after that.
            claim.Dispose();
            if (result is not null)
            {
                Discard(session);
            }
        }
    }

    /// <summary>Kurtarılabilir oturumu siler (yalnızca kullanıcı onayıyla çağrılır; çalışan oturuma dokunmaz).</summary>
    public void Discard(RecoverableSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (IsSelf(session.Directory) || IsLiveSession(session.Directory))
        {
            return;
        }

        try
        {
            if (Directory.Exists(session.Directory))
            {
                Directory.Delete(session.Directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sonraki açılışta yeniden denenir
        }
    }

    /// <summary>Yeni sayfa için benzersiz dosya yolu / unique path for a new page.</summary>
    public string NextPagePath(string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extension);
        int n;
        lock (_gate)
        {
            n = ++_counter;
        }

        return Path.Combine(SessionDirectory, $"sayfa-{n:D5}.{extension.TrimStart('.')}");
    }

    /// <summary>
    /// Dosyayı önce geçici adla yazar, başarılı olursa kalıcı ada taşır. Hata olursa yarım dosya silinir.
    /// Writes to a temp name and moves it into place; a partial file is removed on failure.
    /// </summary>
    public string WriteAtomically(string extension, Action<string> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        EnsureCreated();
        var final = NextPagePath(extension);
        var temp = final + ".yaziliyor";
        try
        {
            write(temp);
            File.Move(temp, final, overwrite: false);
            return final;
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>
    /// P018A-R2: taranırken ANINDA uygulanan akıllı tarama düzeltmesi için — sonucu, kayıtta açıkça bağlanmadan
    /// kurtarma yedek taramasında (<see cref="CollectPages"/>) bağımsız bir sayfa olarak ASLA fark edilmeyecek bir
    /// dosyaya yazar ("sayfa-" öneki yok). Çökme güvenliği: kayıt henüz bu dosyayı anmıyorken bir çökme olursa, hâlâ
    /// kayıttaki ham sayfanın yanında hayalet bir ikinci sayfa olarak geri gelmez — yalnızca zararsız bir yetim olur.
    /// For the correction applied live during scanning — writes the result to a file the orphan fallback scan can
    /// never mistake for an independent new page (no "sayfa-" prefix). Crash safety: if a crash happens before the
    /// manifest mentions this file, it never comes back as a ghost duplicate beside its still-listed raw page —
    /// it is simply a harmless orphan.
    /// </summary>
    public string WriteAutoCorrectionAtomically(string extension, Action<string> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        EnsureCreated();
        int n;
        lock (_gate)
        {
            n = ++_counter;
        }

        var final = Path.Combine(SessionDirectory, $"duzelt-{n:D5}.{extension.TrimStart('.')}");
        var temp = final + PartialSuffix;
        try
        {
            write(temp);
            File.Move(temp, final, overwrite: false);
            return final;
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    /// <summary>Belge kapatıldığında sayfa dosyasını siler / deletes a page file when its document is closed.</summary>
    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kilitli dosya bir sonraki açılış temizliğinde silinir / removed by the next startup cleanup
        }
    }

    /// <summary>
    /// Sahipsiz oturum klasörlerini temizler: kaydedilmiş oturumlar ve içinde hiç sayfa olmayan (boş/çöp) klasörler.
    /// Kurtarılabilir belge içeren klasörlere ve çalışan başka sürecin klasörüne dokunmaz.
    /// </summary>
    public int CleanupOrphans(TimeProvider? clock = null)
    {
        if (!Directory.Exists(SessionsRoot))
        {
            return 0;
        }

        var limit = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime - MaxOrphanAge;
        var removed = 0;
        foreach (var dir in Directory.EnumerateDirectories(SessionsRoot))
        {
            if (IsSelf(dir) || IsLiveSession(dir))
            {
                continue;
            }

            try
            {
                var manifest = ReadManifest(dir);
                var hasPages = CollectPages(dir, manifest).Count > 0;
                var saved = manifest?.Saved == true;
                var old = Directory.GetLastWriteTimeUtc(dir) < limit;
                if (saved || (!hasPages && old))
                {
                    Directory.Delete(dir, recursive: true);
                    removed++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Kullanımda olan klasör atlanır / skip folders in use
            }
        }

        return removed;
    }

    /// <summary>Normal kapanış: oturum klasörü silinir / normal exit removes the session folder.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lock?.Dispose();
        _lock = null;
        // A recently closed file or directory can still be held briefly by Windows.
        // Retry only this session's normal-exit cleanup, never another session's data.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (Directory.Exists(SessionDirectory))
                {
                    Directory.Delete(SessionDirectory, recursive: true);
                }
                return;
            }
            catch (IOException) when (attempt < 2)
            {
                Thread.Sleep(80);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }
        }
    }
}
