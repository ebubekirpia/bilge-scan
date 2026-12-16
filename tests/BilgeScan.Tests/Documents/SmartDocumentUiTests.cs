using Avalonia.Headless.XUnit;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Export.Imaging;
using BilgeScan.Infrastructure.Naps2;
using BilgeScan.Infrastructure.Ocr;
using BilgeScan.Infrastructure.Storage;
using BilgeScan.Tests.Support;
using ZXing;

namespace BilgeScan.Tests.Documents;

public class SmartDocumentUiTests
{
    [AvaloniaFact]
    public async Task Barcode_dialog_reads_selected_page_and_never_changes_document()
    {
        TestHelpers.ResetGlobals();
        var dir=FakeDocumentServices.NewDir();
        using var store=new SessionPageStore(Path.Combine(dir,"sessions"));
        var context=ImageContextFactory.CreateForCurrentPlatform()!;
        var fake=new FakeDocumentServices();
        var engine=new Naps2ImageEnhancer(context,store);
        var (vm, _)=TestHelpers.CreateViewModel(AppSettings.Default with {HasCompletedOnboarding=true},
            showWelcome:false,documents:fake.Services with {Enhancer=engine});
        using(vm)
        {
            var matrix=new MultiFormatWriter().encode("https://example.invalid/42",BarcodeFormat.QR_CODE,280,280);
            var rgb=new byte[matrix.Width*matrix.Height*3];
            for(var y=0;y<matrix.Height;y++)
                for(var x=0;x<matrix.Width;x++)
                    for(var c=0;c<3;c++)rgb[(y*matrix.Width+x)*3+c]=matrix[x,y]?(byte)0:(byte)255;
            var file=Path.Combine(dir,"qr.png");
            PngWriter.WriteRgb(file,rgb,matrix.Width,matrix.Height,300,TestContext.Current.CancellationToken);
            vm.LoadDemoPages([file],[1]);
            var original=vm.Pages[0];
            var before=File.ReadAllBytes(file);
            Assert.True(vm.RecognizeBarcodesCommand.CanExecute(null));
            await vm.RecognizeBarcodesCommand.ExecuteAsync(null);
            Assert.True(vm.IsBarcodeOpen);
            Assert.Contains("https://example.invalid/42",vm.BarcodeBody,StringComparison.Ordinal);
            Assert.Contains("QR_CODE",vm.BarcodeBody,StringComparison.Ordinal);
            Assert.Same(original,Assert.Single(vm.Pages));
            Assert.Equal(0,vm.UndoDepth);
            Assert.Equal(before,File.ReadAllBytes(file));
            vm.CloseBarcodeCommand.Execute(null);
            Assert.False(vm.IsBarcodeOpen);
            Assert.Null(vm.BarcodeBody);
        }
    }

    [AvaloniaFact]
    public async Task Installed_extra_language_is_selected_without_network_and_persisted()
    {
        TestHelpers.ResetGlobals(LanguagePreference.Turkish);
        var fixtures=Environment.GetEnvironmentVariable("BILGESCAN_OCR_FIXTURES");
        Assert.SkipUnless(!string.IsNullOrEmpty(fixtures),"Optional OCR fixtures not supplied.");
        var dir=FakeDocumentServices.NewDir();
        var packs=Path.Combine(dir,"packs");
        Directory.CreateDirectory(packs);
        var context=ImageContextFactory.CreateForCurrentPlatform()!;
        var recognizer=TesseractLocator.TryCreate(context,Path.Combine(dir,"work"),additionalDataDirectory:packs);
        Assert.SkipUnless(recognizer is not null,"Tesseract is required.");
        var fake=new FakeDocumentServices();
        var exporter=new Naps2DocumentExporter(context,Path.Combine(dir,"pdf"),recognizer);
        var (vm,saved)=TestHelpers.CreateViewModel(AppSettings.Default with {HasCompletedOnboarding=true},
            showWelcome:false,documents:fake.Services with {Recognizer=recognizer,Exporter=exporter});
        using(vm)
        {
            vm.OpenSettingsCommand.Execute(null);
            vm.SelectedSettingsCategoryOption = vm.SettingsCategoryOptions.Single(o => Equals(o.Value, SettingsCategory.Ocr));
            Assert.True(vm.IsOcrCategorySelected);
            var window = TestHelpers.ShowWindow(vm);
            try
            {
                var button = TestHelpers.Find<Avalonia.Controls.Button>(window, "SettingsOcrLanguagesButton");
                Assert.True(button.IsEffectivelyVisible);
                Assert.True(button.IsEnabled);
                TestHelpers.Click(button);
                TestHelpers.Pump();
                Assert.False(vm.IsSettingsOpen);
                Assert.True(vm.IsOcrLanguagesOpen);
            }
            finally { vm.CloseOcrLanguagesCommand.Execute(null); window.Close(); }
            vm.OpenOcrLanguagesCommand.Execute(null);
            Assert.True(vm.IsOcrLanguagesOpen);
            vm.SelectedAdditionalOcrLanguage=vm.AdditionalOcrLanguages.Single(o=>Equals(o.Value,OcrLanguage.German));
            Assert.Contains("ndir",vm.OcrLanguageActionText,StringComparison.OrdinalIgnoreCase);
            vm.CloseOcrLanguagesCommand.Execute(null);
            File.Copy(Path.Combine(fixtures!,"deu.traineddata"),Path.Combine(packs,"deu.traineddata"));
            vm.OpenOcrLanguagesCommand.Execute(null);
            vm.SelectedAdditionalOcrLanguage=vm.AdditionalOcrLanguages.Single(o=>Equals(o.Value,OcrLanguage.German));
            Assert.Equal("Se\u00e7",vm.OcrLanguageActionText);
            await vm.InstallOrSelectOcrLanguageCommand.ExecuteAsync(null);
            Assert.False(vm.IsOcrLanguagesOpen);
            Assert.Equal(OcrLanguage.German,saved[^1].PdfOcrLanguage);
            Assert.Equal("Almanca",vm.CurrentOcrLanguageText);
            Assert.True(recognizer!.Availability.Supports(OcrLanguage.German));
        }
    }
}
