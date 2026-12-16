using BilgeScan.App.Localization;
using BilgeScan.Core.Documents;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Korunamayan PDF özelliklerinin kayıt öncesi bildirimi (R2, OI-41). İçe aktarılan PDF'in yer imleri, form alanı etkileşimi,
/// belge içi bağlantıları, dijital imzası veya gömülü içeriği sayfa tabanlı kayıtta aktarılamaz; bu sessizce kaybolmaz:
/// kullanıcıya açıkça sorulur ve varsayılan davranış İPTALdir. Özgün dosyaya dokunulmaz.
/// Pre-save notice for PDF features page-based saving cannot keep; default is cancel; the original is never touched.
/// </summary>
public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnyDialogOpen), nameof(IsConfirmOpen))]
    private bool _isLossConfirmOpen;

    [ObservableProperty]
    private string _lossBodyText = string.Empty;

    private TaskCompletionSource<bool>? _lossAnswer;

    /// <summary>Kaydedilecek sayfaların korunamayan özelliklerinin birleşimi / union of lost features over the pages.</summary>
    internal static PdfFeatureLoss LostFeaturesOf(IEnumerable<PageItemViewModel> pages) =>
        pages.Aggregate(PdfFeatureLoss.None, (all, page) => all | page.LostFeatures);

    internal static string DescribeLoss(PdfFeatureLoss lost)
    {
        var loc = Localizer.Instance;
        var lines = new List<string>();
        foreach (var (flag, key) in new[]
        {
            (PdfFeatureLoss.Forms, "Loss_Forms"), (PdfFeatureLoss.Bookmarks, "Loss_Bookmarks"),
            (PdfFeatureLoss.InternalLinks, "Loss_Links"), (PdfFeatureLoss.Signature, "Loss_Signature"),
            (PdfFeatureLoss.ActiveContent, "Loss_Active"), (PdfFeatureLoss.Unknown, "Loss_Unknown"),
        })
        {
            if ((lost & flag) != 0)
            {
                lines.Add("• " + loc[key]);
            }
        }

        return string.Join('\n', lines);
    }

    /// <summary>Kayıt öncesi onay: özellik kaybı yoksa true; varsa kullanıcı "Yine de kaydet" derse true, aksi halde false.</summary>
    internal Task<bool> ConfirmFeatureLossAsync(IReadOnlyList<PageItemViewModel> pages) =>
        ConfirmFeatureLossAsync(LostFeaturesOf(pages));

    internal async Task<bool> ConfirmFeatureLossAsync(PdfFeatureLoss lost)
    {
        if (lost == PdfFeatureLoss.None)
        {
            return true;
        }

        LossBodyText = Localizer.Instance.Format("Loss_Body_Format", DescribeLoss(lost));
        _lossAnswer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        IsLossConfirmOpen = true;
        try
        {
            return await _lossAnswer.Task.ConfigureAwait(true);
        }
        finally
        {
            IsLossConfirmOpen = false;
            _lossAnswer = null;
        }
    }

    [RelayCommand]
    private void AcceptLoss() => _lossAnswer?.TrySetResult(true);

    [RelayCommand]
    private void CancelLoss() => _lossAnswer?.TrySetResult(false);
}
