using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Export.Imaging;
using BilgeScan.Infrastructure.Storage;
using SkiaSharp;

namespace BilgeScan.Export.Tests;

public class QuickRotation180Tests
{
    [Theory]
    [InlineData(QuickOperation.RotateLeft, 270)]
    [InlineData(QuickOperation.RotateRight, 90)]
    [InlineData(QuickOperation.Rotate180, 180)]
    public async Task Output_rotation_matches_preview_angle_and_preserves_original(QuickOperation op, int angle)
    {
        const int w=50,h=30;
        var dir=TestPages.NewDir("quick-rotate-angle");
        using var store=new SessionPageStore(Path.Combine(dir,"sessions"));
        try
        {
            var source=Path.Combine(dir,"source.png");
            var rgb=new byte[w*h*3];
            for(var y=0;y<h;y++)
                for(var x=0;x<w;x++)
                {
                    var i=(y*w+x)*3;
                    rgb[i]=(byte)(x<20?240:40);
                    rgb[i+1]=(byte)(y<10?230:30);
                    rgb[i+2]=(byte)(x+y);
                }
            PngWriter.WriteRgb(source,rgb,w,h,300,TestContext.Current.CancellationToken);
            var before=File.ReadAllBytes(source);
            var processor=new QuickFileProcessor(new Naps2DocumentImporter(TestPages.Context,store),
                new Naps2DocumentExporter(TestPages.Context,store.TempDirectory),null);
            var target=Assert.Single(await processor.RunAsync(op,[source],false,TestContext.Current.CancellationToken));
            using var a=SKBitmap.Decode(source);
            using var b=SKBitmap.Decode(target);
            Assert.Equal(angle==180?(w,h):(h,w),(b.Width,b.Height));
            for(var y=0;y<h;y++)
                for(var x=0;x<w;x++)
                {
                    var (dx,dy)=angle switch
                    {
                        90=>(h-1-y,x),
                        180=>(w-1-x,h-1-y),
                        _=>(y,w-1-x),
                    };
                    Assert.Equal(a.GetPixel(x,y),b.GetPixel(dx,dy));
                }
            Assert.Equal(before,File.ReadAllBytes(source));
        }
        finally
        {
            store.Dispose();
            Directory.Delete(dir,true);
        }
    }
}
