using CommunityToolkit.Mvvm.ComponentModel;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Açılır liste veya segment kontrolündeki tek seçenek. Görünen metin dil değişince yenilenir.
/// A single option in a combo box or segmented control; its text refreshes on language change.
/// </summary>
public sealed class OptionItem : ObservableObject
{
    private readonly Func<string> _display;
    private readonly Func<string?>? _toolTip;

    public OptionItem(object value, Func<string> display, Func<string?>? toolTip = null)
    {
        Value = value;
        _display = display;
        _toolTip = toolTip;
    }

    public object Value { get; }

    private bool _isEnabled = true;
    private string? _disabledReason;

    /// <summary>Cihaz bu seçeneği destekliyor mu? / does the device support this option?</summary>
    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }

    /// <summary>Devre dışı nedeni (ipucu) / why the option is disabled.</summary>
    public string? DisabledReason
    {
        get => _disabledReason;
        set
        {
            if (SetProperty(ref _disabledReason, value))
            {
                OnPropertyChanged(nameof(ToolTip));
            }
        }
    }

    public string Display => _display();

    public string? ToolTip => IsEnabled ? _toolTip?.Invoke() : DisabledReason ?? _toolTip?.Invoke();

    public void Refresh()
    {
        OnPropertyChanged(nameof(Display));
        OnPropertyChanged(nameof(ToolTip));
    }

    public override string ToString() => Display;
}
