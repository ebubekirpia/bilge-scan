using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Export.Imaging;
using BilgeScan.Infrastructure.Storage;
using SkiaSharp;

namespace BilgeScan.Export.Tests;

public sealed class PrivacyTests
{
    [Theory]
    [InlineData(PrivacyMode.Blur)]
    [InlineData(PrivacyMode.Pixelate)]
    [InlineData(PrivacyMode.Mask)]
    public void Changes_only_selected_pixels_and_preserves_source(PrivacyMode mode)
    {
        const int w=80,h=60;
        var bytes=new byte[w*h*3];
        new Random(42).NextBytes(bytes);
        var before=bytes.ToArray();
        var r=PrivacyPixels.Apply(new PixelBuffer(bytes,w,h,3),[new(mode,.25,.25,.75,.75)],CancellationToken.None);
        Assert.Equal(before,bytes);
        Assert.NotEqual(before,r.Data);
        for(int y=0;y<h;y++)
        for(int x=0;x<w;x++)
        for(int c=0;c<3;c++)
        {
            int i=(y*w+x)*3+c;
            if(x<20||x>=60||y<15||y>=45) Assert.Equal(before[i],r.Data[i]);
            else if(mode==PrivacyMode.Mask) Assert.Equal(0,r.Data[i]);
        }
    }

    [Fact]
    public void Overlapping_visual_effects_cannot_reveal_masked_values()
    {
        const int w=100,h=100;
        var a=Enumerable.Repeat((byte)180,w*h).ToArray();
        var b=a.ToArray();
        for(int y=20;y<40;y++)for(int x=20;x<40;x++)b[y*w+x]=20;
        PrivacyRegion[] regions=[new(PrivacyMode.Blur,.1,.1,.6,.6),
            new(PrivacyMode.Pixelate,.15,.15,.7,.7),new(PrivacyMode.Mask,.2,.2,.4,.4)];
        var p=PrivacyPixels.Apply(new PixelBuffer(a,w,h,1),regions,CancellationToken.None);
        var q=PrivacyPixels.Apply(new PixelBuffer(b,w,h,1),regions,CancellationToken.None);
        Assert.Equal(p.Data,q.Data);
    }

    [Fact]
    public void Invalid_regions_and_cancellation_fail_closed()
    {
        var p=new PixelBuffer(new byte[100],10,10,1);
        Assert.Throws<ArgumentException>(()=>PrivacyPixels.Apply(p,[new(PrivacyMode.Mask,-.1,0,.5,.5)],CancellationToken.None));
        using var cts=new CancellationTokenSource();cts.Cancel();
        Assert.Throws<OperationCanceledException>(()=>PrivacyPixels.Apply(p,[new(PrivacyMode.Mask,0,0,1,1)],cts.Token));
    }

    [Fact]
    public async Task Real_engine_writes_lossless_masked_png_without_source_change()
    {
        var dir=Path.Combine(Path.GetTempPath(),"privacy-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path=Path.Combine(dir,"source.png");
            PngWriter.WriteRgb(path,Enumerable.Repeat((byte)180,100*80*3).ToArray(),100,80,300,CancellationToken.None);
            var original=File.ReadAllBytes(path);
            using var store=new SessionPageStore(Path.Combine(dir,"session"));
            var engine=new Naps2ImageEnhancer(TestPages.Context,store);
            var options=new EnhanceOptions(Privacy:[new(PrivacyMode.Mask,.2,.25,.8,.75)]);
            Assert.False(options.IsNoOp);
            var result=await engine.EnhanceAsync(path,300,options,CancellationToken.None);
            Assert.EndsWith(".png",result.Path,StringComparison.OrdinalIgnoreCase);
            using var bmp=SKBitmap.Decode(result.Path);
            Assert.NotNull(bmp);
            Assert.Equal(100,bmp.Width);Assert.Equal(80,bmp.Height);
            Assert.Equal(SKColors.Black,bmp.GetPixel(20,20));
            Assert.Equal(SKColors.Black,bmp.GetPixel(79,59));
            Assert.Equal(new SKColor(180,180,180),bmp.GetPixel(19,20));
            Assert.Equal(original,File.ReadAllBytes(path));
            await Assert.ThrowsAsync<EnhanceFailedException>(()=>engine.EnhanceAsync(path,300,options with { AutoCrop=true },CancellationToken.None));
        }
        finally{Directory.Delete(dir,true);}
    }
}