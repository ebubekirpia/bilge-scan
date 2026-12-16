using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export.Imaging;

namespace BilgeScan.Export.Tests;

public sealed class DocumentEdgeProposalTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Detects_small_dark_card_even_when_near_the_edge(bool nearEdge)
    {
        const int w = 360, h = 480;
        var data = Enumerable.Repeat((byte)222, w*h*3).ToArray();
        int x0 = nearEdge ? 5 : 44, y0 = nearEdge ? 7 : 61;
        int x1 = x0 + 90, y1 = y0 + 143;
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            var i = (y*w+x)*3;
            data[i] = 18; data[i+1] = 45; data[i+2] = 75;
            if (y % 14 < 3 && x > x0+14 && x < x1-14 && y > y0+14 && y < y1-14)
                data[i] = data[i+1] = data[i+2] = 195;
        }
        var before = data.ToArray();
        var q = Assert.IsType<DocumentQuad>(DocumentEdgeProposal.Detect(new PixelBuffer(data,w,h,3), CancellationToken.None));
        Assert.InRange(q.TopLeft.X, (x0-5.0)/(w-1), (x0+5.0)/(w-1));
        Assert.InRange(q.TopLeft.Y, (y0-5.0)/(h-1), (y0+5.0)/(h-1));
        Assert.InRange(q.BottomRight.X, (x1-5.0)/(w-1), (x1+5.0)/(w-1));
        Assert.InRange(q.BottomRight.Y, (y1-5.0)/(h-1), (y1+5.0)/(h-1));
        Assert.Equal(before,data);
    }

    [Fact]
    public void Refuses_a_flat_or_clipped_rectangle()
    {
        const int w=240,h=320;
        var data=Enumerable.Repeat((byte)210,w*h).ToArray();
        Assert.Null(DocumentEdgeProposal.Detect(new PixelBuffer(data,w,h,1),CancellationToken.None));
        for(int y=0;y<200;y++)
        for(int x=35;x<200;x++) data[y*w+x]=20;
        Assert.Null(DocumentEdgeProposal.Detect(new PixelBuffer(data,w,h,1),CancellationToken.None));
    }

    [Fact]
    public void Refuses_two_separate_similarly_sized_dark_cards()
    {
        const int w=360,h=480;
        var data=Enumerable.Repeat((byte)222,w*h).ToArray();
        for(int y=100;y<243;y++)
        for(int x=40;x<130;x++) data[y*w+x]=data[y*w+x+190]=25;
        Assert.Null(DocumentEdgeProposal.Detect(new PixelBuffer(data,w,h,1),CancellationToken.None));
    }
}