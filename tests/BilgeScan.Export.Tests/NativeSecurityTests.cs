using System.Diagnostics;
using System.Security.Cryptography;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Ocr;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.Export.Tests;

public class NativeSecurityTests
{
    [Theory]
    [InlineData(16000, 100, true)]
    [InlineData(16001, 100, false)]
    [InlineData(100, 16001, false)]
    [InlineData(16000, 16000, false)]
    [InlineData(0, 100, false)]
    [InlineData(9921, 14032, true)]
    public void Ocr_input_size_is_bounded(int width, int height, bool expected)
        => Assert.Equal(expected, TesseractRecognizer.IsSafeOcrSize(width, height));

    [Fact]
    public async Task Oversized_ocr_input_is_rejected_before_work_files_are_created()
    {
        var dir = TestPages.NewDir("ocr-size-guard");
        var work = Path.Combine(dir, "work");
        // No crafted exploit content: a normal synthetic wide page.
        var image = TestPages.BwPng(dir, "wide.png", 16001, 32, 150);
        var recognizer = TesseractLocator.TryCreate(TestPages.Context, work);
        Assert.SkipUnless(recognizer?.Availability.Supports(OcrLanguage.TurkishEnglish) == true,
            "Tesseract and base languages are required.");
        Assert.Null(await recognizer!.RecognizeAsync(image, 0, new OcrOptions(OcrLanguage.TurkishEnglish),
            TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(work));
    }

    [Fact]
    public async Task Pdfium_evaluation_loads_the_exact_expected_binary()
    {
        var expected = Environment.GetEnvironmentVariable("BILGESCAN_TEST_PDFIUM_SHA256");
        Assert.SkipUnless(OperatingSystem.IsWindows() && !string.IsNullOrEmpty(expected), "Explicit native evaluation only.");
        var dir = TestPages.NewDir("pdfium-native-evaluation");
        var jpg = TestPages.ColorJpeg(dir, "a.jpg", 320, 480, 150);
        var pdf = Path.Combine(dir, "a.pdf");
        await new Naps2DocumentExporter(TestPages.Context, Path.Combine(dir, "work"))
            .ExportPdfAsync([new ExportPage(jpg, 320, 480, 150, 0)], pdf, null, TestContext.Current.CancellationToken);
        using var store = new SessionPageStore(Path.Combine(dir, "sessions"));
        store.EnsureCreated();
        var importer = new Naps2DocumentImporter(TestPages.Context, store);
        var count = 0;
        await foreach (var page in importer.ImportAsync(pdf, null, TestContext.Current.CancellationToken))
        {
            Assert.True(File.Exists(page.ImagePath));
            count++;
        }
        Assert.Equal(1, count);
        using var process = Process.GetCurrentProcess();
        var module = Assert.Single(process.Modules.Cast<ProcessModule>(), m =>
            string.Equals(m.ModuleName, "pdfium.dll", StringComparison.OrdinalIgnoreCase));
        using var stream = File.OpenRead(module.FileName);
        Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(stream)));
    }
}
