using System.IO.Compression;
using System.Xml.Linq;
using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Export;

/// <summary>Minimal editable WordprocessingML document. No Office dependency, no layout inference.</summary>
public static class EditableWordWriter
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static Task SaveAsync(string target, IReadOnlyList<string> pages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var snapshot = pages.ToArray();
        return SafeFileWriter.WriteAsync(target,
            temp => Task.Run(() => Write(temp, snapshot, cancellationToken), cancellationToken),
            Verify, cancellationToken);
    }

    private static void Write(string path, string[] pages, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var file = new FileStream(path, FileMode.CreateNew);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        SavePart(zip, "[Content_Types].xml",
            new XElement(Ct + "Types",
                new XElement(Ct + "Default", new XAttribute("Extension", "rels"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(Ct + "Default", new XAttribute("Extension", "xml"),
                    new XAttribute("ContentType", "application/xml")),
                new XElement(Ct + "Override", new XAttribute("PartName", "/word/document.xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"))));
        SavePart(zip, "_rels/.rels",
            new XElement(Rel + "Relationships",
                new XElement(Rel + "Relationship", new XAttribute("Id", "rId1"),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                    new XAttribute("Target", "word/document.xml"))));

        var body = new XElement(W + "body");
        for (var i = 0; i < pages.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var lines = pages[i].ReplaceLineEndings("\n").Split('\n');
            for (var j = 0; j < lines.Length; j++)
            {
                ct.ThrowIfCancellationRequested();
                var paragraph = new XElement(W + "p");
                if (i > 0 && j == 0)
                {
                    paragraph.Add(new XElement(W + "pPr", new XElement(W + "pageBreakBefore")));
                }

                var run = new XElement(W + "r");
                var parts = lines[j].Split('\t');
                for (var k = 0; k < parts.Length; k++)
                {
                    if (k > 0)
                    {
                        run.Add(new XElement(W + "tab"));
                    }

                    run.Add(new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), parts[k]));
                }

                paragraph.Add(run);
                body.Add(paragraph);
            }
        }

        if (!body.HasElements)
        {
            body.Add(new XElement(W + "p"));
        }

        body.Add(new XElement(W + "sectPr",
            new XElement(W + "pgSz", new XAttribute(W + "w", 11906), new XAttribute(W + "h", 16838)),
            new XElement(W + "pgMar", new XAttribute(W + "top", 1440), new XAttribute(W + "right", 1440),
                new XAttribute(W + "bottom", 1440), new XAttribute(W + "left", 1440),
                new XAttribute(W + "header", 720), new XAttribute(W + "footer", 720), new XAttribute(W + "gutter", 0))));
        SavePart(zip, "word/document.xml", new XElement(W + "document",
            new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName), body));
    }

    private static void SavePart(ZipArchive zip, string name, XElement root)
    {
        using var output = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        new XDocument(root).Save(output, SaveOptions.DisableFormatting);
    }

    private static void Verify(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var document = zip.GetEntry("word/document.xml");
        if (document is null || zip.GetEntry("[Content_Types].xml") is null || zip.GetEntry("_rels/.rels") is null)
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        using var input = document.Open();
        if (XDocument.Load(input).Root?.Element(W + "body") is null)
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }
    }
}
