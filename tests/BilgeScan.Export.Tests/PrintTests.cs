using System.Runtime.Versioning;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.Export.Tests;

/// <summary>
/// Windows yazdırma: yalnızca sanal "Microsoft Print to PDF" yazıcısına, dosyaya yazdırılır. Fiziksel yazıcıya
/// hiçbir otomatik test çıktı göndermez. Printing only to the virtual Microsoft Print to PDF printer, to a file.
/// </summary>
public class PrintTests
{
    private const string VirtualPdfPrinter = "Microsoft Print to PDF";

    [Fact]
    public async Task Prints_pages_in_order_with_per_page_orientation_to_the_virtual_pdf_printer()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(7))
        {
            Assert.Skip("Yalnızca Windows yazdırma");
        }
        else
        {
            await RunAsync();
        }
    }

    [SupportedOSPlatform("windows7.0")]
    private static async Task RunAsync()
    {
        var service = new WindowsPrintService();
        Assert.SkipUnless(service.GetPrinters().Contains(VirtualPdfPrinter), "Sanal PDF yazıcısı yüklü değil");

        var dir = TestPages.NewDir("print");
        var portrait = TestPages.ColorJpeg(dir, "dikey.jpg", 1240, 1754, 150, seed: 3);
        var landscape = TestPages.ColorJpeg(dir, "yatay.jpg", 1754, 1240, 150, seed: 4);
        var output = Path.Combine(dir, "yazdirma.pdf");
        ExportPage[] pages =
        [
            new(portrait, 1240, 1754, 150, 0),
            new(landscape, 1754, 1240, 150, 0),
            new(portrait, 1240, 1754, 150, 90), // döndürülmüş → yatay kâğıt / rotated → landscape paper
        ];

        // Sanal yazıcı bir pencere açarsa test asılı kalmasın / never hang on a dialog
        var job = Task.Run(() => WindowsPrintService.PrintToFile(pages, VirtualPdfPrinter, output));
        var finished = await Task.WhenAny(job, Task.Delay(TimeSpan.FromSeconds(90), TestContext.Current.CancellationToken));
        Assert.Same(job, finished);
        await job;

        for (var i = 0; i < 100 && !(File.Exists(output) && new FileInfo(output).Length > 0); i++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        var printed = PdfInspector.Read(output);
        Assert.Equal(3, printed.Count);
        Assert.True(printed[0].HeightPt > printed[0].WidthPt);
        Assert.True(printed[1].WidthPt > printed[1].HeightPt);
        Assert.True(printed[2].WidthPt > printed[2].HeightPt);
    }
}
