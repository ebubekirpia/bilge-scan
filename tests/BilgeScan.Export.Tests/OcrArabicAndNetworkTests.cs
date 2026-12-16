using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Ocr;

namespace BilgeScan.Export.Tests;

public class OcrArabicAndNetworkTests
{
    [Fact]
    public async Task Explicit_real_download_verifies_official_pack_in_isolated_directory()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("BILGESCAN_TEST_OCR_DOWNLOAD")=="1",
            "Explicit online test only.");
        var dir=TestPages.NewDir("ocr-network");
        try
        {
            await OcrLanguagePacks.InstallAsync(dir,OcrLanguage.German,TestContext.Current.CancellationToken);
            Assert.True(OcrLanguagePacks.IsVerified(dir,OcrLanguagePacks.Get(OcrLanguage.German)));
            Assert.Single(Directory.GetFiles(dir));
        }
        finally {Directory.Delete(dir,true);}
    }

    [Fact]
    public async Task Arabic_model_recognizes_connected_arabic_letters()
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(6, 1))
        {
            Assert.Skip("Windows GDI Arabic shaping fixture.");
            return;
        }
        var fixtures=Environment.GetEnvironmentVariable("BILGESCAN_OCR_FIXTURES");
        Assert.SkipUnless(!string.IsNullOrEmpty(fixtures),"Official OCR fixtures required.");
        var dir=TestPages.NewDir("ocr-arabic");
        try
        {
            var packs=Path.Combine(dir,"packs");
            Directory.CreateDirectory(packs);
            File.Copy(Path.Combine(fixtures!,"ara.traineddata"),Path.Combine(packs,"ara.traineddata"));
            var recognizer=TesseractLocator.TryCreate(TestPages.Context,Path.Combine(dir,"work"),additionalDataDirectory:packs);
            Assert.SkipUnless(recognizer is not null,"Local OCR required.");
            var path=Path.Combine(dir,"arabic.png");
            using(var bitmap=new System.Drawing.Bitmap(1500,850,System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            using(var graphics=System.Drawing.Graphics.FromImage(bitmap))
            using(var font=new System.Drawing.Font("Arial",64,System.Drawing.FontStyle.Regular,System.Drawing.GraphicsUnit.Pixel))
            using(var format=new System.Drawing.StringFormat(System.Drawing.StringFormatFlags.DirectionRightToLeft))
            {
                graphics.Clear(System.Drawing.Color.White);
                graphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                for(var y=100;y<600;y+=120)
                    graphics.DrawString("\u0641\u0627\u062a\u0648\u0631\u0629 \u0631\u0642\u0645 12345",font,System.Drawing.Brushes.Black,
                        new System.Drawing.RectangleF(100,y,1300,100),format);
                bitmap.Save(path,System.Drawing.Imaging.ImageFormat.Png);
            }
            var result=Assert.IsType<OcrPageResult>(await recognizer!.RecognizeAsync(path,0,new OcrOptions(OcrLanguage.Arabic),TestContext.Current.CancellationToken));
            Assert.Contains("\u0641\u0627\u062a\u0648\u0631\u0629",OcrTextFormatter.ToText(result),StringComparison.Ordinal);
            var target=Path.Combine(dir,"searchable.pdf");
            var exporter=new Naps2DocumentExporter(TestPages.Context,Path.Combine(dir,"pdf"),recognizer);
            var report=await exporter.ExportPdfAsync([new ExportPage(path,1500,850,200,0)],target,new PdfExportOptions(PdfQualityProfile.High,new OcrOptions(OcrLanguage.Arabic)),null,TestContext.Current.CancellationToken);
            Assert.Equal(1,report.OcrPages);
            Assert.Contains("\u0641\u0627\u062a\u0648\u0631\u0629",PdfTextReader.Join(Assert.Single(PdfTextReader.Read(target))),StringComparison.Ordinal);
        }
        finally {Directory.Delete(dir,true);}
    }
}
