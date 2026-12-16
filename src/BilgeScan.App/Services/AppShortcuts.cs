using System.ComponentModel;
using Avalonia.Input;

namespace BilgeScan.App.Services;

/// <summary>Merkezi kısayol tablosundaki eylemler / actions in the central shortcut table.</summary>
public enum ShortcutAction
{
    /// <summary>F2 — Karşılamada yeni tarama, çalışma alanında tara / sayfa ekle.</summary>
    Scan,

    /// <summary>F3 — Dosya içe aktar.</summary>
    ImportFiles,

    /// <summary>F4 — Tarayıcı listesini yenile.</summary>
    RefreshScanners,

    /// <summary>F6 — Tarama ayarları.</summary>
    ScanSettings,

    /// <summary>F7 — Belge rafı.</summary>
    Shelf,

    /// <summary>F8 — PDF olarak kaydet.</summary>
    SavePdf,

    /// <summary>F9 — Karşılama ekranı.</summary>
    Home,

    /// <summary>Esc — iptal / paneli kapat.</summary>
    Cancel,

    /// <summary>Page Up — önceki sayfa.</summary>
    PreviousPage,

    /// <summary>Page Down — sonraki sayfa.</summary>
    NextPage,

    /// <summary>Ctrl+Z — geri al.</summary>
    Undo,

    /// <summary>Ctrl+Y — yinele.</summary>
    Redo,

    /// <summary>Delete — seçili sayfaları sil.</summary>
    DeletePages,

    /// <summary>Ctrl+A — tüm sayfaları seç.</summary>
    SelectAll,

    /// <summary>Ctrl+R — sağa 90° döndür.</summary>
    RotateRight,

    /// <summary>Ctrl+L — sola 90° döndür.</summary>
    RotateLeft,
}

/// <summary>Bir kısayol atamasının denetim sonucu / outcome of checking a shortcut assignment.</summary>
public enum ShortcutOutcome
{
    /// <summary>Atanabilir / can be assigned.</summary>
    Ok,

    /// <summary>Zaten bu eyleme atanmış / already assigned to this action.</summary>
    Unchanged,

    /// <summary>Yalnızca değiştirici tuş (Ctrl, Alt, Shift) / only a modifier key.</summary>
    ModifierOnly,

    /// <summary>Yazma, gezinme veya düzenleme için ayrılmış tuş (Enter, Tab, Boşluk, ok tuşları…) / a navigation or typing key.</summary>
    KeyNotAllowed,

    /// <summary>Yazı yazan tuş (harf, rakam, noktalama) Ctrl veya Alt olmadan / a typing key needs Ctrl or Alt.</summary>
    NeedsModifier,

    /// <summary>Uygulamada veya Windows'ta sabit bir işleme ayrılmış / reserved by the app or the system.</summary>
    Reserved,

    /// <summary>Başka bir eylem bu kısayolu kullanıyor / another action already uses it.</summary>
    Conflict,
}

/// <summary>Denetim sonucu; çakışmada hangi eylemin kullandığı da verilir / check result, with the conflicting action.</summary>
public readonly record struct ShortcutCheck(ShortcutOutcome Outcome, ShortcutAction? ConflictsWith = null, Guid? ConflictsWithProfile = null)
{
    public bool IsAssignable => Outcome is ShortcutOutcome.Ok or ShortcutOutcome.Unchanged;
}

/// <summary>
/// Uygulama kısayollarının güncel durumu (OI-17): varsayılan tablo + kullanıcının değiştirdikleri. Pencere bağlamaları,
/// düğme rozetleri ve araç ipuçları buradan okunur; değişiklik bildirimi yayınlanır. Kısayollar yalnızca uygulama odaktayken
/// çalışır — sistem genelinde klavye dinleyicisi YOKTUR; bu yüzden başka programların (ör. FastKeys) sistem genelindeki
/// kısayollarıyla çakışma tespit edilemez, yalnızca uygulama içi çakışmalar denetlenir.
/// Current shortcuts: defaults plus user changes. App-focus only; there is no global keyboard hook, so system-wide clashes
/// with other programs cannot be detected, only clashes inside the app.
/// </summary>
public sealed class ShortcutMap : INotifyPropertyChanged
{
    /// <summary>Varsayılan kısayollar / default shortcuts (unchanged since P004).</summary>
    public static IReadOnlyDictionary<ShortcutAction, KeyGesture> Defaults { get; } =
        new Dictionary<ShortcutAction, KeyGesture>
        {
            [ShortcutAction.Scan] = new(Key.F2),
            [ShortcutAction.ImportFiles] = new(Key.F3),
            [ShortcutAction.RefreshScanners] = new(Key.F4),
            [ShortcutAction.ScanSettings] = new(Key.F6),
            [ShortcutAction.Shelf] = new(Key.F7),
            [ShortcutAction.SavePdf] = new(Key.F8),
            [ShortcutAction.Home] = new(Key.F9),
            [ShortcutAction.Cancel] = new(Key.Escape),
            [ShortcutAction.PreviousPage] = new(Key.PageUp),
            [ShortcutAction.NextPage] = new(Key.PageDown),
            [ShortcutAction.Undo] = new(Key.Z, KeyModifiers.Control),
            [ShortcutAction.Redo] = new(Key.Y, KeyModifiers.Control),
            [ShortcutAction.DeletePages] = new(Key.Delete),
            [ShortcutAction.SelectAll] = new(Key.A, KeyModifiers.Control),
            [ShortcutAction.RotateRight] = new(Key.R, KeyModifiers.Control),
            [ShortcutAction.RotateLeft] = new(Key.L, KeyModifiers.Control),
        };

    /// <summary>
    /// Ek (standart) kısayollar: Ctrl+S PDF olarak kaydet, Ctrl+O dosya içe aktar. Başka bir program F8/F3'ü sistem genelinde
    /// yakalasa bile (ör. FastKeys) kaydetme ve içe aktarma klavyeyle yapılabilir. Değiştirilemez; başka eyleme atanamaz.
    /// Standard alternates, for when another program grabs F8/F3 system-wide.
    /// </summary>
    public static IReadOnlyDictionary<ShortcutAction, KeyGesture> DefaultAlternates { get; } =
        new Dictionary<ShortcutAction, KeyGesture>
        {
            [ShortcutAction.SavePdf] = new(Key.S, KeyModifiers.Control),
            [ShortcutAction.ImportFiles] = new(Key.O, KeyModifiers.Control),
        };

    /// <summary>
    /// Metin kutusunda odak varken çalışmaması gereken (metin düzenlemeyle çakışan) kısayollar.
    /// Shortcuts that must not fire while a text box has focus (they clash with text editing).
    /// </summary>
    public static IReadOnlySet<ShortcutAction> TextSensitiveActions { get; } = new HashSet<ShortcutAction>
    {
        ShortcutAction.Undo, ShortcutAction.Redo, ShortcutAction.DeletePages, ShortcutAction.SelectAll,
        ShortcutAction.RotateRight, ShortcutAction.RotateLeft, ShortcutAction.PreviousPage, ShortcutAction.NextPage,
    };

    /// <summary>Kullanıcının değiştirebildiği eylemler, ayarlardaki sırayla (Esc sabittir) / customizable actions in display order.</summary>
    public static IReadOnlyList<ShortcutAction> Customizable { get; } =
    [
        ShortcutAction.Scan, ShortcutAction.ImportFiles, ShortcutAction.RefreshScanners, ShortcutAction.ScanSettings,
        ShortcutAction.Shelf, ShortcutAction.SavePdf, ShortcutAction.Home, ShortcutAction.PreviousPage,
        ShortcutAction.NextPage, ShortcutAction.Undo, ShortcutAction.Redo, ShortcutAction.DeletePages,
        ShortcutAction.SelectAll, ShortcutAction.RotateRight, ShortcutAction.RotateLeft,
    ];

    /// <summary>Ana pencerede sabit bağlı kısayollar (yakınlaştırma, ayarlar, hakkında) / fixed bindings in the main window.</summary>
    private static readonly KeyGesture[] FixedGestures =
    [
        new(Key.OemPlus, KeyModifiers.Control), new(Key.Add, KeyModifiers.Control),
        new(Key.OemMinus, KeyModifiers.Control), new(Key.Subtract, KeyModifiers.Control),
        new(Key.D0, KeyModifiers.Control), new(Key.NumPad0, KeyModifiers.Control),
        new(Key.D1, KeyModifiers.Control), new(Key.D2, KeyModifiers.Control),
        new(Key.OemComma, KeyModifiers.Control), new(Key.F1),
        // Metin kutuları ve sistem: panoya kopyala/yapıştır/kes, pencereyi kapat / clipboard and window close
        new(Key.C, KeyModifiers.Control), new(Key.V, KeyModifiers.Control), new(Key.X, KeyModifiers.Control),
        new(Key.F4, KeyModifiers.Alt),
    ];

    private static readonly HashSet<Key> ModifierKeys =
    [
        Key.None, Key.LeftCtrl, Key.RightCtrl, Key.LeftShift, Key.RightShift, Key.LeftAlt, Key.RightAlt, Key.LWin, Key.RWin,
        Key.System,
    ];

    private static readonly HashSet<Key> NotAllowedKeys =
    [
        Key.Enter, Key.Tab, Key.Space, Key.Back, Key.Left, Key.Right, Key.Up, Key.Down, Key.Home, Key.End, Key.Escape,
        Key.Apps, Key.CapsLock, Key.NumLock, Key.Scroll, Key.Pause, Key.PrintScreen, Key.Sleep,
    ];

    private readonly Dictionary<ShortcutAction, KeyGesture> _custom = [];
    private readonly Dictionary<Guid, KeyGesture> _profile = [];
    private IReadOnlyDictionary<ShortcutAction, KeyGesture> _gestures = Defaults;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Kısayollar değişti (pencere bağlamaları yeniden kurulur) / shortcuts changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Etkin birincil kısayollar / effective primary shortcuts.</summary>
    public IReadOnlyDictionary<ShortcutAction, KeyGesture> Gestures => _gestures;

    /// <summary>Etkin ek kısayollar (birincille aynı olanlar atılır) / effective alternates.</summary>
    public IReadOnlyDictionary<ShortcutAction, KeyGesture> Alternates => DefaultAlternates
        .Where(a => !_gestures.TryGetValue(a.Key, out var primary) || !Equal(primary, a.Value))
        .ToDictionary(a => a.Key, a => a.Value);

    public bool IsCustom(ShortcutAction action) => _custom.ContainsKey(action);

    public bool HasCustom => _custom.Count > 0;

    private const string ProfilePrefix = "profile:";

    /// <summary>"Ctrl+S" gibi görünen metin / display text.</summary>
    public string Text(ShortcutAction action) => action == ShortcutAction.Cancel ? "Esc" : _gestures[action].ToString();

    /// <summary>Birincil ve (varsa) ek kısayol, araç ipuçları için ("F8 / Ctrl+S") / primary and alternate for tooltips.</summary>
    public string TextAll(ShortcutAction action)
    {
        var text = Text(action);
        return DefaultAlternates.TryGetValue(action, out var alternate) && !Equal(alternate, _gestures[action])
            ? $"{text} / {alternate}"
            : text;
    }

    /// <summary>Bu eylemin kısayolu metin yazımıyla çakışır mı (harf, rakam, noktalama; Ctrl/Alt yok)? / does it type text?</summary>
    public bool IsTextSensitive(ShortcutAction action) =>
        TextSensitiveActions.Contains(action) || ProducesText(_gestures[action]);

    public static bool ProducesText(KeyGesture gesture)
    {
        ArgumentNullException.ThrowIfNull(gesture);
        if ((gesture.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0)
        {
            return false;
        }

        var key = gesture.Key;
        return key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9
            or Key.Multiply or Key.Add or Key.Subtract or Key.Decimal or Key.Divide
            or >= Key.Oem1 and <= Key.Oem8 or Key.OemPlus or Key.OemComma or Key.OemMinus or Key.OemPeriod or Key.OemQuestion
            or Key.OemTilde or Key.OemOpenBrackets or Key.OemPipe or Key.OemCloseBrackets or Key.OemQuotes or Key.OemBackslash;
    }

    /// <summary>Atamayı uygulamadan denetler / checks an assignment without applying it.</summary>
    public ShortcutCheck Check(ShortcutAction action, KeyGesture gesture) => CheckCore(gesture, action, null);

    /// <summary>Profil kısayolunu uygulamadan denetler (P007B) / checks a profile shortcut without applying it.</summary>
    public ShortcutCheck CheckProfile(Guid profileId, KeyGesture gesture) => CheckCore(gesture, null, profileId);

    private ShortcutCheck CheckCore(KeyGesture gesture, ShortcutAction? self, Guid? selfProfile)
    {
        ArgumentNullException.ThrowIfNull(gesture);
        if (ModifierKeys.Contains(gesture.Key))
        {
            return new ShortcutCheck(ShortcutOutcome.ModifierOnly);
        }

        if ((gesture.KeyModifiers & KeyModifiers.Meta) != 0 || NotAllowedKeys.Contains(gesture.Key))
        {
            return new ShortcutCheck(ShortcutOutcome.KeyNotAllowed);
        }

        if (ProducesText(gesture))
        {
            return new ShortcutCheck(ShortcutOutcome.NeedsModifier);
        }

        if (FixedGestures.Any(f => Equal(f, gesture)))
        {
            return new ShortcutCheck(ShortcutOutcome.Reserved);
        }

        if (self is { } action && Equal(_gestures[action], gesture))
        {
            return new ShortcutCheck(ShortcutOutcome.Unchanged);
        }

        if (selfProfile is { } mine && _profile.TryGetValue(mine, out var own) && Equal(own, gesture))
        {
            return new ShortcutCheck(ShortcutOutcome.Unchanged);
        }

        foreach (var (other, current) in _gestures)
        {
            if (other != self && Equal(current, gesture))
            {
                return new ShortcutCheck(ShortcutOutcome.Conflict, other);
            }
        }

        foreach (var (other, alternate) in DefaultAlternates)
        {
            if (other != self && Equal(alternate, gesture))
            {
                return new ShortcutCheck(ShortcutOutcome.Conflict, other);
            }
        }

        foreach (var (otherProfile, current) in _profile)
        {
            if (otherProfile != selfProfile && Equal(current, gesture))
            {
                return new ShortcutCheck(ShortcutOutcome.Conflict, null, otherProfile);
            }
        }

        return new ShortcutCheck(ShortcutOutcome.Ok);
    }

    // ------------------------------------------------------------ Profil kısayolları (P007B)

    /// <summary>Profile atanmış kısayollar (profil kimliği → hareket) / shortcuts assigned to scan profiles.</summary>
    public IReadOnlyDictionary<Guid, KeyGesture> ProfileGestures => _profile;

    public string? ProfileText(Guid profileId) => _profile.TryGetValue(profileId, out var g) ? g.ToString() : null;

    /// <summary>Profil kısayolunu denetler ve uygunsa atar; mevcut çakışma denetimi aynen geçerlidir.</summary>
    public ShortcutCheck TryAssignProfile(Guid profileId, KeyGesture gesture)
    {
        var check = CheckProfile(profileId, gesture);
        if (check.Outcome != ShortcutOutcome.Ok)
        {
            return check;
        }

        _profile[profileId] = gesture;
        Rebuild();
        return check;
    }

    /// <summary>Profil silinince (veya kullanıcı kaldırınca) kısayolu temizler / clears a profile's shortcut.</summary>
    public void ClearProfile(Guid profileId)
    {
        if (_profile.Remove(profileId))
        {
            Rebuild();
        }
    }

    /// <summary>Var olmayan profillere ait atamaları atar (ayar dosyasından kalan atıklar) / drops orphaned assignments.</summary>
    public void PruneProfiles(IEnumerable<Guid> existing)
    {
        var keep = existing.ToHashSet();
        var orphans = _profile.Keys.Where(id => !keep.Contains(id)).ToList();
        if (orphans.Count == 0)
        {
            return;
        }

        foreach (var id in orphans)
        {
            _profile.Remove(id);
        }

        Rebuild();
    }

    /// <summary>Atamayı denetler ve uygunsa uygular / checks and applies an assignment.</summary>
    public ShortcutCheck TryAssign(ShortcutAction action, KeyGesture gesture)
    {
        if (!Customizable.Contains(action))
        {
            return new ShortcutCheck(ShortcutOutcome.Reserved);
        }

        var check = Check(action, gesture);
        if (check.Outcome != ShortcutOutcome.Ok)
        {
            return check;
        }

        if (Equal(Defaults[action], gesture))
        {
            _custom.Remove(action);
        }
        else
        {
            _custom[action] = gesture;
        }

        Rebuild();
        return check;
    }

    public void Reset(ShortcutAction action)
    {
        if (_custom.Remove(action))
        {
            Rebuild();
        }
    }

    public void ResetAll()
    {
        if (_custom.Count > 0)
        {
            _custom.Clear();
            Rebuild();
        }
    }

    /// <summary>Ayar dosyasına yazılacak değişiklikler (yalnızca varsayılandan farklı olanlar) / overrides to persist.</summary>
    public Dictionary<string, string>? Export()
    {
        if (_custom.Count == 0 && _profile.Count == 0)
        {
            return null;
        }

        var result = _custom.OrderBy(c => c.Key).ToDictionary(c => c.Key.ToString(), c => c.Value.ToString());
        foreach (var (id, gesture) in _profile.OrderBy(p => p.Key))
        {
            result[ProfilePrefix + id.ToString("D")] = gesture.ToString();
        }

        return result;
    }

    /// <summary>
    /// Ayar dosyasındaki değişiklikleri yükler. Tanınmayan eylem, çözümlenemeyen veya uygun olmayan (ayrılmış, çakışan)
    /// kısayollar sessizce atlanır; varsayılan kalır. Bozuk ayar dosyası uygulamayı bozmaz.
    /// Loads stored overrides; unknown, unparsable, reserved or clashing entries are skipped and the default stays.
    /// </summary>
    public void Load(IReadOnlyDictionary<string, string>? stored)
    {
        _custom.Clear();
        _profile.Clear();
        _gestures = Defaults;
        if (stored is not null)
        {
            foreach (var action in Customizable)
            {
                if (!stored.TryGetValue(action.ToString(), out var text) || string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                try
                {
                    var gesture = KeyGesture.Parse(text);
                    Rebuild(raise: false);
                    if (Check(action, gesture).Outcome == ShortcutOutcome.Ok && !Equal(Defaults[action], gesture))
                    {
                        _custom[action] = gesture;
                    }
                }
                catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
                {
                    // Okunamayan kısayol: varsayılan kalır / unreadable: the default stays
                }
            }
        }

        if (stored is not null)
        {
            foreach (var (key, text) in stored)
            {
                if (!key.StartsWith(ProfilePrefix, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(text)
                    || !Guid.TryParse(key.AsSpan(ProfilePrefix.Length), out var id))
                {
                    continue;
                }

                try
                {
                    var gesture = KeyGesture.Parse(text);
                    if (CheckProfile(id, gesture).Outcome == ShortcutOutcome.Ok)
                    {
                        _profile[id] = gesture;
                    }
                }
                catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
                {
                    // Okunamayan profil kısayolu atlanır / unreadable profile shortcut is skipped
                }
            }
        }

        Rebuild();
    }

    private void Rebuild(bool raise = true)
    {
        var effective = new Dictionary<ShortcutAction, KeyGesture>(Defaults);
        foreach (var (action, gesture) in _custom)
        {
            effective[action] = gesture;
        }

        _gestures = effective;
        if (raise)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static bool Equal(KeyGesture a, KeyGesture b) => a.Key == b.Key && a.KeyModifiers == b.KeyModifiers;

    // Düğme rozetleri (XAML bağlaması: {Binding NewScanText, Source={x:Static s:AppShortcuts.Live}}) / badge texts
    public string NewScanText => Text(ShortcutAction.Scan);

    public string ImportFilesText => Text(ShortcutAction.ImportFiles);

    public string RefreshScannersText => Text(ShortcutAction.RefreshScanners);

    public string ScanSettingsText => Text(ShortcutAction.ScanSettings);

    public string ShelfText => Text(ShortcutAction.Shelf);

    public string SavePdfText => Text(ShortcutAction.SavePdf);

    public string HomeText => Text(ShortcutAction.Home);
}

/// <summary>
/// Uygulama kısayolları tek yerde tanımlanır (<see cref="ShortcutMap"/>). Pencere bağlamaları, düğme rozetleri ve araç
/// ipuçları buradan okunur; kullanıcı kısayolları Ayarlar'dan değiştirebilir (OI-17).
/// Komutların CanExecute koşulu, hazır olmayan işlemlerin ve bağlama uymayan kısayolların (iletişim kutusu, tanışma kartı,
/// etkin tarama) tetiklenmesini engeller.
/// App shortcuts are defined in one place; window bindings and button badges read from here. Command
/// CanExecute keeps shortcuts of unavailable or out-of-context operations inactive.
/// </summary>
public static class AppShortcuts
{
    /// <summary>Güncel kısayol durumu (tek örnek) / the single live shortcut state.</summary>
    public static ShortcutMap Live { get; } = new();

    public static IReadOnlyDictionary<ShortcutAction, KeyGesture> Gestures => Live.Gestures;

    public static IReadOnlyDictionary<ShortcutAction, KeyGesture> AlternateGestures => Live.Alternates;

    public static IReadOnlySet<ShortcutAction> TextSensitive => ShortcutMap.TextSensitiveActions;

    /// <summary>F2 — Yeni tarama / new scan.</summary>
    public static KeyGesture NewScan => Gestures[ShortcutAction.Scan];

    /// <summary>F3 — Dosya içe aktar / import files.</summary>
    public static KeyGesture ImportFiles => Gestures[ShortcutAction.ImportFiles];

    /// <summary>F4 — Tarayıcı listesini yenile / refresh the scanner list.</summary>
    public static KeyGesture RefreshScanners => Gestures[ShortcutAction.RefreshScanners];

    public static string NewScanText => Live.NewScanText;

    public static string ImportFilesText => Live.ImportFilesText;

    public static string RefreshScannersText => Live.RefreshScannersText;

    public static string ScanSettingsText => Live.ScanSettingsText;

    public static string ShelfText => Live.ShelfText;

    public static string SavePdfText => Live.SavePdfText;

    public static string HomeText => Live.HomeText;

    public static string Text(ShortcutAction action) => Live.Text(action);
}
