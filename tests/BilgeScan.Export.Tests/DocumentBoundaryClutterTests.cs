using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export.Imaging;

namespace BilgeScan.Export.Tests;

public class DocumentBoundaryClutterTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Card_on_colored_table_does_not_extend_to_table_edge(bool dark)
    {
        const int w = 320, h = 560;
        var data = new byte[w*h*3];
        // A small lower-frame card above a strong horizontal table edge.
        // Short shadow/reflection streaks continue the card's sides into the background.
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var (r,g,b) = y >= 470 ? (24,22,30) : (202,73,60);
            if (y is >= 466 and < 470) (r,g,b) = (245,216,190);
            var left = 45 - (y-260)*.045;
            var right = 264 + (y-260)*.06;
            if (y is >= 260 and <= 410 && x >= left && x <= right)
            {
                (r,g,b) = dark ? (35,85,135) : (160,202,226);
                if (y > 280 && y < 394 && x > 65 && x < 235 && y % 19 < 4)
                    (r,g,b) = dark ? (175,180,190) : (45,62,75);
            }
            else if (y > 410 && y < 470 && (Math.Abs(x-left)<2 || Math.Abs(x-right)<2))
                (r,g,b) = (110,40,35);
            var i=(y*w+x)*3;
            data[i]=(byte)r; data[i+1]=(byte)g; data[i+2]=(byte)b;
        }
        var q=Assert.IsType<DocumentQuad>(DocumentPerspective.Detect(new PixelBuffer(data,w,h,3),CancellationToken.None));
        Assert.InRange(q.TopLeft.Y, .44,.49);
        Assert.InRange(q.TopRight.Y, .44,.49);
        Assert.InRange(q.BottomLeft.Y, .70,.76);
        Assert.InRange(q.BottomRight.Y, .70,.76);
    }

    [Fact]
    public void Open_sides_must_not_be_closed_by_unrelated_table_edge()
    {
        const int w=320,h=560;
        var data = new byte[w*h*3];
        for(var y=0;y<h;y++)
        for(var x=0;x<w;x++)
        {
            var (r,g,b)=y>=470?(25,25,30):(202,73,60);
            // Incomplete outline only: the lower half has no matching side boundary.
            if(y>=260 && y<264 && x>=45 && x<=264 ||
               y>=260 && y<=365 && (x>=45 && x<49 || x>=260 && x<=264))
                (r,g,b)=(35,85,135);
            var i=(y*w+x)*3; data[i]=(byte)r;data[i+1]=(byte)g;data[i+2]=(byte)b;
        }
        Assert.Null(DocumentPerspective.Detect(new PixelBuffer(data,w,h,3),CancellationToken.None));
    }
}
