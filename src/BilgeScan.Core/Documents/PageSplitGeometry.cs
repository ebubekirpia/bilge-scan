namespace BilgeScan.Core.Documents;

/// <summary>Maps a displayed split to two exact source pixel rectangles, in displayed reading order.</summary>
public static class PageSplitGeometry
{
    public readonly record struct Region(int X, int Y, int Width, int Height);

    public static (Region First, Region Second) Calculate(int width, int height, int rotation, bool vertical, double fraction)
    {
        if (width < 1 || height < 1 || !double.IsFinite(fraction) || fraction <= 0 || fraction >= 1 ||
            rotation is not (0 or 90 or 180 or 270))
            throw new ArgumentException("Invalid split geometry.");

        var sourceVertical = rotation is 0 or 180 ? vertical : !vertical;
        var reverse = rotation switch
        {
            90 => vertical,
            180 => true,
            270 => !vertical,
            _ => false,
        };
        var extent = sourceVertical ? width : height;
        if (extent < 2) throw new ArgumentException("Page too small to split.");
        var displayedFirst = Math.Clamp((int)Math.Round(extent * fraction), 1, extent - 1);
        var cut = reverse ? extent - displayedFirst : displayedFirst;
        var a = sourceVertical ? new Region(0, 0, cut, height) : new Region(0, 0, width, cut);
        var b = sourceVertical ? new Region(cut, 0, width - cut, height) : new Region(0, cut, width, height - cut);
        return reverse ? (b, a) : (a, b);
    }
}
