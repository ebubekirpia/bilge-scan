using System.Net;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Ocr;
using SkiaSharp;

namespace BilgeScan.Export.Tests;

public class AdditionalOcrTests
{
    private sealed class FixtureHandler(byte[] payload) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal(HttpMethod.Get,request.Method);
            Assert.Null(request.Content);
            Assert.StartsWith("https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/" + OcrLanguagePacks.SourceCommit + "/",request.RequestUri!.AbsoluteUri,StringComparison.Ordinal);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) });
        }
    }

    private static string FixtureRoot()
    {
        var dir=Environment.GetEnvironmentVariable("BILGESCAN_OCR_FIXTURES");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir),"Optional official OCR fixtures not supplied.");
        return dir!;
    }

    [Theory]
    [InlineData(OcrLanguage.German,"deu")]
    [InlineData(OcrLanguage.French,"fra")]
    [InlineData(OcrLanguage.Spanish,"spa")]
    [InlineData(OcrLanguage.Italian,"ita")]
    [InlineData(OcrLanguage.Russian,"rus")]
    [InlineData(OcrLanguage.Arabic,"ara")]
    public async Task Official_pack_installs_atomically_and_reuses_verified_file(OcrLanguage language,string code)
    {
        var root=FixtureRoot();
        var dir=TestPages.NewDir("ocr-pack");
        try
        {
            Assert.Equal(code,new OcrOptions(language).TesseractCode);
            var payload=File.ReadAllBytes(Path.Combine(root,code+".traineddata"));
            var handler=new FixtureHandler(payload);
            using var client=new HttpClient(handler);
            await OcrLanguagePacks.InstallAsync(dir,language,client,TestContext.Current.CancellationToken);
            Assert.True(OcrLanguagePacks.IsVerified(dir,OcrLanguagePacks.Get(language)));
            await OcrLanguagePacks.InstallAsync(dir,language,client,TestContext.Current.CancellationToken);
            Assert.Equal(1,handler.Calls);
            Assert.Single(Directory.GetFiles(dir));
        }
        finally { Directory.Delete(dir,true); }
    }

    [Fact]
    public async Task Corrupt_pack_is_rejected_without_leaving_partial_files()
    {
        var dir=TestPages.NewDir("ocr-bad-pack");
        try
        {
            var pack=OcrLanguagePacks.Get(OcrLanguage.German);
            using var client=new HttpClient(new FixtureHandler(new byte[pack.Bytes]));
            await Assert.ThrowsAsync<IOException>(()=>OcrLanguagePacks.InstallAsync(dir,pack.Language,client,TestContext.Current.CancellationToken));
            Assert.Empty(Directory.GetFiles(dir));
            using var cts=new CancellationTokenSource(); cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>OcrLanguagePacks.InstallAsync(dir,pack.Language,client,cts.Token));
            Assert.Empty(Directory.GetFiles(dir));
        }
        finally { Directory.Delete(dir,true); }
    }

    [Theory]
    [InlineData(OcrLanguage.German,"deu","Rechnung Dokument Lieferung","Rechnung")]
    [InlineData(OcrLanguage.French,"fra","Facture Document Livraison","Facture")]
    [InlineData(OcrLanguage.Spanish,"spa","Factura Documento Entrega","Factura")]
    [InlineData(OcrLanguage.Italian,"ita","Fattura Documento Consegna","Fattura")]
    [InlineData(OcrLanguage.Russian,"rus","\u0414\u043e\u043a\u0443\u043c\u0435\u043d\u0442 \u0421\u0447\u0435\u0442","\u0414\u043e\u043a\u0443\u043c\u0435\u043d\u0442")]
    [InlineData(OcrLanguage.Arabic,"ara","2026 12345 67890","12345")]
    public async Task Real_recognizer_loads_optional_language_and_reads_synthetic_text(OcrLanguage language,string code,string line,string expected)
    {
        var root=FixtureRoot();
        var dir=TestPages.NewDir("ocr-real-extra");
        try
        {
            var packs=Path.Combine(dir,"packs");
            Directory.CreateDirectory(packs);
            var recognizer=TesseractLocator.TryCreate(TestPages.Context,Path.Combine(dir,"work"),additionalDataDirectory:packs);
            Assert.SkipUnless(recognizer is not null,"Local Tesseract and base language data are required.");
            Assert.False(recognizer!.Availability.Supports(language));
            File.Copy(Path.Combine(root,code+".traineddata"),Path.Combine(packs,code+".traineddata"));
            Assert.True(recognizer.Availability.Supports(language));
            var path=Path.Combine(dir,"sample.png");
            using var bitmap=new SKBitmap(new SKImageInfo(1654,1000,SKColorType.Rgba8888,SKAlphaType.Opaque));
            using(var canvas=new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.White);
                using var typeface=SKTypeface.FromFamilyName("Arial") ?? SKTypeface.Default;
                using var font=new SKFont(typeface,52);
                using var paint=new SKPaint { Color=SKColors.Black,IsAntialias=true };
                for(var y=150;y<=500;y+=100)canvas.DrawText(line,100,y,SKTextAlign.Left,font,paint);
            }
            using(var image=SKImage.FromBitmap(bitmap))
            using(var data=image.Encode(SKEncodedImageFormat.Png,100))File.WriteAllBytes(path,data.ToArray());
            var result=Assert.IsType<OcrPageResult>(await recognizer.RecognizeAsync(path,0,new OcrOptions(language),TestContext.Current.CancellationToken));
            Assert.Contains(expected,OcrTextFormatter.ToText(result),StringComparison.Ordinal);
            if(language==OcrLanguage.German)
            {
                var target=Path.Combine(dir,"searchable.pdf");
                var exporter=new Naps2DocumentExporter(TestPages.Context,Path.Combine(dir,"pdfwork"),recognizer);
                var report=await exporter.ExportPdfAsync([new ExportPage(path,1654,1000,200,0)],target,new PdfExportOptions(PdfQualityProfile.High,new OcrOptions(language)),null,TestContext.Current.CancellationToken);
                Assert.Equal(1,report.OcrPages);
                Assert.Contains(expected,PdfTextReader.Join(Assert.Single(PdfTextReader.Read(target))),StringComparison.Ordinal);
            }
        }
        finally { Directory.Delete(dir,true); }
    }
}
