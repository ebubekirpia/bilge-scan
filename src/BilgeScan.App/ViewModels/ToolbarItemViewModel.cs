using System.Windows.Input;
using BilgeScan.App.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Üst araç çubuğundaki bir düğme. Henüz geliştirilmemiş özellikler <see cref="PlannedPhase"/> taşır;
/// bunlar devre dışı görünür ve ipucunda hangi aşamada geleceği yazar (çalışıyormuş gibi gösterilmez).
/// A toolbar button. Features not built yet carry <see cref="PlannedPhase"/>: they render disabled and the
/// tooltip names the phase that will deliver them (never pretend to work).
/// </summary>
public sealed class ToolbarItemViewModel : ObservableObject
{
    private readonly string _labelKey;
    private readonly string _toolTipKey;

    public ToolbarItemViewModel(
        string id,
        string iconKey,
        string labelKey,
        string toolTipKey,
        ICommand command,
        string? plannedPhase = null,
        bool isPrimary = false)
    {
        Id = id;
        IconKey = iconKey;
        _labelKey = labelKey;
        _toolTipKey = toolTipKey;
        Command = command;
        PlannedPhase = plannedPhase;
        IsPrimary = isPrimary;
    }

    public string Id { get; }

    public string IconKey { get; }

    public ICommand Command { get; }

    /// <summary>Özelliğin geleceği aşama (ör. "P004"); null ise özellik mevcuttur.</summary>
    public string? PlannedPhase { get; }

    public bool IsImplemented => PlannedPhase is null;

    public bool IsPrimary { get; }

    public string Label => Localizer.Instance[_labelKey];

    public string ToolTip => IsImplemented
        ? Localizer.Instance[_toolTipKey]
        : Localizer.Instance.Format("NotAvailable_Format", Localizer.Instance[_toolTipKey], PlannedPhase);

    public void Refresh()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(ToolTip));
    }
}

/// <summary>Araç çubuğu grup ayırıcısı / toolbar group separator.</summary>
public sealed class ToolbarSeparatorViewModel;
