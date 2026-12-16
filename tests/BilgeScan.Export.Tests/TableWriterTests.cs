using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.Export.Tests;

/// <summary>P019C: düzenlenebilir tablo yazıcıları — minimal OOXML XLSX ve UTF-8 CSV. Gerçek belge içeriği yok (yapay veri).
/// Editable table writers — minimal OOXML XLSX and UTF-8 CSV. No real document content (synthetic data only).</summary>
public class TableWriterTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public async Task Xlsx_writes_every_page_as_a_separate_worksheet_as_inline_strings()
    {
        var dir = TestPages.NewDir("xlsx-sheets");
        var target = Path.Combine(dir, "tablo.xlsx");
        IReadOnlyList<(string, IReadOnlyList<IReadOnlyList<string>>)> sheets =
        [
            ("Sayfa 1", (IReadOnlyList<IReadOnlyList<string>>)[["Ad", "Tutar"], ["Çağlar", "1.234,56"]]),
            ("Sayfa 2", (IReadOnlyList<IReadOnlyList<string>>)[["Kod", ""], ["0012", "x"]]), // boş hücre + baştaki sıfır / empty cell + leading zero
        ];

        await XlsxTableWriter.SaveAsync(target, sheets, TestContext.Current.CancellationToken);

        using var zip = ZipFile.OpenRead(target);
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet1.xml"));
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));

        using var workbookStream = zip.GetEntry("xl/workbook.xml")!.Open();
        var workbook = XDocument.Load(workbookStream);
        var names = workbook.Descendants(S + "sheet").Select(e => e.Attribute("name")!.Value).ToList();
        Assert.Equal(["Sayfa 1", "Sayfa 2"], names);

        using var sheet1 = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var doc1 = XDocument.Load(sheet1);
        var cells = doc1.Descendants(S + "c").ToList();
        Assert.All(cells, c => Assert.Equal("inlineStr", c.Attribute("t")!.Value));
        Assert.Equal(["Ad", "Tutar", "Çağlar", "1.234,56"], doc1.Descendants(S + "t").Select(t => t.Value));

        using var sheet2 = zip.GetEntry("xl/worksheets/sheet2.xml")!.Open();
        var doc2 = XDocument.Load(sheet2);
        // Baştaki sıfır bir metin olarak korunur; boş hücre hiç yazılmaz (geçerli, seyrek satır) / leading zero kept as text; empty cell omitted.
        Assert.Equal(["Kod", "0012", "x"], doc2.Descendants(S + "t").Select(t => t.Value));
        Assert.Equal(3, doc2.Descendants(S + "c").Count());
    }

    [Fact]
    public async Task Xlsx_sanitizes_and_deduplicates_invalid_or_colliding_sheet_names()
    {
        var dir = TestPages.NewDir("xlsx-names");
        var target = Path.Combine(dir, "tablo.xlsx");
        IReadOnlyList<(string, IReadOnlyList<IReadOnlyList<string>>)> sheets =
        [
            ("Sayfa/1:*", (IReadOnlyList<IReadOnlyList<string>>)[["a"]]),
            ("Sayfa/1:*", (IReadOnlyList<IReadOnlyList<string>>)[["b"]]),
        ];

        await XlsxTableWriter.SaveAsync(target, sheets, TestContext.Current.CancellationToken);

        using var zip = ZipFile.OpenRead(target);
        using var workbookStream = zip.GetEntry("xl/workbook.xml")!.Open();
        var names = XDocument.Load(workbookStream).Descendants(S + "sheet").Select(e => e.Attribute("name")!.Value).ToList();
        Assert.Equal(2, names.Count);
        Assert.Equal(names.Distinct().Count(), names.Count); // benzersiz / unique
        Assert.All(names, n => Assert.DoesNotContain(n, ch => "/\\?*[]:".Contains(ch, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Xlsx_cancel_does_not_replace_existing_file()
    {
        var dir = TestPages.NewDir("xlsx-cancel");
        var target = Path.Combine(dir, "keep.xlsx");
        File.WriteAllText(target, "keep");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        IReadOnlyList<(string, IReadOnlyList<IReadOnlyList<string>>)> sheets =
            [("Sayfa 1", (IReadOnlyList<IReadOnlyList<string>>)[["a"]])];
        await Assert.ThrowsAsync<ExportFailedException>(() => XlsxTableWriter.SaveAsync(target, sheets, cts.Token));
        Assert.Equal("keep", File.ReadAllText(target));
        Assert.Single(Directory.GetFiles(dir));
    }

    [Fact]
    public async Task Csv_writes_utf8_bom_semicolon_separated_and_escapes_quotes_and_separators()
    {
        var dir = TestPages.NewDir("csv-escape");
        var target = Path.Combine(dir, "tablo.csv");
        List<IReadOnlyList<string>> rows =
        [
            ["Ad", "Not"],
            ["Çağlar; Öztürk", "İçerir \"tırnak\" ve ; ayırıcı"],
            ["0012", "1.234,56"],
        ];

        await CsvTableWriter.SaveAsync(target, rows, CsvTableWriter.DefaultSeparator, TestContext.Current.CancellationToken);

        var bytes = await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Ad;Not", lines[0]);
        Assert.Equal("\"Çağlar; Öztürk\";\"İçerir \"\"tırnak\"\" ve ; ayırıcı\"", lines[1]);
        Assert.Equal("0012;1.234,56", lines[2]); // baştaki sıfır metin olarak korunur / leading zero preserved as text
    }

    [Theory]
    [InlineData("=CMD('calc')", "'=CMD('calc')")]
    [InlineData("+1+1", "'+1+1")]
    [InlineData("-1+1", "'-1+1")]
    [InlineData("@SUM(1,1)", "'@SUM(1,1)")]
    [InlineData("  \t=evil", "'  \t=evil")]
    [InlineData("normal metin", "normal metin")]
    [InlineData("1.234,56", "1.234,56")]
    public void Csv_neutralizes_spreadsheet_formula_injection(string input, string expected) =>
        Assert.Equal(expected, CsvTableWriter.NeutralizeFormula(input));

    [Fact]
    public async Task Csv_cancel_does_not_replace_existing_file()
    {
        var dir = TestPages.NewDir("csv-cancel");
        var target = Path.Combine(dir, "keep.csv");
        File.WriteAllText(target, "keep");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<ExportFailedException>(() =>
            CsvTableWriter.SaveAsync(target, [["a"]], CsvTableWriter.DefaultSeparator, cts.Token));
        Assert.Equal("keep", File.ReadAllText(target));
        Assert.Single(Directory.GetFiles(dir));
    }
}
