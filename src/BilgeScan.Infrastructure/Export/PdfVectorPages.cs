using System.Globalization;
using System.Text;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// Küçük, bağımlılıksız PDF sözdizimi okuyucusu (yalnızca tek sayfalık, klasik çapraz başvuru tablolu dosyalar için).
/// Nesneleri çözmez/yeniden kodlamaz; yalnızca sınırlarını bulur ve başvuruları (<c>N G R</c>) yeniden numaralar.
/// Minimal PDF syntax reader: finds object bounds and renumbers references; never decodes or re-encodes anything.
/// </summary>
internal sealed class PdfSyntax(byte[] data)
{
    public byte[] Data => data;

    public static bool IsWhite(byte b) => b is 0 or 9 or 10 or 12 or 13 or 32;

    public static bool IsDelimiter(byte b) => b is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'['
        or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    /// <summary>Boşluk ve yorumları atlar / skips white space and comments.</summary>
    public int SkipWhite(int pos)
    {
        while (pos < data.Length)
        {
            if (IsWhite(data[pos]))
            {
                pos++;
            }
            else if (data[pos] == (byte)'%')
            {
                while (pos < data.Length && data[pos] != 10 && data[pos] != 13)
                {
                    pos++;
                }
            }
            else
            {
                break;
            }
        }

        return pos;
    }

    /// <summary>Bir değerin (sözlük, dizi, dizgi, ad, sayı, başvuru…) bitiş konumunu verir / end of the value at pos.</summary>
    public int SkipValue(int pos)
    {
        pos = SkipWhite(pos);
        if (pos >= data.Length)
        {
            throw new FormatException("beklenmedik dosya sonu");
        }

        if (TryReference(pos, out _, out var refEnd))
        {
            return refEnd;
        }

        switch ((char)data[pos])
        {
            case '<' when pos + 1 < data.Length && data[pos + 1] == (byte)'<':
                pos += 2;
                while (true)
                {
                    pos = SkipWhite(pos);
                    if (pos + 1 >= data.Length)
                    {
                        throw new FormatException("sözlük kapanmıyor");
                    }

                    if (data[pos] == (byte)'>' && data[pos + 1] == (byte)'>')
                    {
                        return pos + 2;
                    }

                    pos = SkipValue(pos);
                }

            case '<':
                while (pos < data.Length && data[pos] != (byte)'>')
                {
                    pos++;
                }

                return pos < data.Length ? pos + 1 : throw new FormatException("onaltılık dizgi kapanmıyor");
            case '[':
                pos++;
                while (true)
                {
                    pos = SkipWhite(pos);
                    if (pos >= data.Length)
                    {
                        throw new FormatException("dizi kapanmıyor");
                    }

                    if (data[pos] == (byte)']')
                    {
                        return pos + 1;
                    }

                    pos = SkipValue(pos);
                }

            case '(':
                var depth = 0;
                while (pos < data.Length)
                {
                    var c = data[pos++];
                    if (c == (byte)'\\')
                    {
                        pos++;
                    }
                    else if (c == (byte)'(')
                    {
                        depth++;
                    }
                    else if (c == (byte)')' && --depth == 0)
                    {
                        return pos;
                    }
                }

                throw new FormatException("dizgi kapanmıyor");
            case '/':
                pos++;
                while (pos < data.Length && !IsWhite(data[pos]) && !IsDelimiter(data[pos]))
                {
                    pos++;
                }

                return pos;
            case ')' or ']' or '>' or '{' or '}':
                throw new FormatException("beklenmedik ayırıcı");
            default:
                var start = pos;
                while (pos < data.Length && !IsWhite(data[pos]) && !IsDelimiter(data[pos]))
                {
                    pos++;
                }

                return pos > start ? pos : throw new FormatException("boş belirteç");
        }
    }

    /// <summary><c>N G R</c> başvurusu mu? / is this an indirect reference?</summary>
    public bool TryReference(int pos, out int id, out int end)
    {
        id = 0;
        end = pos;
        var p = pos;
        if (!ReadInt(ref p, out id) || p >= data.Length || !IsWhite(data[p]))
        {
            return false;
        }

        while (p < data.Length && IsWhite(data[p]))
        {
            p++;
        }

        if (!ReadInt(ref p, out _) || p >= data.Length || !IsWhite(data[p]))
        {
            return false;
        }

        while (p < data.Length && IsWhite(data[p]))
        {
            p++;
        }

        if (p >= data.Length || data[p] != (byte)'R' || (p + 1 < data.Length && !IsWhite(data[p + 1]) && !IsDelimiter(data[p + 1])))
        {
            return false;
        }

        end = p + 1;
        return true;
    }

    public bool ReadInt(ref int pos, out int value)
    {
        value = 0;
        var start = pos;
        long v = 0;
        while (pos < data.Length && data[pos] is >= (byte)'0' and <= (byte)'9' && pos - start < 10)
        {
            v = (v * 10) + (data[pos] - (byte)'0');
            pos++;
        }

        if (pos == start || v > int.MaxValue || (pos < data.Length && !IsWhite(data[pos]) && !IsDelimiter(data[pos])))
        {
            pos = start;
            return false;
        }

        value = (int)v;
        return true;
    }

    /// <summary>Sözlüğün girdileri (anahtar, değer aralığı); <paramref name="pos"/> "&lt;&lt;" üzerinde / dictionary entries.</summary>
    public List<DictEntry> ReadDictionary(int pos, out int end)
    {
        pos = SkipWhite(pos);
        if (pos + 1 >= data.Length || data[pos] != (byte)'<' || data[pos + 1] != (byte)'<')
        {
            throw new FormatException("sözlük bekleniyordu");
        }

        pos += 2;
        var entries = new List<DictEntry>();
        while (true)
        {
            pos = SkipWhite(pos);
            if (pos + 1 >= data.Length)
            {
                throw new FormatException("sözlük kapanmıyor");
            }

            if (data[pos] == (byte)'>' && data[pos + 1] == (byte)'>')
            {
                end = pos + 2;
                return entries;
            }

            if (data[pos] != (byte)'/')
            {
                throw new FormatException("ad bekleniyordu");
            }

            var keyEnd = SkipValue(pos);
            var key = Encoding.Latin1.GetString(data, pos, keyEnd - pos);
            var valueStart = SkipWhite(keyEnd);
            var valueEnd = SkipValue(valueStart);
            entries.Add(new DictEntry(key, keyEnd, valueStart, valueEnd));
            pos = valueEnd;
        }
    }

    public readonly record struct DictEntry(string Key, int KeyEnd, int Start, int End);

    /// <summary>
    /// [start, end) aralığını çıkışa yazar; başvurular <paramref name="map"/> ile yeniden numaralanır (negatif sonuç → null).
    /// Dizgiler ve adlar baytı baytına kopyalanır.
    /// </summary>
    public void Emit(int start, int end, Stream output, Func<int, int> map)
    {
        var pos = start;
        while (true)
        {
            pos = SkipWhite(pos);
            if (pos >= end)
            {
                return;
            }

            if (TryReference(pos, out var id, out var refEnd) && refEnd <= end)
            {
                var mapped = map(id);
                Write(output, mapped < 0 ? " null" : string.Create(CultureInfo.InvariantCulture, $" {mapped} 0 R"));
                pos = refEnd;
                continue;
            }

            var c = data[pos];
            if (c == (byte)'<' && pos + 1 < data.Length && data[pos + 1] == (byte)'<')
            {
                Write(output, " <<");
                pos += 2;
            }
            else if (c == (byte)'>' && pos + 1 < data.Length && data[pos + 1] == (byte)'>')
            {
                Write(output, " >>");
                pos += 2;
            }
            else if (c is (byte)'[' or (byte)']')
            {
                Write(output, c == (byte)'[' ? " [" : " ]");
                pos++;
            }
            else
            {
                var tokenEnd = SkipValue(pos);
                output.WriteByte((byte)' ');
                output.Write(data, pos, tokenEnd - pos);
                pos = tokenEnd;
            }
        }
    }

    private static void Write(Stream stream, string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }

    public string Text(int start, int end) => Encoding.Latin1.GetString(data, start, end - start);
}

/// <summary>
/// Tek sayfalık bir PDF'in (içe aktarılmış vektör/metin sayfası) nesne tablosu. Yalnızca klasik çapraz başvuru tablolu,
/// şifresiz, artımsız dosyalar desteklenir; aksi halde <see cref="TryLoad"/> null döner ve çağıran NAPS2 yoluna geçer.
/// Object table of a one-page PDF; unsupported files return null so the caller falls back.
/// </summary>
internal sealed class PdfSource
{
    private const long MaxBytes = 512L << 20;
    private readonly Dictionary<int, int> _offsets = new();

    private PdfSource(PdfSyntax syntax)
    {
        Syntax = syntax;
    }

    public PdfSyntax Syntax { get; }

    /// <summary>Sayfa nesnesinin numarası / object number of the page.</summary>
    public int PageId { get; private set; }

    /// <summary>Sayfa sözlüğü, kalıtılan öznitelikler eklenmiş / page entries including inherited attributes.</summary>
    public List<PdfSyntax.DictEntry> PageEntries { get; private set; } = [];

    public int Rotate { get; private set; }

    public double[]? MediaBox { get; private set; }

    public bool Has(int id) => _offsets.ContainsKey(id);

    public static PdfSource? TryLoad(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is 0 or > MaxBytes)
            {
                return null;
            }

            var source = new PdfSource(new PdfSyntax(File.ReadAllBytes(path)));
            return source.Parse() ? source : null;
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException
                                       or ArgumentException or OverflowException or IndexOutOfRangeException
                                       or OutOfMemoryException)
        {
            return null;
        }
    }

    private bool Parse()
    {
        var d = Syntax.Data;
        if (d.Length < 16 || !d.AsSpan(0, 5).SequenceEqual("%PDF-"u8))
        {
            return false;
        }

        var tail = Math.Max(0, d.Length - 2048);
        var at = d.AsSpan(tail).LastIndexOf("startxref"u8);
        if (at < 0)
        {
            return false;
        }

        var pos = Syntax.SkipWhite(tail + at + 9);
        if (!Syntax.ReadInt(ref pos, out var xref) || xref <= 0 || xref >= d.Length
            || !d.AsSpan(Syntax.SkipWhite(xref), 4).SequenceEqual("xref"u8))
        {
            return false;
        }

        pos = Syntax.SkipWhite(xref) + 4;
        while (true)
        {
            pos = Syntax.SkipWhite(pos);
            if (d.AsSpan(pos).StartsWith("trailer"u8))
            {
                pos += 7;
                break;
            }

            if (!Syntax.ReadInt(ref pos, out var first) || !SkipSpace(ref pos) || !Syntax.ReadInt(ref pos, out var count))
            {
                return false;
            }

            for (var i = 0; i < count; i++)
            {
                pos = Syntax.SkipWhite(pos);
                if (!Syntax.ReadInt(ref pos, out var offset) || !SkipSpace(ref pos) || !Syntax.ReadInt(ref pos, out _)
                    || !SkipSpace(ref pos) || pos >= d.Length)
                {
                    return false;
                }

                var kind = d[pos++];
                if (kind == (byte)'n' && offset > 0 && offset < d.Length)
                {
                    _offsets[first + i] = offset;
                }
                else if (kind != (byte)'f')
                {
                    return false;
                }
            }
        }

        var trailer = Syntax.ReadDictionary(pos, out _);
        if (trailer.Any(e => e.Key is "/Encrypt" or "/Prev" or "/XRefStm"))
        {
            return false;
        }

        var rootEntry = trailer.FirstOrDefault(e => e.Key == "/Root");
        if (rootEntry.Key is null || !Syntax.TryReference(rootEntry.Start, out var rootId, out _))
        {
            return false;
        }

        // Sayfa ağacında ilk yaprak; kalıtılabilir öznitelikler yoldan toplanır / first leaf; inheritable attributes
        var inherited = new Dictionary<string, PdfSyntax.DictEntry>();
        var catalog = ReadObjectDictionary(rootId);
        if (catalog is null || catalog.FirstOrDefault(e => e.Key == "/Pages").Key is null)
        {
            return false;
        }

        Syntax.TryReference(catalog.First(e => e.Key == "/Pages").Start, out var nodeId, out _);
        for (var depth = 0; depth < 32; depth++)
        {
            var node = ReadObjectDictionary(nodeId);
            if (node is null)
            {
                return false;
            }

            var kids = node.FirstOrDefault(e => e.Key == "/Kids");
            foreach (var entry in node)
            {
                if (entry.Key is "/Resources" or "/MediaBox" or "/CropBox" or "/Rotate")
                {
                    inherited[entry.Key] = entry;
                }
            }

            if (kids.Key is null)
            {
                PageId = nodeId;
                break;
            }

            var p = Syntax.SkipWhite(kids.Start);
            if (p >= d.Length || d[p] != (byte)'[' || !Syntax.TryReference(Syntax.SkipWhite(p + 1), out nodeId, out _))
            {
                return false;
            }
        }

        if (PageId == 0)
        {
            return false;
        }

        PageEntries = [.. inherited.Values.OrderBy(e => e.Start)];
        var page = ReadObjectDictionary(PageId)!;
        foreach (var own in page)
        {
            PageEntries.RemoveAll(e => e.Key == own.Key);
        }

        PageEntries.AddRange(page);
        if (PageEntries.All(e => e.Key != "/MediaBox"))
        {
            return false;
        }

        var rotate = PageEntries.FirstOrDefault(e => e.Key == "/Rotate");
        if (rotate.Key is not null)
        {
            var p = rotate.Start;
            if (!Syntax.ReadInt(ref p, out var degrees))
            {
                // Negatif tamsayı da olabilir / may be negative
                if (!int.TryParse(Syntax.Text(rotate.Start, rotate.End), NumberStyles.Integer, CultureInfo.InvariantCulture, out degrees))
                {
                    return false;
                }
            }

            Rotate = ((degrees % 360) + 360) % 360;
        }

        MediaBox = ReadNumbers(PageEntries.First(e => e.Key == "/MediaBox"));
        return MediaBox is { Length: 4 };
    }

    private bool SkipSpace(ref int pos)
    {
        var d = Syntax.Data;
        var start = pos;
        while (pos < d.Length && PdfSyntax.IsWhite(d[pos]))
        {
            pos++;
        }

        return pos > start;
    }

    /// <summary>"N G obj" sonrasındaki değerin başlangıcı / start of the value after "N G obj".</summary>
    public int ValueStart(int id)
    {
        var pos = _offsets[id];
        if (!Syntax.ReadInt(ref pos, out var number) || number != id)
        {
            throw new FormatException("nesne numarası uyuşmuyor");
        }

        pos = Syntax.SkipWhite(pos);
        if (!Syntax.ReadInt(ref pos, out _))
        {
            throw new FormatException("nesne üretim numarası yok");
        }

        pos = Syntax.SkipWhite(pos);
        if (!Syntax.Data.AsSpan(pos).StartsWith("obj"u8))
        {
            throw new FormatException("obj anahtar sözcüğü yok");
        }

        return Syntax.SkipWhite(pos + 3);
    }

    public List<PdfSyntax.DictEntry>? ReadObjectDictionary(int id)
    {
        if (!Has(id))
        {
            return null;
        }

        var start = ValueStart(id);
        return Syntax.Data[start] == (byte)'<' ? Syntax.ReadDictionary(start, out _) : null;
    }

    private double[]? ReadNumbers(PdfSyntax.DictEntry entry)
    {
        var text = Syntax.Text(entry.Start, entry.End).Trim('[', ']', ' ', '\r', '\n', '\t');
        var parts = text.Split([' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var numbers = new double[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return null;
            }
        }

        return numbers;
    }

    /// <summary>Kutu yatay mı? / is the media box landscape?</summary>
    public bool IsLandscapeBox => MediaBox is { } m && Math.Abs(m[2] - m[0]) > Math.Abs(m[3] - m[1]);
}

/// <summary>
/// İçe aktarılmış vektör/metin sayfasını akışlı çıktıya, görüntü akışlarına dokunmadan kopyalar (OI-30). Sayfa
/// sözlüğü, içerik akışları, yazı tipleri ve görüntü nesneleri baytı baytına aktarılır (yalnızca nesne numaraları
/// değişir): metin, vektör, gömülü OCR katmanı ve görüntü kalitesi korunur; rasterleştirme/yeniden kodlama yok.
/// Bellek, kaynak sayfanın boyutu kadardır (sayfa sayısından bağımsız).
/// Copies an imported vector page into the streaming output byte-for-byte; only object numbers change.
/// </summary>
internal static class PdfVectorCopier
{
    /// <summary>Çıktıya taşınmayan sayfa anahtarları / page keys not carried over.</summary>
    private static readonly HashSet<string> DroppedPageKeys =
        ["/Type", "/Parent", "/Rotate", "/Annots", "/Thumb", "/B", "/PieceInfo", "/StructParents", "/Dur", "/Trans", "/AA"];

    /// <summary>Not taşınmayan anahtarlar: sayfa/üst başvuruları ağacın tamamını sürüklerdi / would drag the page tree along.</summary>
    private static readonly HashSet<string> DroppedAnnotationKeys = ["/P", "/Parent", "/Popup", "/Dest", "/StructParent"];

    /// <summary>Bu kaynak akışla kopyalanabilir mi? / can this source be copied?</summary>
    public static bool CanCopy(string path) => PdfSource.TryLoad(path) is not null;

    public static async Task<int> WriteAsync(StreamingPdfWriter.PdfOut writer, PdfSource source, int extraRotation,
        CancellationToken cancellationToken)
    {
        var syntax = source.Syntax;
        var map = new Dictionary<int, int>();
        var queue = new Queue<int>();

        int Map(int sourceId)
        {
            if (!source.Has(sourceId))
            {
                return -1; // olmayan nesne = null (PDF kuralı) / a missing object reads as null
            }

            if (!map.TryGetValue(sourceId, out var id))
            {
                id = writer.Reserve();
                map[sourceId] = id;
                queue.Enqueue(sourceId);
            }

            return id;
        }

        // Sayfa nesnesi / the page object
        var pageId = writer.Reserve();
        using (var body = new MemoryStream())
        {
            Write(body, "<< /Type /Page /Parent 2 0 R");
            var rotate = ((source.Rotate + extraRotation) % 360 + 360) % 360;
            if (rotate != 0)
            {
                Write(body, string.Create(CultureInfo.InvariantCulture, $" /Rotate {rotate}"));
            }

            foreach (var entry in source.PageEntries)
            {
                if (!DroppedPageKeys.Contains(entry.Key))
                {
                    Write(body, " " + entry.Key);
                    syntax.Emit(entry.Start, entry.End, body, Map);
                }
            }

            var annots = source.PageEntries.FirstOrDefault(e => e.Key == "/Annots");
            if (annots.Key is not null && KeptAnnotations(source, annots, Map) is { Count: > 0 } kept)
            {
                Write(body, " /Annots [" + string.Join(' ', kept.Select(id => $"{id} 0 R")) + "]");
            }

            Write(body, " >>");
            await writer.ObjectBytesAsync(pageId, body.ToArray()).ConfigureAwait(false);
        }

        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceId = queue.Dequeue();
            await WriteObjectAsync(writer, source, sourceId, map[sourceId], Map).ConfigureAwait(false);
        }

        return pageId;
    }

    /// <summary>
    /// Görünür açıklamalar (ör. işaretleme) korunur; sayfaya/başka sayfaya giden bağlantılar atılır (hedefsiz kalırlardı).
    /// Visible annotations stay; links to pages are dropped (they would dangle).
    /// </summary>
    private static List<int> KeptAnnotations(PdfSource source, PdfSyntax.DictEntry annots, Func<int, int> map)
    {
        var syntax = source.Syntax;
        var kept = new List<int>();
        var arrayStart = annots.Start;
        if (syntax.TryReference(arrayStart, out var arrayId, out _))
        {
            if (!source.Has(arrayId))
            {
                return kept;
            }

            arrayStart = source.ValueStart(arrayId);
        }

        var pos = syntax.SkipWhite(arrayStart);
        if (pos >= syntax.Data.Length || syntax.Data[pos] != (byte)'[')
        {
            return kept;
        }

        pos++;
        while (true)
        {
            pos = syntax.SkipWhite(pos);
            if (pos >= syntax.Data.Length || syntax.Data[pos] == (byte)']')
            {
                return kept;
            }

            if (syntax.TryReference(pos, out var annotId, out var end))
            {
                pos = end;
                var entries = source.ReadObjectDictionary(annotId);
                if (entries is null || entries.Any(e => e.Key == "/Dest" || (e.Key == "/A" && IsGoToAction(source, e))
                    || (e.Key == "/Subtype" && syntax.Text(e.Start, e.End) == "/Popup")))
                {
                    continue;
                }

                var id = map(annotId);
                if (id >= 0)
                {
                    kept.Add(id);
                }
            }
            else
            {
                pos = syntax.SkipValue(pos); // doğrudan yazılmış açıklama: taşınmaz / inline annotations are not carried
            }
        }
    }

    /// <summary>Sayfa içi/sayfalar arası gitme eylemi mi (hedefi taşınmaz)? / is this a go-to action?</summary>
    private static bool IsGoToAction(PdfSource source, PdfSyntax.DictEntry action)
    {
        var syntax = source.Syntax;
        var entries = syntax.TryReference(action.Start, out var id, out _)
            ? source.ReadObjectDictionary(id)
            : syntax.Data[action.Start] == (byte)'<' ? syntax.ReadDictionary(action.Start, out _) : null;
        return entries is null || entries.Any(e => e.Key == "/S" && syntax.Text(e.Start, e.End).StartsWith("/GoTo", StringComparison.Ordinal));
    }

    private static async Task WriteObjectAsync(StreamingPdfWriter.PdfOut writer, PdfSource source, int sourceId,
        int newId, Func<int, int> map)
    {
        var syntax = source.Syntax;
        var data = syntax.Data;
        var start = source.ValueStart(sourceId);
        using var body = new MemoryStream();
        var isAnnotation = false;
        var dictionary = data[start] == (byte)'<' && start + 1 < data.Length && data[start + 1] == (byte)'<';
        var dictEnd = dictionary ? 0 : syntax.SkipValue(start);
        List<PdfSyntax.DictEntry>? entries = null;
        if (dictionary)
        {
            entries = syntax.ReadDictionary(start, out dictEnd);
            isAnnotation = entries.Any(e => e.Key == "/Subtype" && IsAnnotationSubtype(syntax.Text(e.Start, e.End)))
                           && entries.Any(e => e.Key == "/Rect");
        }

        var streamAt = syntax.SkipWhite(dictEnd);
        var isStream = dictionary && data.AsSpan(streamAt).StartsWith("stream"u8);
        if (!dictionary)
        {
            syntax.Emit(start, dictEnd, body, map);
            await writer.ObjectBytesAsync(newId, body.ToArray()).ConfigureAwait(false);
            return;
        }

        Write(body, "<<");
        foreach (var entry in entries!)
        {
            if ((isStream && entry.Key == "/Length") || (isAnnotation && DroppedAnnotationKeys.Contains(entry.Key)))
            {
                continue;
            }

            Write(body, " " + entry.Key);
            syntax.Emit(entry.Start, entry.End, body, map);
        }

        if (!isStream)
        {
            Write(body, " >>");
            await writer.ObjectBytesAsync(newId, body.ToArray()).ConfigureAwait(false);
            return;
        }

        var (dataStart, dataLength) = StreamBounds(source, entries, streamAt);
        Write(body, string.Create(CultureInfo.InvariantCulture, $" /Length {dataLength} >>"));
        await writer.StreamObjectAsync(newId, body.ToArray(), new ReadOnlyMemory<byte>(data, dataStart, dataLength))
            .ConfigureAwait(false);
    }

    private static bool IsAnnotationSubtype(string subtype) =>
        subtype is "/Text" or "/Link" or "/FreeText" or "/Line" or "/Square" or "/Circle" or "/Polygon" or "/PolyLine"
            or "/Highlight" or "/Underline" or "/Squiggly" or "/StrikeOut" or "/Stamp" or "/Caret" or "/Ink" or "/FileAttachment"
            or "/Widget" or "/Redact";

    /// <summary>Akış verisinin başlangıcı ve uzunluğu (/Length doğrudan veya dolaylı; tutmazsa endstream aranır).</summary>
    private static (int Start, int Length) StreamBounds(PdfSource source, List<PdfSyntax.DictEntry> entries, int streamKeyword)
    {
        var syntax = source.Syntax;
        var data = syntax.Data;
        var start = streamKeyword + 6;
        if (start < data.Length && data[start] == 13)
        {
            start++;
        }

        if (start < data.Length && data[start] == 10)
        {
            start++;
        }

        var length = -1;
        var entry = entries.FirstOrDefault(e => e.Key == "/Length");
        if (entry.Key is not null)
        {
            var p = entry.Start;
            if (syntax.TryReference(p, out var lengthId, out _))
            {
                if (source.Has(lengthId))
                {
                    var q = source.ValueStart(lengthId);
                    length = syntax.ReadInt(ref q, out var value) ? value : -1;
                }
            }
            else
            {
                length = syntax.ReadInt(ref p, out var value) ? value : -1;
            }
        }

        if (length >= 0 && start + length <= data.Length)
        {
            var after = syntax.SkipWhite(start + length);
            if (data.AsSpan(after).StartsWith("endstream"u8))
            {
                return (start, length);
            }
        }

        // /Length yanlış: endstream'e kadar (öncesindeki satır sonu hariç) / wrong /Length: search for endstream
        var end = data.AsSpan(start).IndexOf("endstream"u8);
        if (end < 0)
        {
            throw new FormatException("endstream bulunamadı");
        }

        var stop = start + end;
        if (stop > start && data[stop - 1] == 10)
        {
            stop--;
        }

        if (stop > start && data[stop - 1] == 13)
        {
            stop--;
        }

        return (start, stop - start);
    }

    private static void Write(Stream stream, string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
