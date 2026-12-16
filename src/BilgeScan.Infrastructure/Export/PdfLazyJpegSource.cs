using System.Globalization;
using System.Text;

namespace BilgeScan.Infrastructure.Export;

/// <summary>Hafif okuyucunun sonucu / result of a lazy lookup.</summary>
internal enum LazyJpegStatus
{
    /// <summary>Sayfada tek DCT görüntüsü bulundu / the page's single JPEG image was found.</summary>
    Found,

    /// <summary>Sayfa uygun değil (görüntü yok/çok, başka süzgeç, boyut farklı) / page does not qualify.</summary>
    NoMatch,

    /// <summary>Dosya biçimi desteklenmiyor (ör. çapraz başvuru akışı, şifreli); çağıran PdfSharp'a geçer / unsupported.</summary>
    Unsupported,
}

/// <summary>
/// PDF'teki sayfa JPEG'ini (/DCTDecode) belgeyi belleğe almadan, yalnızca gereken nesneleri diskten okuyarak verir (OI-38).
/// PdfSharp tüm dosyayı ve her akışı belleğe alır (450 MB'lık PDF'te ≈1,2 GB ek bellek, P007A-R1 ölçümü); bu okuyucu çapraz
/// başvuru tablosunu ve sayfa ağacını okur, sayfa başına yalnızca ilgili görüntü akışını. Yalnızca klasik çapraz başvuru
/// tablolu, şifresiz, artımsız dosyaları destekler; diğerleri için <see cref="LazyJpegStatus.Unsupported"/> döner.
/// Reads a page's JPEG straight from disk without loading the document.
/// </summary>
internal sealed class PdfLazyJpegSource : IDisposable
{
    private const int HeadLimit = 1 << 16;
    private const int LargeHeadLimit = 1 << 22;

    private readonly FileStream _file;
    private readonly Dictionary<int, long> _offsets = new();
    private List<int>? _pages;
    private bool _unsupported;

    private PdfLazyJpegSource(FileStream file)
    {
        _file = file;
    }

    /// <summary>Açar; dosya hafif okuyucuyla okunamazsa null / opens; null when the file is not supported.</summary>
    public static PdfLazyJpegSource? TryOpen(string path)
    {
        FileStream? file = null;
        try
        {
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess);
            var source = new PdfLazyJpegSource(file);
            if (source.ReadStructure())
            {
                return source;
            }
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException or ArgumentException
                                       or OverflowException or IndexOutOfRangeException or InvalidOperationException)
        {
            // desteklenmiyor / unsupported
        }

        file?.Dispose();
        return null;
    }

    public LazyJpegStatus TryGet(int pageIndex, int width, int height, out byte[]? jpeg)
    {
        jpeg = null;
        if (_unsupported || _pages is null)
        {
            return LazyJpegStatus.Unsupported;
        }

        try
        {
            if (pageIndex < 0 || pageIndex >= _pages.Count)
            {
                return LazyJpegStatus.NoMatch;
            }

            var (pageSyntax, page) = ReadDictionary(_pages[pageIndex]);
            var resources = page.FirstOrDefault(e => e.Key == "/Resources");
            if (resources.Key is null)
            {
                return LazyJpegStatus.Unsupported; // kalıtılan kaynaklar: PdfSharp'a bırak
            }

            var (resSyntax, res) = ResolveDictionary(pageSyntax, resources) ?? throw new FormatException("kaynaklar okunamadı");
            var xobjects = res.FirstOrDefault(e => e.Key == "/XObject");
            if (xobjects.Key is null)
            {
                return LazyJpegStatus.NoMatch;
            }

            var (xSyntax, xs) = ResolveDictionary(resSyntax, xobjects) ?? throw new FormatException("XObject okunamadı");
            var images = new List<int>();
            foreach (var entry in xs)
            {
                if (!xSyntax.TryReference(entry.Start, out var id, out _) || !_offsets.ContainsKey(id))
                {
                    continue;
                }

                var (s, d) = ReadDictionary(id);
                var subtype = d.FirstOrDefault(e => e.Key == "/Subtype");
                if (subtype.Key is not null && s.Text(subtype.Start, subtype.End) == "/Image")
                {
                    images.Add(id);
                }
            }

            if (images.Count != 1)
            {
                return LazyJpegStatus.NoMatch;
            }

            var (imageSyntax, image, dictEnd, head) = ReadObject(images[0], HeadLimit);
            var filter = image.FirstOrDefault(e => e.Key == "/Filter");
            if (filter.Key is null || imageSyntax.Text(filter.Start, filter.End) != "/DCTDecode")
            {
                return LazyJpegStatus.NoMatch;
            }

            if (ReadInteger(imageSyntax, image, "/Width") is not { } w || ReadInteger(imageSyntax, image, "/Height") is not { } h)
            {
                return LazyJpegStatus.Unsupported;
            }

            if (w != width || h != height)
            {
                return LazyJpegStatus.NoMatch;
            }

            var length = ReadStreamLength(imageSyntax, image) ?? throw new FormatException("akış uzunluğu okunamadı");
            var at = imageSyntax.SkipWhite(dictEnd);
            if (!imageSyntax.Data.AsSpan(at).StartsWith("stream"u8))
            {
                return LazyJpegStatus.NoMatch;
            }

            var start = at + 6;
            if (start < head.Length && head[start] == 13)
            {
                start++;
            }

            if (start < head.Length && head[start] == 10)
            {
                start++;
            }

            // Akış baytları (diskten yalnızca bu görüntü) ve "endstream" doğrulaması / read only this image stream
            var data = new byte[length];
            _file.Seek(_offsets[images[0]] + start, SeekOrigin.Begin);
            _file.ReadExactly(data);
            var tail = new byte[16];
            var read = _file.ReadAtLeast(tail, tail.Length, throwOnEndOfStream: false);
            var trailer = Encoding.Latin1.GetString(tail, 0, read);
            if (!trailer.TrimStart('\r', '\n', ' ').StartsWith("endstream", StringComparison.Ordinal))
            {
                return LazyJpegStatus.Unsupported;
            }

            jpeg = data;
            return LazyJpegStatus.Found;
        }
        catch (Exception ex) when (ex is FormatException or IOException or ArgumentException or OverflowException
                                       or IndexOutOfRangeException or InvalidOperationException)
        {
            _unsupported = true;
            return LazyJpegStatus.Unsupported;
        }
    }

    public void Dispose() => _file.Dispose();

    // ---------------------------------------------------------------- Yapı / structure

    private bool ReadStructure()
    {
        var length = _file.Length;
        if (length < 32)
        {
            return false;
        }

        var head = new byte[5];
        _file.Seek(0, SeekOrigin.Begin);
        _file.ReadExactly(head);
        if (!head.AsSpan().SequenceEqual("%PDF-"u8))
        {
            return false;
        }

        var tailLength = (int)Math.Min(length, 2048);
        var tail = new byte[tailLength];
        _file.Seek(-tailLength, SeekOrigin.End);
        _file.ReadExactly(tail);
        var at = tail.AsSpan().LastIndexOf("startxref"u8);
        if (at < 0)
        {
            return false;
        }

        var tailSyntax = new PdfSyntax(tail);
        var pos = tailSyntax.SkipWhite(at + 9);
        if (!tailSyntax.ReadInt(ref pos, out var xref) || xref <= 0 || xref >= length)
        {
            return false;
        }

        // Çapraz başvuru tablosu dosyanın sonuna kadar okunur (20 bayt/nesne) / the xref table runs to the end
        if (length - xref > (64L << 20))
        {
            return false; // tablo sonda değil (doğrusallaştırılmış dosya): PdfSharp'a bırak
        }

        var xrefBytes = new byte[length - xref];
        _file.Seek(xref, SeekOrigin.Begin);
        _file.ReadExactly(xrefBytes);
        var syntax = new PdfSyntax(xrefBytes);
        pos = syntax.SkipWhite(0);
        if (!xrefBytes.AsSpan(pos).StartsWith("xref"u8))
        {
            return false;
        }

        pos += 4;
        while (true)
        {
            pos = syntax.SkipWhite(pos);
            if (xrefBytes.AsSpan(pos).StartsWith("trailer"u8))
            {
                pos += 7;
                break;
            }

            if (!syntax.ReadInt(ref pos, out var first) || (pos = syntax.SkipWhite(pos)) < 0
                || !syntax.ReadInt(ref pos, out var count))
            {
                return false;
            }

            for (var i = 0; i < count; i++)
            {
                pos = syntax.SkipWhite(pos);
                if (!syntax.ReadInt(ref pos, out var offset) || (pos = syntax.SkipWhite(pos)) < 0 || !syntax.ReadInt(ref pos, out _)
                    || (pos = syntax.SkipWhite(pos)) >= xrefBytes.Length)
                {
                    return false;
                }

                var kind = xrefBytes[pos++];
                if (kind == (byte)'n' && offset > 0 && offset < length)
                {
                    _offsets[first + i] = offset;
                }
                else if (kind != (byte)'f')
                {
                    return false;
                }
            }
        }

        var trailer = syntax.ReadDictionary(pos, out _);
        if (trailer.Any(e => e.Key is "/Encrypt" or "/Prev" or "/XRefStm")
            || trailer.FirstOrDefault(e => e.Key == "/Root") is not { Key: not null } root
            || !syntax.TryReference(root.Start, out var rootId, out _) || !_offsets.ContainsKey(rootId))
        {
            return false;
        }

        var (catalogSyntax, catalog) = ReadDictionary(rootId);
        if (catalog.FirstOrDefault(e => e.Key == "/Pages") is not { Key: not null } pages
            || !catalogSyntax.TryReference(pages.Start, out var treeId, out _))
        {
            return false;
        }

        var leaves = new List<int>();
        if (!CollectPages(treeId, leaves, 0))
        {
            return false;
        }

        _pages = leaves;
        return leaves.Count > 0;
    }

    private bool CollectPages(int nodeId, List<int> leaves, int depth)
    {
        if (depth > 32 || !_offsets.ContainsKey(nodeId))
        {
            return false;
        }

        var (syntax, node) = ReadDictionary(nodeId, LargeHeadLimit);
        var kids = node.FirstOrDefault(e => e.Key == "/Kids");
        if (kids.Key is null)
        {
            leaves.Add(nodeId);
            return true;
        }

        if (node.Any(e => e.Key == "/Resources"))
        {
            // Üst düğümde kalıtılan kaynak: bu hafif okuyucu desteklemez / inherited resources are left to PdfSharp
            return false;
        }

        var pos = syntax.SkipWhite(kids.Start);
        if (syntax.Data[pos] != (byte)'[')
        {
            return false;
        }

        pos++;
        while (true)
        {
            pos = syntax.SkipWhite(pos);
            if (syntax.Data[pos] == (byte)']')
            {
                return true;
            }

            if (!syntax.TryReference(pos, out var kid, out pos) || !CollectPages(kid, leaves, depth + 1))
            {
                return false;
            }
        }
    }

    // ---------------------------------------------------------------- Nesne okuma / object reads

    private (PdfSyntax Syntax, List<PdfSyntax.DictEntry> Entries) ReadDictionary(int id, int limit = HeadLimit)
    {
        var (syntax, entries, _, _) = ReadObject(id, limit);
        return (syntax, entries);
    }

    /// <summary>Nesnenin başını okur; sözlüğü ayrıştırır (büyükse daha çok okuyarak) / reads and parses an object's dictionary.</summary>
    private (PdfSyntax Syntax, List<PdfSyntax.DictEntry> Entries, int DictEnd, byte[] Head) ReadObject(int id, int limit)
    {
        foreach (var size in limit >= LargeHeadLimit ? new[] { LargeHeadLimit } : new[] { limit, LargeHeadLimit })
        {
            var offset = _offsets[id];
            var buffer = new byte[(int)Math.Min(size, _file.Length - offset)];
            _file.Seek(offset, SeekOrigin.Begin);
            _file.ReadExactly(buffer);
            var syntax = new PdfSyntax(buffer);
            var pos = 0;
            if (!syntax.ReadInt(ref pos, out var number) || number != id)
            {
                throw new FormatException("nesne numarası uyuşmuyor");
            }

            pos = syntax.SkipWhite(pos);
            if (!syntax.ReadInt(ref pos, out _))
            {
                throw new FormatException("üretim numarası yok");
            }

            pos = syntax.SkipWhite(pos);
            if (!buffer.AsSpan(pos).StartsWith("obj"u8))
            {
                throw new FormatException("obj yok");
            }

            try
            {
                var entries = syntax.ReadDictionary(pos + 3, out var end);
                return (syntax, entries, end, buffer);
            }
            catch (FormatException) when (size < LargeHeadLimit)
            {
                // sözlük tampondan büyük: daha çok oku / dictionary larger than the buffer: read more
            }
        }

        throw new FormatException("sözlük çok büyük");
    }

    /// <summary>Girdinin değeri sözlükse (doğrudan veya başvuruyla) okur / reads a dictionary value, inline or by reference.</summary>
    private (PdfSyntax Syntax, List<PdfSyntax.DictEntry> Entries)? ResolveDictionary(PdfSyntax syntax, PdfSyntax.DictEntry entry)
    {
        if (syntax.TryReference(entry.Start, out var id, out _))
        {
            return _offsets.ContainsKey(id) ? ReadDictionary(id) : null;
        }

        return syntax.Data[entry.Start] == (byte)'<' ? (syntax, syntax.ReadDictionary(entry.Start, out _)) : null;
    }

    private static int? ReadInteger(PdfSyntax syntax, List<PdfSyntax.DictEntry> entries, string key)
    {
        var entry = entries.FirstOrDefault(e => e.Key == key);
        if (entry.Key is null)
        {
            return null;
        }

        return int.TryParse(syntax.Text(entry.Start, entry.End), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private int? ReadStreamLength(PdfSyntax syntax, List<PdfSyntax.DictEntry> entries)
    {
        var entry = entries.FirstOrDefault(e => e.Key == "/Length");
        if (entry.Key is null)
        {
            return null;
        }

        if (syntax.TryReference(entry.Start, out var id, out _))
        {
            if (!_offsets.TryGetValue(id, out var offset))
            {
                return null;
            }

            var buffer = new byte[(int)Math.Min(64, _file.Length - offset)];
            _file.Seek(offset, SeekOrigin.Begin);
            _file.ReadExactly(buffer);
            var text = new PdfSyntax(buffer);
            var pos = 0;
            if (!text.ReadInt(ref pos, out _) || (pos = text.SkipWhite(pos)) < 0 || !text.ReadInt(ref pos, out _)
                || (pos = text.SkipWhite(pos)) < 0 || !buffer.AsSpan(pos).StartsWith("obj"u8))
            {
                return null;
            }

            pos = text.SkipWhite(pos + 3);
            return text.ReadInt(ref pos, out var indirect) ? indirect : null;
        }

        return int.TryParse(syntax.Text(entry.Start, entry.End), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
               && value >= 0
            ? value
            : null;
    }
}
