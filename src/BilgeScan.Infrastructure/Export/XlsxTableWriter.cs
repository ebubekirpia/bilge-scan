using System.IO.Compression;
using System.Xml.Linq;
using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// Minimal, düzenlenebilir OOXML elektronik tablo (.xlsx); Office kurulumu veya üçüncü taraf kütüphane gerektirmez.
/// Her hücre <c>inlineStr</c> olarak yazılır: Excel hiçbir değeri sayı/tarih olarak yeniden yorumlamaz, bu yüzden
/// baştaki sıfırlar, ondalık noktalama ve Türkçe karakterler olduğu gibi korunur; hiçbir formül türetilmez.
/// Birden fazla sayfa, her biri kendi çalışma sayfasında, açık sayfa kimliğiyle (sayfa adı) yazılır.
/// Minimal, editable OOXML spreadsheet (.xlsx); no Office install or third-party library needed. Every cell is
/// written as <c>inlineStr</c> so Excel never reinterprets a value as a number/date — leading zeros, decimal
/// punctuation and Turkish characters are preserved exactly; no formula is ever inferred. Multiple pages are
/// written as separate worksheets with an explicit page identity (the sheet name).
/// </summary>
public static class XlsxTableWriter
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static Task SaveAsync(string target, IReadOnlyList<(string SheetName, IReadOnlyList<IReadOnlyList<string>> Rows)> sheets,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        if (sheets.Count == 0)
        {
            throw new ArgumentException("At least one sheet is required.", nameof(sheets));
        }

        var snapshot = sheets.Select(s => (s.SheetName, Rows: s.Rows.Select(r => r.ToArray()).ToArray())).ToArray();
        return SafeFileWriter.WriteAsync(target,
            temp => Task.Run(() => Write(temp, snapshot, cancellationToken), cancellationToken),
            Verify, cancellationToken);
    }

    private static void Write(string path, (string SheetName, string[][] Rows)[] sheets, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var names = UniqueSheetNames(sheets.Select(s => s.SheetName).ToArray());
        using var file = new FileStream(path, FileMode.CreateNew);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);

        var contentTypes = new XElement(Ct + "Types",
            new XElement(Ct + "Default", new XAttribute("Extension", "rels"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(Ct + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
            new XElement(Ct + "Override", new XAttribute("PartName", "/xl/workbook.xml"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")));
        for (var i = 0; i < sheets.Length; i++)
        {
            contentTypes.Add(new XElement(Ct + "Override", new XAttribute("PartName", $"/xl/worksheets/sheet{i + 1}.xml"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
        }

        SavePart(zip, "[Content_Types].xml", contentTypes);
        SavePart(zip, "_rels/.rels", new XElement(Rel + "Relationships",
            new XElement(Rel + "Relationship", new XAttribute("Id", "rId1"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                new XAttribute("Target", "xl/workbook.xml"))));

        var sheetsEl = new XElement(S + "sheets");
        var workbookRels = new XElement(Rel + "Relationships");
        for (var i = 0; i < sheets.Length; i++)
        {
            var rId = $"rId{i + 1}";
            sheetsEl.Add(new XElement(S + "sheet", new XAttribute("name", names[i]), new XAttribute("sheetId", i + 1),
                new XAttribute(R + "id", rId)));
            workbookRels.Add(new XElement(Rel + "Relationship", new XAttribute("Id", rId),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"),
                new XAttribute("Target", $"worksheets/sheet{i + 1}.xml")));
        }

        SavePart(zip, "xl/workbook.xml", new XElement(S + "workbook",
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName), sheetsEl));
        SavePart(zip, "xl/_rels/workbook.xml.rels", workbookRels);

        for (var i = 0; i < sheets.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            SavePart(zip, $"xl/worksheets/sheet{i + 1}.xml", BuildSheet(sheets[i].Rows, ct));
        }
    }

    private static XElement BuildSheet(string[][] rows, CancellationToken ct)
    {
        var sheetData = new XElement(S + "sheetData");
        for (var r = 0; r < rows.Length; r++)
        {
            ct.ThrowIfCancellationRequested();
            var rowEl = new XElement(S + "row", new XAttribute("r", r + 1));
            var cols = rows[r];
            for (var c = 0; c < cols.Length; c++)
            {
                var value = cols[c] ?? string.Empty;
                if (value.Length == 0)
                {
                    continue; // boş hücre: satır içinde atlanır (geçerli, seyrek satır) / empty cell: omitted (valid, sparse row)
                }

                rowEl.Add(new XElement(S + "c", new XAttribute("r", ColumnName(c) + (r + 1)), new XAttribute("t", "inlineStr"),
                    new XElement(S + "is", new XElement(S + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), value))));
            }

            sheetData.Add(rowEl);
        }

        if (!sheetData.HasElements)
        {
            sheetData.Add(new XElement(S + "row", new XAttribute("r", 1)));
        }

        return new XElement(S + "worksheet", sheetData);
    }

    private static void SavePart(ZipArchive zip, string name, XElement root)
    {
        using var output = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        new XDocument(root).Save(output, SaveOptions.DisableFormatting);
    }

    /// <summary>0 tabanlı sütun dizinini Excel harf gösterimine çevirir (0→A, 25→Z, 26→AA) / 0-based column index to Excel letters.</summary>
    private static string ColumnName(int index)
    {
        var name = string.Empty;
        var value = index + 1;
        while (value > 0)
        {
            var remainder = (value - 1) % 26;
            name = (char)('A' + remainder) + name;
            value = (value - 1) / 26;
        }

        return name;
    }

    /// <summary>
    /// Excel sayfa adı kısıtlarını uygular (geçersiz karakterler, 31 karakter sınırı, benzersizlik); kullanıcının
    /// sayfa etiketi anlamsız/çakışık olsa bile çıktı her zaman geçerli olur.
    /// Enforces Excel sheet-name constraints (invalid characters, 31-char limit, uniqueness) so the output is
    /// always valid even if the caller's page labels are odd or colliding.
    /// </summary>
    private static string[] UniqueSheetNames(string[] names)
    {
        var invalid = new[] { '\\', '/', '?', '*', '[', ']', ':' };
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new string[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            var raw = names[i] ?? string.Empty;
            foreach (var ch in invalid)
            {
                raw = raw.Replace(ch, ' ');
            }

            raw = raw.Trim();
            if (raw.Length == 0)
            {
                raw = "Sheet" + (i + 1);
            }

            if (raw.Length > 31)
            {
                raw = raw[..31];
            }

            var candidate = raw;
            var n = 2;
            while (!used.Add(candidate))
            {
                var suffix = $" ({n})";
                candidate = raw[..Math.Min(raw.Length, 31 - suffix.Length)] + suffix;
                n++;
            }

            result[i] = candidate;
        }

        return result;
    }

    private static void Verify(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        if (zip.GetEntry("[Content_Types].xml") is null || zip.GetEntry("_rels/.rels") is null
            || zip.GetEntry("xl/workbook.xml") is null || zip.GetEntry("xl/worksheets/sheet1.xml") is null)
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        using var workbook = zip.GetEntry("xl/workbook.xml")!.Open();
        if (XDocument.Load(workbook).Root?.Element(S + "sheets") is null)
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }
    }
}
