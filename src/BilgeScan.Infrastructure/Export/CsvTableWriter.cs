using System.Text;
using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// UTF-8 (BOM'lu) CSV: yalnızca TEK bir sayfanın/tablonun içeriğini yazar (CSV biçiminde çoklu sayfa/çalışma
/// sayfası kavramı yoktur; XLSX çok sayfalı dışa aktarmayı destekler). Hücreler standart tırnaklama ile kaçırılır;
/// bir hücre baştaki boşluk/denetim karakterleri atlandıktan sonra <c>=</c>, <c>+</c>, <c>-</c> veya <c>@</c> ile
/// başlıyorsa, elektronik tablo formül enjeksiyonunu önlemek için başına tek tırnak eklenir (XLSX'teki
/// <c>inlineStr</c> hücreler zaten formül olarak yorumlanmaz; bu etkisizleştirme yalnızca CSV içindir).
/// UTF-8 (with BOM) CSV: writes only ONE page's/table's content (CSV has no multi-sheet concept; XLSX supports
/// multi-page export). Cells are quote-escaped per the usual CSV rules; a cell that starts with
/// <c>=</c>/<c>+</c>/<c>-</c>/<c>@</c> after skipping leading whitespace/control characters is prefixed with a
/// single quote to neutralize spreadsheet formula injection (XLSX's <c>inlineStr</c> cells are never interpreted
/// as formulas already, so this neutralization is CSV-only).
/// </summary>
public static class CsvTableWriter
{
    /// <summary>Türkçe yerel ayarda uygun varsayılan ayırıcı / default separator suitable for the Turkish locale.</summary>
    public const char DefaultSeparator = ';';

    public static Task SaveAsync(string target, IReadOnlyList<IReadOnlyList<string>> rows, char separator,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var snapshot = rows.Select(r => r.ToArray()).ToArray();
        return SafeFileWriter.WriteAsync(target,
            temp => Task.Run(() => Write(temp, snapshot, separator, cancellationToken), cancellationToken),
            Verify, cancellationToken);
    }

    private static void Write(string path, string[][] rows, char separator, CancellationToken ct)
    {
        using var stream = new FileStream(path, FileMode.CreateNew);
        stream.Write([0xEF, 0xBB, 0xBF], 0, 3);
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            writer.Write(string.Join(separator, row.Select(cell => EscapeCell(cell, separator))));
            writer.Write("\r\n");
        }
    }

    private static string EscapeCell(string? value, char separator)
    {
        var text = NeutralizeFormula(value ?? string.Empty);
        if (text.IndexOf(separator, StringComparison.Ordinal) < 0 && !text.Contains('"', StringComparison.Ordinal) && !text.Contains('\r', StringComparison.Ordinal) && !text.Contains('\n', StringComparison.Ordinal))
        {
            return text;
        }

        return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    /// <summary>Baştaki boşluk/denetim karakterlerini atlayarak formül işaretini arar ve tek tırnakla etkisizleştirir.
    /// Skips leading whitespace/control characters to find a formula marker and neutralizes it with a single quote.</summary>
    internal static string NeutralizeFormula(string value)
    {
        var i = 0;
        while (i < value.Length && (char.IsWhiteSpace(value[i]) || char.IsControl(value[i])))
        {
            i++;
        }

        return i < value.Length && (value[i] is '=' or '+' or '-' or '@') ? "'" + value : value;
    }

    private static void Verify(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> bom = stackalloc byte[3];
        var read = stream.Read(bom);
        if (read < 3 || bom[0] != 0xEF || bom[1] != 0xBB || bom[2] != 0xBF)
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }
    }
}
