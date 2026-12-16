using Avalonia.Input;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>Ayarlar'daki tek kısayol satırı / one row in the shortcut settings.</summary>
public sealed partial class ShortcutRowViewModel : ObservableObject
{
    private readonly ShortcutMap _map;

    public ShortcutRowViewModel(ShortcutAction action, ShortcutMap map)
    {
        Action = action;
        _map = map;
    }

    public ShortcutAction Action { get; }

    public string Name => Localizer.Instance[$"Shortcut_Action_{Action}"];

    public string Text => _map.Text(Action);

    public bool IsCustom => _map.IsCustom(Action);

    [ObservableProperty]
    private bool _isCapturing;

    public void Refresh()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(IsCustom));
    }
}

/// <summary>
/// Kısayol yönetimi (OI-17): Ayarlar'da değiştirme, sıfırlama, çakışma denetimi ve kalıcılık. Sistem genelinde dinleyici yoktur;
/// değişiklikler yalnızca uygulama odaktayken geçerlidir.
/// Shortcut management in Settings: change, reset, in-app conflict check, persistence. No global keyboard hook.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private ShortcutRowViewModel? _capturing;

    public IReadOnlyList<ShortcutRowViewModel> ShortcutRows { get; private set; } = [];

    /// <summary>Son kısayol işleminin sonucu (uyarı veya bilgi) / last result message.</summary>
    [ObservableProperty]
    private string? _shortcutMessage;

    public bool IsCapturingShortcut => _capturing is not null || _capturingProfile is not null;

    private void InitializeShortcuts()
    {
        var map = AppShortcuts.Live;
        map.Load(_settings.Shortcuts);
        ShortcutRows = ShortcutMap.Customizable.Select(a => new ShortcutRowViewModel(a, map)).ToList();
        map.Changed += (_, _) =>
        {
            foreach (var row in ShortcutRows)
            {
                row.Refresh();
            }
        };
    }

    private void PersistShortcuts() => Persist(_settings with { Shortcuts = AppShortcuts.Live.Export() });

    [RelayCommand]
    private void BeginShortcutCapture(ShortcutRowViewModel? row)
    {
        CancelShortcutCapture();
        if (row is null)
        {
            return;
        }

        _capturing = row;
        row.IsCapturing = true;
        ShortcutMessage = Localizer.Instance["Shortcut_Press"];
        OnPropertyChanged(nameof(IsCapturingShortcut));
    }

    public void CancelShortcutCapture()
    {
        if (_capturing is null && _capturingProfile is null)
        {
            return;
        }

        if (_capturing is not null)
        {
            _capturing.IsCapturing = false;
            _capturing = null;
        }

        if (_capturingProfile is not null)
        {
            _capturingProfile.IsCapturing = false;
            _capturingProfile = null;
        }

        ShortcutMessage = null;
        OnPropertyChanged(nameof(IsCapturingShortcut));
    }

    /// <summary>
    /// Yakalama sırasında basılan tuşu işler. Dönüş: tuş işlendi mi (olay tüketilsin mi). Yalnızca değiştirici tuşlar beklemeye
    /// devam eder; Esc vazgeçer; uygunsuz atama ileti gösterir ve yakalamayı sürdürür.
    /// Handles a key pressed while capturing; returns whether the key was consumed.
    /// </summary>
    public bool HandleShortcutKey(Key key, KeyModifiers modifiers)
    {
        if (_capturingProfile is { } profileRow)
        {
            return HandleProfileShortcutKey(profileRow, key, modifiers);
        }

        if (_capturing is not { } row)
        {
            return false;
        }

        if (key == Key.Escape)
        {
            CancelShortcutCapture();
            return true;
        }

        var gesture = new KeyGesture(key, modifiers);
        var loc = Localizer.Instance;
        var result = AppShortcuts.Live.TryAssign(row.Action, gesture);
        switch (result.Outcome)
        {
            case ShortcutOutcome.ModifierOnly:
                return true;
            case ShortcutOutcome.Ok:
            case ShortcutOutcome.Unchanged:
                row.IsCapturing = false;
                _capturing = null;
                OnPropertyChanged(nameof(IsCapturingShortcut));
                if (result.Outcome == ShortcutOutcome.Ok)
                {
                    PersistShortcuts();
                }

                ShortcutMessage = loc.Format("Shortcut_Changed", row.Name, row.Text);
                return true;
            case ShortcutOutcome.Conflict:
                ShortcutMessage = loc.Format("Shortcut_Conflict", ConflictName(result));
                return true;
            case ShortcutOutcome.NeedsModifier:
                ShortcutMessage = loc["Shortcut_NeedsModifier"];
                return true;
            case ShortcutOutcome.KeyNotAllowed:
                ShortcutMessage = loc["Shortcut_KeyNotAllowed"];
                return true;
            default:
                ShortcutMessage = loc["Shortcut_Reserved"];
                return true;
        }
    }

    [RelayCommand]
    private void ResetShortcut(ShortcutRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        CancelShortcutCapture();
        AppShortcuts.Live.Reset(row.Action);
        PersistShortcuts();
        ShortcutMessage = Localizer.Instance.Format("Shortcut_WasReset", row.Name, row.Text);
    }

    [RelayCommand]
    private void ResetAllShortcuts()
    {
        CancelShortcutCapture();
        AppShortcuts.Live.ResetAll();
        PersistShortcuts();
        ShortcutMessage = null;
    }
}
