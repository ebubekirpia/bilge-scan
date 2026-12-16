using Avalonia.Threading;
using BilgeScan.App.Localization;
using BilgeScan.Core.Documents;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Oturum kurtarma (P006). Açık belgenin içeriksiz özeti (sayfa sırası, gruplar, döndürme, ayraçlar) kısa aralıklarla ve
/// yalnızca değiştiğinde atomik olarak diske yazılır; çökme/elektrik kesintisinden sonra açılışta kullanıcıya
/// Kurtar / Sil / Şimdi değil sorulur. Kurtarılabilir belge kullanıcı onayı olmadan hiçbir zaman silinmez.
/// Session recovery: a content-free summary is journaled atomically; on the next start the user chooses.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private static readonly TimeSpan _journalInterval = TimeSpan.FromSeconds(1);

    private DispatcherTimer? _journalTimer;
    private string? _lastJournalKey;
    private List<RecoverableSession> _recoverables = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isRecoveryOpen;

    /// <summary>"Sil" bir kez tıklandı, kesin onay bekleniyor / delete armed, waiting for explicit confirmation.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecoveryDeleteText), nameof(RecoveryBodyText))]
    private bool _isRecoveryDeleteArmed;

    private ISessionJournal? Journal => _documents?.Journal;

    public string RecoveryBodyText
    {
        get
        {
            if (_recoverables.Count == 0)
            {
                return string.Empty;
            }

            var first = _recoverables[0];
            var when = first.LastWriteUtc.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);
            return Localizer.Instance.Format(IsRecoveryDeleteArmed ? "Recovery_DeleteBody_Format" : "Recovery_Body_Format",
                first.PageCount, when, _recoverables.Count - 1);
        }
    }

    public string RecoveryDeleteText => Localizer.Instance[IsRecoveryDeleteArmed ? "Recovery_DeleteConfirm" : "Recovery_Delete"];

    private void StartJournal()
    {
        if (_disposed || Journal is null || _journalTimer is not null)
        {
            return;
        }

        // Journal snapshots read UI-owned collections. Keep the timer on that dispatcher,
        // rather than posting from a ThreadPool callback that can outlive the application.
        Dispatcher.UIThread.VerifyAccess();
        _journalTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = _journalInterval };
        _journalTimer.Tick += OnJournalTick;
        _journalTimer.Start();
    }

    private void OnJournalTick(object? sender, EventArgs e) => FlushJournal();

    private void StopJournal()
    {
        if (_journalTimer is not { } timer)
        {
            return;
        }

        timer.Stop();
        timer.Tick -= OnJournalTick;
        _journalTimer = null;
    }

    internal bool IsJournalRunning => _journalTimer?.IsEnabled == true;

    /// <summary>
    /// Belge değiştiyse oturum kaydını yazar; değişmediyse hiçbir şey yapmaz. Dönüş değeri P018A-R2 için önemlidir:
    /// akıllı tarama düzeltmesi gibi anlık kalıcı kayıt gerektiren çağıranlar, kayıt gerçekten başarısız olduğunda
    /// (false) kalıcı sayılamayacak bir durumu belgede bırakmamak için güvenle geri alabilir. Periyodik zamanlayıcı
    /// bu değeri yok sayar; bir sonraki aralıkta kendiliğinden yeniden dener.
    /// Writes the session record if the document changed; a no-op otherwise. The return value matters for P018A-R2:
    /// callers that need an immediate durable commit (the smart-scan correction) can safely roll back when the
    /// write genuinely failed (false) instead of leaving an uncommitted state in the document. The periodic timer
    /// ignores the result; it retries on its own next tick.
    /// </summary>
    internal bool FlushJournal()
    {
        if (_disposed || Journal is not { } journal)
        {
            return true;
        }

        if (Pages.Any(p => p.IsDemo))
        {
            return true;
        }

        var snapshot = BuildSnapshot();
        if (snapshot.Pages.Count == 0 && _lastJournalKey is null)
        {
            return true; // hiç kaydedilmemiş boş belge için dosya yazılmaz
        }

        var key = SnapshotKey(snapshot);
        if (key == _lastJournalKey)
        {
            return true;
        }

        // Başarısızlıkta anahtar güncellenmez: bir sonraki aralıkta yeniden denenir (disk dolu, yetki)
        if (journal.Write(snapshot))
        {
            _lastJournalKey = key;
            return true;
        }

        return false;
    }

    internal SessionSnapshot BuildSnapshot()
    {
        var pages = Pages.Select(p => new SessionPageEntry(
            Path.GetFileName(p.ImagePath), p.PixelWidth, p.PixelHeight, p.Dpi, p.Rotation,
            p.VectorPdfPath is null ? null : Path.GetFileName(p.VectorPdfPath),
            p.Group?.Number ?? 0, p.HasSeparatorAfter, (int)p.LostFeatures,
            p.OriginalImagePath is null ? null : Path.GetFileName(p.OriginalImagePath),
            p.OriginalPixelWidth, p.OriginalPixelHeight, p.OriginalDpi)).ToList();
        var groups = Groups.Select(g => new SessionGroupEntry(g.Number, g.Label)).ToList();
        return new SessionSnapshot(SessionSnapshot.CurrentVersion, pages.Count == 0 || !_document.IsDirty, groups, pages);
    }

    private static string SnapshotKey(SessionSnapshot s) =>
        string.Join('|', s.Saved ? "S" : "U", string.Join(',', s.Groups.Select(g => $"{g.Number}:{g.Label}")),
            string.Join(';', s.Pages.Select(p =>
                $"{p.File}/{p.PixelWidth}x{p.PixelHeight}/{p.Dpi}/{p.Rotation}/{p.VectorFile}/{p.Group}/{p.SeparatorAfter}/{p.OriginalFile}")));

    // ---------------------------------------------------------------- Açılışta kurtarma

    /// <summary>Açılışta çağrılır: önceki oturumdan kurtarılabilir belge varsa kullanıcıya sorar.</summary>
    public void CheckRecovery()
    {
        if (_disposed)
        {
            return;
        }

        StartJournal();
        if (Journal is not { } journal || IsRecoveryOpen)
        {
            return;
        }

        _recoverables = [.. journal.FindRecoverable()];
        IsRecoveryDeleteArmed = false;
        OnPropertyChanged(nameof(RecoveryBodyText));
        IsRecoveryOpen = _recoverables.Count > 0;
    }

    [RelayCommand]
    private async Task RecoverDocumentAsync()
    {
        if (_recoverables.Count == 0 || Journal is not { } journal)
        {
            IsRecoveryOpen = false;
            return;
        }

        var session = _recoverables[0];
        _recoverables.RemoveAt(0);
        IsRecoveryOpen = false;
        RecoveredDocument? document = null;
        try
        {
            document = await Task.Run(() => journal.Adopt(session)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Dosyalar taşınamadı: eski klasör yerinde kalır, sonraki açılışta yine önerilir
        }

        if (document is null)
        {
            SetScanMessage(Localizer.Instance["Recovery_Failed"], Localizer.Instance["Recovery_Failed_Body"], isError: true);
            return;
        }

        var restored = await RestoreDocumentAsync(document).ConfigureAwait(true);
        SetScanMessage(Localizer.Instance.Format("Recovery_Done_Format", restored.Added),
            restored.Skipped > 0 ? Localizer.Instance.Format("Recovery_Skipped_Format", restored.Skipped) : null, isError: false);
        FlushJournal();
        ShowNextRecovery();
    }

    /// <summary>Kurtarılan belgeyi çalışma alanına kurar. Okunamayan dosya sayfa sayılmaz (dosya yerinde kalır).</summary>
    internal async Task<(int Added, int Skipped)> RestoreDocumentAsync(RecoveredDocument document)
    {
        var groups = new Dictionary<int, ScanGroupViewModel>();
        ScanGroupViewModel Group(int number)
        {
            if (!groups.TryGetValue(number, out var group))
            {
                var label = document.Groups.FirstOrDefault(g => g.Number == number)?.Label;
                if (number == 0 && label is null)
                {
                    label = Localizer.Instance["Recovery_GroupLabel"];
                }

                group = new ScanGroupViewModel(number == 0 ? _nextGroupNumber : number, RebuildShelfRows, label);
                _nextGroupNumber = Math.Max(_nextGroupNumber, group.Number + 1);
                groups[number] = group;
                Groups.Add(group);
            }

            return group;
        }

        var added = 0;
        var skipped = 0;
        PageItemViewModel? last = null;
        foreach (var entry in document.Pages)
        {
            var width = entry.PixelWidth;
            var height = entry.PixelHeight;
            Avalonia.Media.Imaging.Bitmap? thumb;
            try
            {
                if (width <= 0 || height <= 0)
                {
                    (width, height) = await Task.Run(() => ReadPixelSize(entry.ImagePath)).ConfigureAwait(true);
                }

                thumb = await Task.Run(() => TryDecodeThumbnail(entry.ImagePath)).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                skipped++;
                continue;
            }

            if (thumb is null)
            {
                skipped++;
                continue;
            }

            var item = new PageItemViewModel(entry.ImagePath, width, height, thumb, isDemo: false)
            {
                Dpi = entry.Dpi,
                VectorPdfPath = entry.VectorPdfPath,
                LostFeatures = (PdfFeatureLoss)entry.Lost,
                OriginalImagePath = entry.OriginalImagePath,
                OriginalPixelWidth = entry.OriginalPixelWidth,
                OriginalPixelHeight = entry.OriginalPixelHeight,
                OriginalDpi = entry.OriginalDpi,
            };
            item.Rotation = ((entry.Rotation % 360) + 360) % 360;
            item.HasSeparatorAfter = entry.SeparatorAfter;
            AddPage(Group(entry.Group), item);
            last = item;
            added++;
        }

        if (last is not null)
        {
            IsWelcomeVisible = false;
            CurrentPage = Pages.FirstOrDefault();
            RebuildShelfRows();
        }

        return (added, skipped);
    }

    private void ShowNextRecovery()
    {
        IsRecoveryDeleteArmed = false;
        OnPropertyChanged(nameof(RecoveryBodyText));
        IsRecoveryOpen = _recoverables.Count > 0;
    }

    /// <summary>"Sil": ilk tıklama onayı ister; belge ancak ikinci, açık onayla silinir.</summary>
    [RelayCommand]
    private void DeleteRecovery()
    {
        if (_recoverables.Count == 0)
        {
            IsRecoveryOpen = false;
            return;
        }

        if (!IsRecoveryDeleteArmed)
        {
            IsRecoveryDeleteArmed = true;
            return;
        }

        var session = _recoverables[0];
        _recoverables.RemoveAt(0);
        Journal?.Discard(session);
        ShowNextRecovery();
    }

    /// <summary>"Şimdi değil": hiçbir şey silinmez; sonraki açılışta yeniden sorulur.</summary>
    [RelayCommand]
    private void LaterRecovery()
    {
        if (IsRecoveryDeleteArmed)
        {
            IsRecoveryDeleteArmed = false;
            return;
        }

        _recoverables.Clear();
        IsRecoveryOpen = false;
    }
}
