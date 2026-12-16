using Avalonia.Media.Imaging;
using BilgeScan.App.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BilgeScan.App.ViewModels;

/// <summary>
/// Belge rafındaki bir sayfa. Yalnızca küçük resim bellekte tutulur; tam çözünürlüklü görüntü
/// diskte kalır ve sadece önizlenen sayfa için yüklenir (bkz. 01_ARCHITECTURE.md, bellek yönetimi).
/// A page on the document shelf. Only the thumbnail lives in memory; the full image stays on disk and is
/// loaded for the previewed page only.
/// </summary>
public sealed partial class PageItemViewModel : ObservableObject, IDisposable
{
    public const int ThumbnailDecodeWidth = ThumbnailSizing.MaxDecodeWidth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    private int _number;

    /// <summary>Ctrl/Shift ile seçildi mi? / selected with Ctrl/Shift?</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Önizlemede gösterilen sayfa mı? / is this the previewed page?</summary>
    [ObservableProperty]
    private bool _isCurrent;

    /// <summary>
    /// Saat yönünde döndürme (0/90/180/270). Tahribatsızdır: sayfa dosyası değişmez, kalite ve bit derinliği korunur;
    /// dışa aktarma motorları (P004) döndürmeyi yazarken uygular (D-053).
    /// Clockwise rotation; non-destructive — the page file never changes; export engines apply it.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsQuarterTurned), nameof(DisplayPixelWidth), nameof(DisplayPixelHeight))]
    private int _rotation;

    /// <summary>Sürükle-bırak hedefi: bu sayfanın önüne / dropping before this page.</summary>
    [ObservableProperty]
    private bool _isDropBefore;

    /// <summary>Sürükle-bırak hedefi: bu sayfanın arkasına / dropping after this page.</summary>
    [ObservableProperty]
    private bool _isDropAfter;

    [ObservableProperty]
    private Bitmap? _thumbnail;

    /// <summary>Bu sayfadan sonra ayraç var mı (PDF bölme noktası; sayfa değildir) / separator after this page.</summary>
    [ObservableProperty]
    private bool _hasSeparatorAfter;

    /// <summary>
    /// Boş sayfa adayı (profil ayarıyla özgün görüntü üzerinde otomatik bulundu); bilgi amaçlıdır, hiçbir şeyi
    /// silmez veya dışlamaz. Elle "Boş sayfaları bul" akışı bundan bağımsızdır.
    /// Blank-page candidate flagged automatically on the original image; informational only.
    /// </summary>
    [ObservableProperty]
    private bool _isBlankCandidate;

    /// <summary>
    /// P018A-R1: otomatik eğrilik/kırpma düzeltmesi öncesi ham görüntüye kalıcı başvuru; geri alma geçmişinden
    /// bağımsızdır (oturum sahipli). Sayfanın kendisi hâlâ ham ise null. Zincirleme: sonradan tekrar işlenen bir
    /// sayfada da bu alan hep İLK ham görüntüyü gösterir (bkz. ReplacePages/RestoreOriginalPage).
    /// Persistent reference to the raw image before automatic deskew/crop; independent of undo/redo. Null when
    /// this page is itself still the raw capture. Chains through further replacements to the first raw image.
    /// </summary>
    public string? OriginalImagePath { get; init; }

    public int OriginalPixelWidth { get; init; }

    public int OriginalPixelHeight { get; init; }

    public double OriginalDpi { get; init; }

    /// <summary>Özgüne dönülebilir mi? / can this page be restored to its raw capture?</summary>
    public bool HasOriginal => OriginalImagePath is not null;

    private long _fileBytes = -1;

    /// <summary>Sayfanın ait olduğu tarama grubu / the scan group the page belongs to.</summary>
    public ScanGroupViewModel? Group { get; set; }

    public PageItemViewModel(string imagePath, int pixelWidth, int pixelHeight, Bitmap? thumbnail, bool isDemo)
    {
        ImagePath = imagePath;
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
#pragma warning disable MVVMTK0034 // Kurulum / construction
        _thumbnail = thumbnail;
#pragma warning restore MVVMTK0034
        IsDemo = isDemo;
    }

    public string ImagePath { get; }

    /// <summary>Çözünürlük: PDF'te fiziksel sayfa ölçüsü buradan hesaplanır / DPI for the physical page size.</summary>
    public double Dpi { get; init; } = 300;

    /// <summary>İçe aktarılmış vektör PDF sayfası (varsa PDF çıktısında aynen kullanılır) / imported vector PDF page.</summary>
    public string? VectorPdfPath { get; init; }

    /// <summary>Kaynak PDF'in sayfa tabanlı kayıtta korunamayan özellikleri (R2, OI-41) / features of the source PDF that saving cannot keep.</summary>
    public BilgeScan.Core.Documents.PdfFeatureLoss LostFeatures { get; init; }

    /// <summary>Dışa aktarma için değişmez anlık görüntü / immutable snapshot for export.</summary>
    public BilgeScan.Core.Documents.ExportPage ToExportPage() =>
        new(ImagePath, PixelWidth, PixelHeight, Dpi, Rotation, VectorPdfPath);

    /// <summary>Dosyadaki (döndürülmemiş) genişlik / stored (unrotated) width.</summary>
    public int PixelWidth { get; }

    public int PixelHeight { get; }

    /// <summary>90° veya 270° döndürülmüş mü? / turned by a quarter?</summary>
    public bool IsQuarterTurned => Rotation % 180 != 0;

    /// <summary>Döndürme sonrası görünen genişlik / width as displayed after rotation.</summary>
    public int DisplayPixelWidth => IsQuarterTurned ? PixelHeight : PixelWidth;

    public int DisplayPixelHeight => IsQuarterTurned ? PixelWidth : PixelHeight;

    /// <summary>Diskteki dosya boyutu (geri alma geçmişi sınırı için) / file size, for the undo disk budget.</summary>
    public long FileBytes
    {
        get
        {
            if (_fileBytes < 0)
            {
                try
                {
                    _fileBytes = File.Exists(ImagePath) ? new FileInfo(ImagePath).Length : 0;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _fileBytes = 0;
                }
            }

            return _fileBytes;
        }
    }

    /// <summary>Saat yönünde çeyrek tur ekler / adds clockwise quarter turns.</summary>
    public void Rotate(int quarterTurns) => Rotation = (((Rotation / 90) + quarterTurns) % 4 + 4) % 4 * 90;

    /// <summary>
    /// Belgeden çıkarılan (geri alma geçmişinde bekleyen) sayfanın küçük resmi bellekten bırakılır; geri gelince
    /// yeniden okunur. Releases the thumbnail of a page that only lives in the undo history.
    /// </summary>
    public void ReleaseThumbnail()
    {
        var old = Thumbnail;
        Thumbnail = null;
        old?.Dispose();
    }

    /// <summary>Arayüz incelemesi için üretilmiş sahte sayfa mı? / Synthetic page for UI review?</summary>
    public bool IsDemo { get; }

    public string Label => Localizer.Instance.Format("Page_Number_Format", Number);

    public void RefreshText() => OnPropertyChanged(nameof(Label));

    // ---------------------------------------------------------------- P019A: bağımsız metin tanıma önbelleği

    private BilgeScan.Core.Documents.OcrLanguage? _ocrCacheLanguage;
    private int _ocrCacheRotation;
    private BilgeScan.Core.Documents.OcrPageResult? _ocrCacheResult;

    /// <summary>
    /// Bu sayfa, döndürme ve dil için önbellekte sonuç var mı (sayfa değiştirilince/yeni nesne olunca önbellek
    /// kendiliğinden geçersizleşir; döndürme değişirse karşılaştırma eşleşmez). Is there a cached result for this
    /// page, rotation and language? A replaced page is a new instance (no stale cache); a rotation change simply
    /// no longer matches.
    /// </summary>
    public bool TryGetCachedOcr(BilgeScan.Core.Documents.OcrLanguage language, out BilgeScan.Core.Documents.OcrPageResult? result)
    {
        if (_ocrCacheLanguage == language && _ocrCacheRotation == Rotation)
        {
            result = _ocrCacheResult;
            return true;
        }

        result = null;
        return false;
    }

    public void SetCachedOcr(BilgeScan.Core.Documents.OcrLanguage language, BilgeScan.Core.Documents.OcrPageResult? result)
    {
        _ocrCacheLanguage = language;
        _ocrCacheRotation = Rotation;
        _ocrCacheResult = result;
    }

    public void Dispose() => ReleaseThumbnail();
}
