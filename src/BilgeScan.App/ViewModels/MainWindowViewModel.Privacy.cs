using BilgeScan.App.Localization;
using BilgeScan.Core.Documents;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private PrivacyMode? _privacyMode;
    private PrivacyRegion[] _privacyRegions = [];
    private string? _privacyMessage;
    public IReadOnlyList<PrivacyRegion> EditorPrivacyRegions => _privacyRegions;
    public PrivacyMode? EditorPrivacyMode => _privacyMode;
    public string? EditorPrivacyMessage => _privacyMessage;
    public bool HasEditorPrivacy => _privacyRegions.Length > 0;
    public bool IsEditorPrivacySession => _privacyMode is not null || HasEditorPrivacy;
    public bool IsEditorRegularToolsEnabled => IsEditorPixelToolsEnabled && !IsEditorPrivacySession;
    public bool IsEditorPrivacyOverlayVisible => IsEditorOpen && IsEditorPixelToolsEnabled && _privacyMode is not null
        && !EditorShowOriginal && !IsEditingDocumentCorners && !IsEditorRendering;

    private void NotifyPrivacy()
    {
        OnPropertyChanged(nameof(EditorPrivacyRegions));
        OnPropertyChanged(nameof(EditorPrivacyMode));
        OnPropertyChanged(nameof(EditorPrivacyMessage));
        OnPropertyChanged(nameof(HasEditorPrivacy));
        OnPropertyChanged(nameof(IsEditorPrivacySession));
        OnPropertyChanged(nameof(IsEditorRegularToolsEnabled));
        OnPropertyChanged(nameof(IsEditorRectangularGeometryEnabled));
        OnPropertyChanged(nameof(IsEditorDeskewEnabled));
        OnPropertyChanged(nameof(IsEditorPrivacyOverlayVisible));
        OnPropertyChanged(nameof(IsEditorOverlayVisible));
        OnPropertyChanged(nameof(CanApplyEditorPreview));
    }

    [RelayCommand]
    private void StartEditorPrivacy(PrivacyMode mode)
    {
        if (!IsEditorOpen || !IsEditorPixelToolsEnabled || !Enum.IsDefined(mode)) return;
        if (IsEditorRendering || IsEditingDocumentCorners || !(BuildEditorOptions(true) with { Privacy = null }).IsNoOp)
        {
            _privacyMessage = Localizer.Instance["Privacy_Separate"];
            NotifyPrivacy();
            return;
        }
        _privacyMode=mode;
        _privacyMessage=Localizer.Instance[mode==PrivacyMode.Mask ? "Privacy_MaskHint" : "Privacy_VisualHint"];
        NotifyPrivacy();
    }

    public void CompleteEditorPrivacy(CropBox box)
    {
        if (!IsEditorPrivacyOverlayVisible || _privacyMode is not { } mode || _privacyRegions.Length>=100) return;
        var region=new PrivacyRegion(mode,box.Left,box.Top,box.Right,box.Bottom);
        if(!region.IsValid)return;
        _privacyRegions=[.._privacyRegions,region];
        // The previous bitmap is not evidence that the new selection was rendered.
        IsEditorRendering=true;
        NotifyPrivacy();
        CommitEditorHistory();
        _=RefreshEditorPreviewAsync();
    }

    [RelayCommand]
    private void ClearEditorPrivacy()
    {
        ResetPrivacyFields();
        CommitEditorHistory();
        _=RefreshEditorPreviewAsync();
    }

    private void ResetPrivacyFields()
    {
        _privacyMode=null;
        _privacyRegions=[];
        _privacyMessage=null;
        NotifyPrivacy();
    }

    private void RestorePrivacyRegions(PrivacyRegion[] regions)
    {
        _privacyRegions=regions;
        _privacyMode=regions.Length>0 ? regions[^1].Mode : null;
        _privacyMessage=_privacyMode is { } mode ? Localizer.Instance[mode==PrivacyMode.Mask?"Privacy_MaskHint":"Privacy_VisualHint"] : null;
        NotifyPrivacy();
    }
}
