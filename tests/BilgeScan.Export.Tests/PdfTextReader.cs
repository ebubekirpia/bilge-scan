using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.Advanced;
using PdfSharpCore.Pdf.IO;

namespace BilgeScan.Export.Tests;

/// <summary>Görünmez metin katmanını kendi başına okur: kod → ToUnicode → metin, konum ve yön.</summary>
internal sealed record PdfWord(string Text, double X, double Y, double AngleDegrees, double FontSize);

internal static partial class PdfTextReader
{
    public static IReadOnlyList<IReadOnlyList<PdfWord>> Read(string path)
    {
        using var doc = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        var result = new List<IReadOnlyList<PdfWord>>();
        foreach (var page in doc.Pages)
        {
            var words = new List<PdfWord>();
            var fontDict = page.Resources.Elements.GetDictionary("/Font")?.Elements.GetDictionary("/F1");
            var map = fontDict is null ? [] : ReadToUnicode(fontDict);
            var content = ReadContent(page);
            foreach (Match m in WordPattern().Matches(content))
            {
                var hex = m.Groups["hex"].Value;
                var sb = new StringBuilder();
                for (var i = 0; i + 1 < hex.Length; i += 2)
                {
                    var code = int.Parse(hex.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    sb.Append(map.TryGetValue(code, out var c) ? c : '?');
                }

                var cos = D(m, "a");
                var sin = D(m, "b");
                words.Add(new PdfWord(sb.ToString(), D(m, "x"), D(m, "y"), Math.Atan2(sin, cos) * 180 / Math.PI, D(m, "fs")));
            }

            result.Add(words);
        }

        return result;
    }

    /// <summary>Boşluk ve sözcükleri tek satırda birleştirir / joins words (spaces are real characters).</summary>
    public static string Join(IReadOnlyList<PdfWord> words) => string.Concat(words.Select(w => w.Text));

    private static double D(Match m, string group) => double.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);

    private static string ReadContent(PdfPage page)
    {
        var sb = new StringBuilder();
        foreach (var element in page.Contents.Elements)
        {
            if ((element as PdfReference)?.Value is PdfDictionary d && d.Stream is { } stream)
            {
                sb.Append(Encoding.ASCII.GetString(stream.UnfilteredValue));
                sb.Append('\n');
            }
        }

        return sb.ToString();
    }

    private static Dictionary<int, char> ReadToUnicode(PdfDictionary font)
    {
        var map = new Dictionary<int, char>();
        if (font.Elements.GetReference("/ToUnicode")?.Value is not PdfDictionary cmap || cmap.Stream is null)
        {
            return map;
        }

        var text = Encoding.ASCII.GetString(cmap.Stream.UnfilteredValue);
        foreach (Match m in BfChar().Matches(text))
        {
            map[int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)] =
                (char)int.Parse(m.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        return map;
    }

    [GeneratedRegex(@"/F1 (?<fs>[-\d.]+) Tf (?<tz>[-\d.]+) Tz (?<a>[-\d.]+) (?<b>[-\d.]+) (?<c>[-\d.]+) (?<d>[-\d.]+) (?<x>[-\d.]+) (?<y>[-\d.]+) Tm <(?<hex>[0-9A-F]*)> Tj")]
    private static partial Regex WordPattern();

    [GeneratedRegex(@"<([0-9A-F]{2})> <([0-9A-F]{4})>")]
    private static partial Regex BfChar();
}
