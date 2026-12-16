using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Export.Imaging;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.Export.Tests;

public class FreeRotationTests
{
    [Theory]
    [InlineData(30)]
    [InlineData(-30)]
    [InlineData(45)]
    [InlineData(-45)]
    public void Rotation_expands_canvas_and_moves_right_marker_in_correct_direction(double angle)
    {
        const int w = 101, h = 61;
        var bytes = Enumerable.Repeat((byte)255, w*h).ToArray();
        for(int y=26;y<=34;y++)
            for(int x=76;x<=84;x++) bytes[y*w+x]=0;
        var original = bytes.ToArray();
        var source = new PixelBuffer(bytes,w,h,1);
        var output = FreeRotation.Rotate(source,angle,CancellationToken.None);
        var rad = angle*Math.PI/180;
        Assert.Equal((int)Math.Ceiling(w*Math.Abs(Math.Cos(rad))+h*Math.Abs(Math.Sin(rad))),output.Width);
        Assert.Equal((int)Math.Ceiling(w*Math.Abs(Math.Sin(rad))+h*Math.Abs(Math.Cos(rad))),output.Height);
        double sum=0,sx=0,sy=0;
        for(int y=0;y<output.Height;y++)
            for(int x=0;x<output.Width;x++)
            {
                var ink=255-output.Data[y*output.Width+x];
                sum+=ink;
                sx+=ink*x;
                sy+=ink*y;
            }
        Assert.InRange(sum, 19500, 22000);
        Assert.InRange(sx/sum, (output.Width-1)/2.0+30*Math.Cos(rad)-.7,
            (output.Width-1)/2.0+30*Math.Cos(rad)+.7);
        Assert.InRange(sy/sum, (output.Height-1)/2.0+30*Math.Sin(rad)-.7,
            (output.Height-1)/2.0+30*Math.Sin(rad)+.7);
        Assert.Equal(original,bytes);
        Assert.Equal(255,output.Data[0]);
    }

    [Fact]
    public void Zero_angle_is_identity_and_cancel_is_honored()
    {
        var source = new PixelBuffer(new byte[100],10,10,1);
        Assert.Same(source,FreeRotation.Rotate(source,0,CancellationToken.None));
        Assert.True(new EnhanceOptions().IsNoOp);
        Assert.False(new EnhanceOptions(RotationDegrees: .1).IsNoOp);
        Assert.Equal(45,new EnhanceOptions(RotationDegrees: 100).Normalize().RotationDegrees);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(()=>FreeRotation.Rotate(source,12,cts.Token));
    }

    [Fact]
    public async Task Full_resolution_rotation_writes_png_with_dpi_and_keeps_source()
    {
        var dir=TestPages.NewDir("free-angle");
        using var store=new SessionPageStore(Path.Combine(dir,"sessions"));
        try
        {
            var path=Path.Combine(dir,"source.png");
            PngWriter.WriteRgb(path,Enumerable.Repeat((byte)120,101*61*3).ToArray(),101,61,300,TestContext.Current.CancellationToken);
            var original=File.ReadAllBytes(path);
            var enhancer=new Naps2ImageEnhancer(TestPages.Context,store);
            var result=await enhancer.EnhanceAsync(path,300,new EnhanceOptions(RotationDegrees:30),TestContext.Current.CancellationToken);
            var header=Assert.IsType<ImageHeader>(ImageHeader.TryRead(result.Path));
            Assert.Equal("png",header.Format);
            Assert.Equal((118,104),(header.Width,header.Height));
            Assert.InRange(header.Dpi,299.9,300.1);
            Assert.Equal(original,File.ReadAllBytes(path));
        }
        finally
        {
            store.Dispose();
            Directory.Delete(dir,true);
        }
    }
}
