using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Export.Imaging;
using BilgeScan.Infrastructure.Storage;
using ZXing;

namespace BilgeScan.Export.Tests;

public class BarcodeRecognitionTests
{
    private static PixelBuffer Code(BarcodeFormat format, string text, int width, int height)
    {
        var matrix = new MultiFormatWriter().encode(text, format, width, height,
            new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = 12 });
        var bytes = new byte[matrix.Width * matrix.Height];
        for (int y = 0; y < matrix.Height; y++)
            for (int x = 0; x < matrix.Width; x++)
                bytes[y * matrix.Width + x] = matrix[x,y] ? (byte)0 : (byte)255;
        return new PixelBuffer(bytes, matrix.Width, matrix.Height, 1);
    }

    [Theory]
    [InlineData(BarcodeFormat.QR_CODE, "https://example.invalid/receipt/42", 280, 280)]
    [InlineData(BarcodeFormat.CODE_128, "BILGE-SN-2026-12345", 620, 160)]
    [InlineData(BarcodeFormat.EAN_13, "5901234123457", 480, 160)]
    [InlineData(BarcodeFormat.DATA_MATRIX, "BILGE-DATA-42", 220, 220)]
    public void Decodes_real_generated_codes(BarcodeFormat format, string text, int w, int h)
    {
        var found = BarcodeRecognition.Read(Code(format,text,w,h),CancellationToken.None);
        Assert.Contains(found,r=>r.Text==text && r.Format==format.ToString());
    }

    [Fact]
    public void Multiple_qr_codes_and_blank_image()
    {
        var a=Code(BarcodeFormat.QR_CODE,"BILGE-LEFT",220,220);
        var b=Code(BarcodeFormat.QR_CODE,"BILGE-RIGHT",220,220);
        const int w=600,h=320;
        var data=Enumerable.Repeat((byte)255,w*h).ToArray();
        for(var y=0;y<a.Height;y++)
        {
            Array.Copy(a.Data,y*a.Width,data,(y+50)*w+30,a.Width);
            Array.Copy(b.Data,y*b.Width,data,(y+50)*w+350,b.Width);
        }
        var codes=BarcodeRecognition.Read(new PixelBuffer(data,w,h,1),CancellationToken.None);
        Assert.Contains(codes,c=>c.Text=="BILGE-LEFT");
        Assert.Contains(codes,c=>c.Text=="BILGE-RIGHT");
        Assert.Empty(BarcodeRecognition.Read(new PixelBuffer(Enumerable.Repeat((byte)255,10000).ToArray(),100,100,1),CancellationToken.None));
    }

    [Fact]
    public async Task Real_image_pipeline_is_read_only_and_cancellation_is_honored()
    {
        var dir=TestPages.NewDir("barcode");
        using var store=new SessionPageStore(Path.Combine(dir,"sessions"));
        try
        {
            var pixels=Code(BarcodeFormat.QR_CODE,"https://example.invalid",300,300);
            var path=Path.Combine(dir,"source.png");
            PngWriter.WriteRgb(path,PrivacyPixels.AsRgb(pixels),pixels.Width,pixels.Height,300,TestContext.Current.CancellationToken);
            var before=File.ReadAllBytes(path);
            var engine=new Naps2ImageEnhancer(TestPages.Context,store);
            Assert.True(engine.SupportsBarcodeRecognition);
            var values=await engine.RecognizeBarcodesAsync(path,TestContext.Current.CancellationToken);
            Assert.Equal("https://example.invalid",Assert.Single(values).Text);
            Assert.Equal(before,File.ReadAllBytes(path));
            using var cts=new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>engine.RecognizeBarcodesAsync(path,cts.Token));
        }
        finally
        {
            store.Dispose();
            Directory.Delete(dir,true);
        }
    }
}
