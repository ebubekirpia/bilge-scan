namespace BilgeScan.App.ViewModels;

/// <summary>
/// Küçük resim bellek bütçesi (OI-38): her küçük resim çözülmüş bitmap olarak bellekte durur (genişlik × yükseklik × 4 bayt).
/// Raf en çok 92 DIP genişlikte çizer (%250 ölçekte 230 piksel); bu yüzden varsayılan çözme genişliği 240'tır. Belge büyüdükçe
/// toplam küçük resim belleği <see cref="BudgetBytes"/> ile sınırlanır: sayfa sayısına göre genişlik küçülür (alt sınır
/// <see cref="MinDecodeWidth"/>). Önceden çözülmüş küçük resimler değişmez; yeni eklenenler güncel genişlikle çözülür.
/// Thumbnail memory budget: decode width shrinks as the document grows so the total stays bounded.
/// </summary>
public static class ThumbnailSizing
{
    public const int MaxDecodeWidth = 240;
    public const int MinDecodeWidth = 96;

    /// <summary>Tüm küçük resimler için hedef üst sınır / target ceiling for all thumbnails together.</summary>
    public const long BudgetBytes = 160L << 20;

    private const double AspectRatio = 1.414; // A4 / A4 portrait
    private static int _current = MaxDecodeWidth;

    /// <summary>Şu an yeni küçük resimlerin çözüleceği genişlik / width for new thumbnails.</summary>
    public static int Current => Volatile.Read(ref _current);

    /// <summary>Belgede <paramref name="pageCount"/> sayfa varken çözme genişliği / decode width for a document of this size.</summary>
    public static int WidthFor(int pageCount)
    {
        if (pageCount <= 1)
        {
            return MaxDecodeWidth;
        }

        var width = (int)Math.Sqrt(BudgetBytes / (pageCount * 4.0 * AspectRatio));
        return Math.Clamp(width, MinDecodeWidth, MaxDecodeWidth);
    }

    /// <summary>Belge boyutu değişince çağrılır / call when the document size changes.</summary>
    public static void Update(int pageCount) => Volatile.Write(ref _current, WidthFor(pageCount));
}
