using System.IO.Compression;
using System.Xml.Linq;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.Export.Tests;

public class EditableWordTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Fact]
    public async Task Writes_editable_paragraphs_unicode_tabs_and_known_page_breaks()
    {
        var dir = TestPages.NewDir("editable-word");
        var target = Path.Combine(dir, "text.docx");
        await EditableWordWriter.SaveAsync(target, [" İlk <satır> & çığ\tşü ", "ikinci\n\nson"], TestContext.Current.CancellationToken);
        using var zip = ZipFile.OpenRead(target);
        Assert.Equal(3, zip.Entries.Count);
        using var input = zip.GetEntry("word/document.xml")!.Open();
        var doc = XDocument.Load(input);
        Assert.Equal<string>([" İlk <satır> & çığ", "şü ", "ikinci", "", "son"],
            doc.Descendants(W + "t").Select(x => x.Value));
        Assert.Single(doc.Descendants(W + "pageBreakBefore"));
        Assert.Single(doc.Descendants(W + "tab"));
        Assert.Equal(4, doc.Descendants(W + "p").Count());
    }

    [Fact]
    public async Task Cancel_does_not_replace_existing_document()
    {
        var dir = TestPages.NewDir("editable-word-cancel");
        var target = Path.Combine(dir, "keep.docx");
        File.WriteAllText(target, "keep");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<BilgeScan.Core.Documents.ExportFailedException>(() =>
            EditableWordWriter.SaveAsync(target, ["new"], cts.Token));
        Assert.Equal("keep", File.ReadAllText(target));
        Assert.Single(Directory.GetFiles(dir));
    }
}
