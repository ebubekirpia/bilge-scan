using BilgeScan.App.ViewModels;

namespace BilgeScan.Tests.Workspace;

/// <summary>P007A-R1 (OI-38): küçük resim belleği belge büyüklüğünden bağımsız olarak bütçeyle sınırlıdır.</summary>
public class ThumbnailBudgetTests
{
    [Theory]
    [InlineData(1, ThumbnailSizing.MaxDecodeWidth)]
    [InlineData(50, ThumbnailSizing.MaxDecodeWidth)]
    [InlineData(250, ThumbnailSizing.MaxDecodeWidth)]
    public void Ordinary_documents_keep_the_full_thumbnail_width(int pages, int expected) =>
        Assert.Equal(expected, ThumbnailSizing.WidthFor(pages));

    [Fact]
    public void Width_never_grows_with_the_page_count_and_stays_in_range()
    {
        var previous = int.MaxValue;
        for (var n = 1; n <= 2000; n++)
        {
            var width = ThumbnailSizing.WidthFor(n);
            Assert.InRange(width, ThumbnailSizing.MinDecodeWidth, ThumbnailSizing.MaxDecodeWidth);
            Assert.True(width <= previous);
            previous = width;
        }
    }

    [Fact]
    public void Total_thumbnail_memory_of_a_large_document_stays_within_the_budget()
    {
        // 2000 sayfa (içe aktarma sınırı): ham bitmap baytları (genişlik × yükseklik × 4) bütçeyi aşmaz
        foreach (var pages in new[] { 300, 500, 1000, 2000 })
        {
            var width = ThumbnailSizing.WidthFor(pages);
            var bytes = pages * (long)width * (long)Math.Round(width * 1.414) * 4;
            Assert.True(bytes <= ThumbnailSizing.BudgetBytes * 1.05, $"{pages} sayfa: {bytes / 1048576} MB");
        }

        // Önceki sabit 320 px ile 2000 sayfa ≈ 1,1 GB idi / the fixed 320 px width needed ≈1.1 GB for 2000 pages
        Assert.True(2000L * 320 * 453 * 4 > 1L << 30);
    }

    [Fact]
    public void Update_changes_the_width_used_for_new_thumbnails()
    {
        ThumbnailSizing.Update(2000);
        Assert.Equal(ThumbnailSizing.WidthFor(2000), ThumbnailSizing.Current);
        ThumbnailSizing.Update(3);
        Assert.Equal(ThumbnailSizing.MaxDecodeWidth, ThumbnailSizing.Current);
    }
}
