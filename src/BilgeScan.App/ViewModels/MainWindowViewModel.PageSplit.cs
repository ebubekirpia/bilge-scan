using Avalonia;
using BilgeScan.App.Localization;
using BilgeScan.Core.Documents;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isPageSplitOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SplitPreviewWidth), nameof(SplitPreviewHeight), nameof(SplitImageWidth),
        nameof(SplitImageHeight), nameof(SplitLineMargin))]
    private PageItemViewModel? _splitPage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SplitLineMargin))]
    private bool _splitVertical = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SplitLineMargin), nameof(SplitPercentText))]
    private double _splitPercent = 50;

    private double SplitScale => SplitPage is { } p ? Math.Min(340.0 / Math.Max(1, p.DisplayPixelWidth),
        270.0 / Math.Max(1, p.DisplayPixelHeight)) : 1;
    public double SplitPreviewWidth => (SplitPage?.DisplayPixelWidth ?? 1) * SplitScale;
    public double SplitPreviewHeight => (SplitPage?.DisplayPixelHeight ?? 1) * SplitScale;
    public double SplitImageWidth => (SplitPage?.PixelWidth ?? 1) * SplitScale;
    public double SplitImageHeight => (SplitPage?.PixelHeight ?? 1) * SplitScale;
    public string SplitPercentText => $"{SplitPercent:0}%";
    public Thickness SplitLineMargin => SplitVertical
        ? new Thickness(SplitPreviewWidth * SplitPercent / 100, 0, 0, 0)
        : new Thickness(0, SplitPreviewHeight * SplitPercent / 100, 0, 0);

    private bool CanOpenPageSplit => CanEditPages && !IsAnyDialogOpen &&
        _documents?.Enhancer?.SupportsPageSplit == true &&
        EditTargets is [var p] && !p.IsDemo && p.VectorPdfPath is null &&
        p.PixelWidth > 1 && p.PixelHeight > 1;

    [RelayCommand(CanExecute = nameof(CanOpenPageSplit))]
    private void OpenPageSplit()
    {
        if (!CanOpenPageSplit) return;
        SplitPage = EditTargets[0];
        SplitVertical = true;
        SplitPercent = 50;
        IsPageSplitOpen = true;
    }

    [RelayCommand]
    private void ClosePageSplit()
    {
        IsPageSplitOpen = false;
        SplitPage = null;
    }

    [RelayCommand]
    private async Task ApplyPageSplit()
    {
        if (!IsPageSplitOpen || IsBusy || IsScanInProgress || SplitPage is not { } source ||
            !Pages.Contains(source) || _documents?.Enhancer is not { SupportsPageSplit: true } enhancer)
            return;

        var vertical = SplitVertical;
        var fraction = SplitPercent / 100;
        if (!double.IsFinite(fraction) || fraction < .05 || fraction > .95) return;
        ClosePageSplit();
        (EnhancedImage First, EnhancedImage Second)? result = null;
        var loc = Localizer.Instance;
        var error = await RunBusyAsync(loc["PageSplit_Busy"], async (_, ct) =>
        {
            try
            {
                result = await enhancer.SplitPageAsync(source.ImagePath, source.Dpi, source.Rotation,
                    vertical, fraction, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is EnhanceFailedException or ArgumentException or NotSupportedException)
            {
                throw new IOException("Page split failed.", ex);
            }
        }).ConfigureAwait(true);

        if (error is not null || result is null || !Pages.Contains(source))
        {
            if (result is { } failed)
            {
                _deletePageFile?.Invoke(failed.First.Path);
                _deletePageFile?.Invoke(failed.Second.Path);
            }
            SetScanMessage(loc["PageSplit_Failed"], null, isError: true);
            return;
        }

        var images = result.Value;
        PageItemViewModel Make(EnhancedImage image, bool separator) =>
            new(image.Path, image.Width, image.Height, TryDecodeThumbnail(image.Path), isDemo: false)
            {
                Dpi = source.Dpi,
                Rotation = source.Rotation,
                HasSeparatorAfter = separator,
                LostFeatures = source.LostFeatures,
            };
        var first = Make(images.First, false);
        var second = Make(images.Second, source.HasSeparatorAfter);
        var slices = Capture().Slices.Select(s => new GroupSlice(s.Group,
            s.Pages.SelectMany(p => ReferenceEquals(p, source) ? new[] { first, second } : new[] { p }).ToArray())).ToArray();
        _knownPages.Add(first);
        _knownPages.Add(second);
        if (!Commit(slices, rotate: null, focus: first, keepSelection: false))
        {
            foreach (var page in new[] { first, second })
            {
                _knownPages.Remove(page);
                page.Dispose();
                _deletePageFile?.Invoke(page.ImagePath);
            }
            return;
        }
        SelectedPages.Add(first);
        SelectedPages.Add(second);
        SetScanMessage(loc["PageSplit_Done"], null, isError: false);
    }
}
