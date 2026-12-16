using System.IO.Compression;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Export.Imaging;
using BilgeScan.Infrastructure.Ocr;
using BilgeScan.Infrastructure.Storage;
using SkiaSharp;

namespace BilgeScan.Export.Tests;

public sealed class PrivacyPdfTests
{
    [Fact]
    public async Task Exported_pdf_contains_only_redacted_pixels_and_no_original_metadata()
    {
        var dir=TestPages.NewDir("privacy-pdf");
        try
        {
            const int w=200,h=120;
            var source=Path.Combine(dir,"source.png");
            var pixels=new byte[w*h*3];
            new Random(31).NextBytes(pixels);
            PngWriter.WriteRgb(source,pixels,w,h,200,CancellationToken.None);
            var original=File.ReadAllBytes(source);
            using var store=new SessionPageStore(Path.Combine(dir,"session"));
            var masked=await new Naps2ImageEnhancer(TestPages.Context,store).EnhanceAsync(source,200,
                new EnhanceOptions(Privacy:[new(PrivacyMode.Mask,.2,.25,.8,.75)]),CancellationToken.None);
            var pdf=Path.Combine(dir,"new.pdf");
            await new Naps2DocumentExporter(TestPages.Context,dir).ExportPdfAsync(
                [new ExportPage(masked.Path,w,h,200,0)],pdf,null,CancellationToken.None);
            var embedded=Assert.Single(Assert.Single(PdfInspector.Read(pdf)).Images);
            Assert.Equal("/FlateDecode",embedded.Filter);
            Assert.Equal("/DeviceRGB",embedded.ColorSpace);
            Assert.Equal(8,embedded.BitsPerComponent);
            using var z=new ZLibStream(new MemoryStream(embedded.Raw),CompressionMode.Decompress);
            using var raw=new MemoryStream();
            z.CopyTo(raw);
            var bytes=raw.ToArray();
            Assert.Equal(h*(w*3+1),bytes.Length);
            for(int y=0;y<h;y++)
            {
                Assert.Equal(0,bytes[y*(w*3+1)]);
                for(int x=0;x<w;x++)
                for(int c=0;c<3;c++)
                    Assert.Equal(x>=40&&x<160&&y>=30&&y<90 ? (byte)0 : pixels[(y*w+x)*3+c],bytes[y*(w*3+1)+1+x*3+c]);
            }
            Assert.Empty(Assert.Single(PdfTextReader.Read(pdf)));
            Assert.Equal(original,File.ReadAllBytes(source));
        }
        finally {Directory.Delete(dir,true);}
    }

    [Fact]
    public async Task Searchable_pdf_recognizes_only_visible_text_after_mask()
    {
        var dir=TestPages.NewDir("privacy-ocr");
        try
        {
            const int w=1200,h=800;
            var source=Path.Combine(dir,"source.png");
            using(var bitmap=new SKBitmap(new SKImageInfo(w,h,SKColorType.Rgba8888,SKAlphaType.Opaque)))
            {
                using var canvas=new SKCanvas(bitmap);
                canvas.Clear(SKColors.White);
                using var font=new SKFont(SKTypeface.Default,64);
                using var paint=new SKPaint{Color=SKColors.Black,IsAntialias=true};
                canvas.DrawText("PUBLIC DOCUMENT",80,160,SKTextAlign.Left,font,paint);
                canvas.DrawText("SECRET NUMBER 849273",80,430,SKTextAlign.Left,font,paint);
                using var image=SKImage.FromBitmap(bitmap);
                using var data=image.Encode(SKEncodedImageFormat.Png,100);
                File.WriteAllBytes(source,data.ToArray());
            }
            var original=File.ReadAllBytes(source);
            var recognizer=TesseractLocator.TryCreate(TestPages.Context,Path.Combine(dir,"ocrwork"));
            Assert.NotNull(recognizer);
            Assert.True(recognizer.Availability.Supports(OcrLanguage.TurkishEnglish));
            var exporter=new Naps2DocumentExporter(TestPages.Context,Path.Combine(dir,"work"),recognizer);
            var options=new PdfExportOptions(PdfQualityProfile.High,new OcrOptions(OcrLanguage.TurkishEnglish));
            var before=Path.Combine(dir,"before.pdf");
            await exporter.ExportPdfAsync([new ExportPage(source,w,h,200,0)],before,options,null,CancellationToken.None);
            Assert.Contains("849273",PdfTextReader.Join(Assert.Single(PdfTextReader.Read(before))),StringComparison.Ordinal);
            using var store=new SessionPageStore(Path.Combine(dir,"session"));
            var masked=await new Naps2ImageEnhancer(TestPages.Context,store).EnhanceAsync(source,200,
                new EnhanceOptions(Privacy:[new(PrivacyMode.Mask,.03,.38,.98,.64)]),CancellationToken.None);
            var after=Path.Combine(dir,"after.pdf");
            var result=await exporter.ExportPdfAsync([new ExportPage(masked.Path,w,h,200,0)],after,options,null,CancellationToken.None);
            Assert.Equal(1,result.OcrPages);
            Assert.Equal(0,result.OcrFailedPages);
            var text=PdfTextReader.Join(Assert.Single(PdfTextReader.Read(after)));
            Assert.Contains("PUBLIC",text,StringComparison.Ordinal);
            Assert.DoesNotContain("849273",text,StringComparison.Ordinal);
            Assert.DoesNotContain("SECRET",text,StringComparison.OrdinalIgnoreCase);
            Assert.Equal(original,File.ReadAllBytes(source));
            Assert.Single(Assert.Single(PdfInspector.Read(after)).Images);
        }
        finally {Directory.Delete(dir,true);}
    }
}