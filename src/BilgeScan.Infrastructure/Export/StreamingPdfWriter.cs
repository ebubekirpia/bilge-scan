using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// Akışlı PDF yazıcı (D-059): sayfa görüntüleri dosyadan diske doğrudan kopyalanır; bellek kullanımı sayfa sayısından
/// bağımsızdır ve hiçbir görüntü çözülmez veya yeniden kodlanmaz.
/// <list type="bullet">
/// <item>JPEG → /DCTDecode (baytlar aynen; gri, RGB, CMYK).</item>
/// <item>PNG (taramalı değil, ≤ 8 bit; gri, RGB, paletli — 1 bit S/B dahil) → IDAT verisi aynen, /FlateDecode + PNG
/// öngörücüsü. 1 bit sayfa 1 bit kalır.</item>
/// <item>Fiziksel ölçü piksel/DPI'dan; döndürme /Rotate (tahribatsız).</item>
/// </list>
/// Desteklenmeyen sayfa (vektör PDF sayfası, alfa kanallı/16 bit/taramalı PNG) için <see cref="CanWrite"/> false döner;
/// bu durumda NAPS2 dışa aktarıcısı kullanılır.
/// Streaming PDF writer: image bytes are copied from file to disk, never decoded or re-encoded; O(1) memory.
/// </summary>
public static class StreamingPdfWriter
{
    private const int CopyBuffer = 1 << 16;

    /// <summary>Bu sayfa akışlı yazılabilir mi? / can this page be streamed?</summary>
    public static bool CanWrite(ExportPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.VectorPdfPath is not null || page.Dpi <= 0)
        {
            return false;
        }

        try
        {
            return ImageHeader.DetectFormat(page.ImagePath) switch
            {
                "jpeg" => ReadJpegInfo(page.ImagePath) is not null,
                "png" => ReadPngInfo(page.ImagePath) is not null,
                _ => false,
            };
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Karışık belgede bu sayfa akışlı yazılabilir mi? Raster sayfa <see cref="CanWrite"/> ile; içe aktarılmış vektör sayfa
    /// kaynağı kopyalanabiliyorsa (OI-30). Can this page go through the streaming path, vector pages included?
    /// </summary>
    public static bool CanWriteOrCopy(ExportPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return page.VectorPdfPath is null ? CanWrite(page) : PdfVectorCopier.CanCopy(page.VectorPdfPath);
    }

    public static Task WriteAsync(IReadOnlyList<ExportPage> pages, string path, string title,
        IProgress<TransferProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pages);
        return WriteAsync([.. pages.Select(p => new PreparedPage(p, PreparedKind.Original))], path, title, progress,
            cancellationToken, null);
    }

    internal static async Task WriteAsync(IReadOnlyList<PreparedPage> prepared, string path, string title,
        IProgress<TransferProgress>? progress, CancellationToken cancellationToken,
        IReadOnlyList<OcrPageResult?>? ocr = null)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        var pages = prepared.Select(p => p.Page).ToList();
        var offsets = new List<long> { 0 }; // nesne 0 / object 0 (free)
        var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, CopyBuffer,
            FileOptions.Asynchronous);
        await using (stream.ConfigureAwait(false))
        {
            var writer = new PdfOut(stream, offsets);
            await writer.RawAsync("%PDF-1.5\n%âãÏÓ\n", latin1: true).ConfigureAwait(false);

            // 1 katalog, 2 sayfa ağacı (sonda yazılır), 3 bilgi / 1 catalog, 2 pages (written last), 3 info
            offsets.AddRange([0, 0, 0]);
            await writer.ObjectAsync(1, "<< /Type /Catalog /Pages 2 0 R >>").ConfigureAwait(false);
            await writer.ObjectAsync(3, Info(title)).ConfigureAwait(false);

            var fontMap = ocr is null || !ocr.Any(r => r is not null) ? null : new OcrFontMap(ocr);
            var fontId = fontMap is null ? 0 : writer.Reserve();
            var toUnicodeId = fontMap is null ? 0 : writer.Reserve();
            var glyphId = fontMap is null ? 0 : writer.Reserve();

            var kids = new List<int>();
            for (var i = 0; i < pages.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var page = pages[i];
                if (prepared[i].Kind == PreparedKind.Vector)
                {
                    // İçe aktarılmış vektör/metin sayfası: nesneleri aynen, akışlı kopyalanır (OI-30)
                    var source = PdfSource.TryLoad(page.VectorPdfPath!) ?? throw new ExportFailedException(ExportErrorKind.SourceMissing);
                    kids.Add(await PdfVectorCopier.WriteAsync(writer, source, page.Rotation, cancellationToken).ConfigureAwait(false));
                    progress?.Report(new TransferProgress(i + 1, pages.Count));
                    continue;
                }

                var imageId = writer.Reserve();
                await WriteImageAsync(writer, imageId, prepared[i], cancellationToken).ConfigureAwait(false);

                var width = page.PixelWidth / page.Dpi * 72.0;
                var height = page.PixelHeight / page.Dpi * 72.0;
                var drawing = $"q {N(width)} 0 0 {N(height)} 0 0 cm /Im0 Do Q";
                if (fontMap is not null && ocr![i] is { } recognised)
                {
                    drawing += "\n" + PdfTextLayer.Build(recognised, page.Rotation, width, height, fontMap);
                }

                var content = Encoding.ASCII.GetBytes(drawing);
                var contentId = writer.Reserve();
                await writer.StreamObjectAsync(contentId, $"<< /Length {content.Length} >>", content).ConfigureAwait(false);

                var rotate = ((page.Rotation % 360) + 360) % 360;
                var pageId = writer.Reserve();
                await writer.ObjectAsync(pageId,
                    $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(width)} {N(height)}]{(rotate != 0 ? $" /Rotate {rotate}" : string.Empty)} " +
                    $"/Resources << /XObject << /Im0 {imageId} 0 R >>{(fontMap is null ? string.Empty : $" /Font << /F1 {fontId} 0 R >>")} >> /Contents {contentId} 0 R >>").ConfigureAwait(false);
                kids.Add(pageId);
                progress?.Report(new TransferProgress(i + 1, pages.Count));
            }

            if (fontMap is not null)
            {
                await WriteInvisibleFontAsync(writer, fontMap, fontId, toUnicodeId, glyphId).ConfigureAwait(false);
            }

            await writer.ObjectAsync(2,
                $"<< /Type /Pages /Count {kids.Count} /Kids [{string.Join(' ', kids.Select(k => $"{k} 0 R"))}] >>").ConfigureAwait(false);

            var xref = stream.Position;
            var sb = new StringBuilder();
            sb.Append(CultureInfo.InvariantCulture, $"xref\n0 {offsets.Count}\n0000000000 65535 f \n");
            for (var id = 1; id < offsets.Count; id++)
            {
                sb.Append(CultureInfo.InvariantCulture, $"{offsets[id]:D10} 00000 n \n");
            }

            var fileId = Guid.NewGuid().ToString("N").ToUpperInvariant();
            sb.Append(CultureInfo.InvariantCulture,
                $"trailer\n<< /Size {offsets.Count} /Root 1 0 R /Info 3 0 R /ID [<{fileId}> <{fileId}>] >>\nstartxref\n{xref}\n%%EOF\n");
            await writer.RawAsync(sb.ToString()).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Görünmez metin yazı tipi: Type 3, her glif boş (hiçbir şey çizmez), ToUnicode ile arama/kopyalama doğru metni
    /// verir. Gömülü olduğu için hiçbir okuyucu yazı tipi arayıp değiştirmez.
    /// Invisible text font: Type 3 with empty glyphs and a ToUnicode map; fully embedded.
    /// </summary>
    private static async Task WriteInvisibleFontAsync(PdfOut writer, OcrFontMap map, int fontId, int toUnicodeId, int glyphId)
    {
        var chars = map.Chars;
        await writer.StreamObjectAsync(glyphId, $"<< /Length {Encoding.ASCII.GetByteCount($"{PdfTextLayer.GlyphWidth} 0 d0")} >>",
            Encoding.ASCII.GetBytes($"{PdfTextLayer.GlyphWidth} 0 d0")).ConfigureAwait(false);

        var cmap = new StringBuilder();
        cmap.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n");
        cmap.Append("/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n");
        cmap.Append("/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<00> <FF>\nendcodespacerange\n");
        for (var start = 0; start < chars.Count; start += 100)
        {
            var count = Math.Min(100, chars.Count - start);
            cmap.Append(CultureInfo.InvariantCulture, $"{count} beginbfchar\n");
            for (var i = 0; i < count; i++)
            {
                cmap.Append(CultureInfo.InvariantCulture, $"<{start + i + 1:X2}> <{(int)chars[start + i]:X4}>\n");
            }

            cmap.Append("endbfchar\n");
        }

        cmap.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        var cmapBytes = Encoding.ASCII.GetBytes(cmap.ToString());
        await writer.StreamObjectAsync(toUnicodeId, $"<< /Length {cmapBytes.Length} >>", cmapBytes).ConfigureAwait(false);

        var names = string.Join(' ', Enumerable.Range(1, chars.Count).Select(i => $"/g{i}"));
        var procs = string.Join(' ', Enumerable.Range(1, chars.Count).Select(i => $"/g{i} {glyphId} 0 R"));
        var widths = string.Join(' ', Enumerable.Repeat(PdfTextLayer.GlyphWidth.ToString(CultureInfo.InvariantCulture), chars.Count));
        await writer.ObjectAsync(fontId,
            "<< /Type /Font /Subtype /Type3 /FontBBox [0 0 0 0] /FontMatrix [0.001 0 0 0.001 0 0] " +
            $"/CharProcs << {procs} >> /Encoding << /Type /Encoding /Differences [1 {names}] >> " +
            $"/FirstChar 1 /LastChar {chars.Count} /Widths [{widths}] /ToUnicode {toUnicodeId} 0 R /Resources << >> >>")
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Vektör sayfa içerebilen akışlı çıktıyı belleğe almadan doğrular: başlık, çapraz başvuru tablosundaki her nesnenin
    /// konumu, sayfa sayısı/sırası ve her sayfanın /Rotate ile ölçüsü (raster: kullanıcı döndürmesi; vektör: kaynak + kullanıcı
    /// döndürmesi, kaynak kutu). Verifies a streamed document that may hold vector pages without loading it.
    /// </summary>
    internal static void VerifyDocument(string path, IReadOnlyList<ExportPage> pages)
    {
        using var stream = File.OpenRead(path);
        var entries = ReadXref(stream);
        var count = entries.Count;
        if (count < 4 + pages.Count)
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        VerifyObjectOffsets(stream, entries);
        var kids = ReadKids(stream, entries);
        if (kids.Count != pages.Count)
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            var (rotate, box) = ReadPageGeometry(stream, entries, kids[i]);
            if (page.VectorPdfPath is null)
            {
                if (rotate != (((page.Rotation % 360) + 360) % 360))
                {
                    throw new ExportFailedException(ExportErrorKind.InvalidOutput);
                }

                continue;
            }

            var source = PdfSource.TryLoad(page.VectorPdfPath) ?? throw new ExportFailedException(ExportErrorKind.InvalidOutput);
            var expected = ((source.Rotate + page.Rotation) % 360 + 360) % 360;
            if (rotate != expected || box is null || source.MediaBox is null
                || !box.Zip(source.MediaBox).All(pair => Math.Abs(pair.First - pair.Second) < 0.01))
            {
                // Vektör sayfanın görünen yönü ve ölçüsü kaynakla aynı olmalı (çift döndürme yok) / no double rotation
                throw new ExportFailedException(ExportErrorKind.InvalidOutput,
                    new InvalidOperationException($"sayfa {i + 1}: beklenen /Rotate {expected}, çıktı {rotate}"));
            }
        }
    }

    private static List<long> ReadXref(FileStream stream)
    {
        Span<byte> head = stackalloc byte[8];
        stream.Seek(0, SeekOrigin.Begin);
        stream.ReadExactly(head);
        if (!head[..5].SequenceEqual("%PDF-"u8))
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        var tailLength = (int)Math.Min(stream.Length, 1024);
        stream.Seek(-tailLength, SeekOrigin.End);
        var tail = new byte[tailLength];
        stream.ReadExactly(tail);
        var text = Encoding.ASCII.GetString(tail);
        var start = text.LastIndexOf("startxref", StringComparison.Ordinal);
        if (start < 0 || !text.TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal)
            || !long.TryParse(text[(start + 9)..].Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].Trim(),
                CultureInfo.InvariantCulture, out var xref))
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        stream.Seek(xref, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 1 << 16, leaveOpen: true);
        if (reader.ReadLine() != "xref")
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        var count = int.Parse(reader.ReadLine()!.Split(' ')[1], CultureInfo.InvariantCulture);
        var entries = new List<long>(count);
        for (var i = 0; i < count; i++)
        {
            entries.Add(long.Parse(reader.ReadLine()![..10], CultureInfo.InvariantCulture));
        }

        return entries;
    }

    private static void VerifyObjectOffsets(FileStream stream, List<long> entries)
    {
        Span<byte> probe = stackalloc byte[24];
        for (var id = 1; id < entries.Count; id++)
        {
            stream.Seek(entries[id], SeekOrigin.Begin);
            var read = stream.ReadAtLeast(probe, probe.Length, throwOnEndOfStream: false);
            if (!Encoding.ASCII.GetString(probe[..read]).StartsWith($"{id} 0 obj", StringComparison.Ordinal))
            {
                throw new ExportFailedException(ExportErrorKind.InvalidOutput);
            }
        }
    }

    /// <summary>Sayfa ağacı nesnesinden (2) sayfa nesnesi numaralarını sırayla okur / page object ids in order.</summary>
    private static List<int> ReadKids(FileStream stream, List<long> entries)
    {
        var syntax = new PdfSyntax(ReadObjectBytes(stream, entries, 2, 1 << 22));
        try
        {
            var start = syntax.SkipWhite(Skip(syntax, "obj"));
            var kids = syntax.ReadDictionary(start, out _).First(e => e.Key == "/Kids");
            var ids = new List<int>();
            var pos = syntax.SkipWhite(kids.Start) + 1;
            while (true)
            {
                pos = syntax.SkipWhite(pos);
                if (syntax.Data[pos] == (byte)']')
                {
                    return ids;
                }

                if (!syntax.TryReference(pos, out var id, out pos))
                {
                    throw new FormatException("sayfa başvurusu bekleniyordu");
                }

                ids.Add(id);
            }
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput, ex);
        }
    }

    private static (int Rotate, double[]? Box) ReadPageGeometry(FileStream stream, List<long> entries, int pageId)
    {
        try
        {
            // Sayfa sözlüğü küçüktür; çok büyük açıklama dizisi için ikinci denemede daha çok okunur
            foreach (var limit in new[] { 1 << 16, 1 << 22 })
            {
                var syntax = new PdfSyntax(ReadObjectBytes(stream, entries, pageId, limit));
                try
                {
                    var dict = syntax.ReadDictionary(syntax.SkipWhite(Skip(syntax, "obj")), out _);
                    var rotate = 0;
                    if (dict.FirstOrDefault(e => e.Key == "/Rotate") is { Key: not null } r)
                    {
                        rotate = int.Parse(syntax.Text(r.Start, r.End), CultureInfo.InvariantCulture);
                    }

                    double[]? box = null;
                    if (dict.FirstOrDefault(e => e.Key == "/MediaBox") is { Key: not null } m)
                    {
                        box = [.. syntax.Text(m.Start, m.End).Trim('[', ']', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries)
                            .Select(v => double.Parse(v, CultureInfo.InvariantCulture))];
                    }

                    return (rotate, box);
                }
                catch (FormatException) when (limit < 1 << 22)
                {
                    // daha çok oku / read more
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput, ex);
        }

        throw new ExportFailedException(ExportErrorKind.InvalidOutput);
    }

    private static byte[] ReadObjectBytes(FileStream stream, List<long> entries, int id, int limit)
    {
        stream.Seek(entries[id], SeekOrigin.Begin);
        var buffer = new byte[(int)Math.Min(limit, stream.Length - entries[id])];
        stream.ReadExactly(buffer);
        return buffer;
    }

    /// <summary>"N G obj" başlığının sonu / end of the "N G obj" header.</summary>
    private static int Skip(PdfSyntax syntax, string keyword)
    {
        var index = Encoding.ASCII.GetString(syntax.Data, 0, Math.Min(64, syntax.Data.Length)).IndexOf(keyword, StringComparison.Ordinal);
        return index < 0 ? throw new FormatException("nesne başlığı yok") : index + keyword.Length;
    }

    /// <summary>
    /// Yazılan dosyanın yapısını belleğe almadan doğrular: başlık, sayfa sayısı, çapraz başvuru tablosundaki her
    /// nesnenin konumu. Verifies the structure without loading the file.
    /// </summary>
    public static void Verify(string path, int expectedPages)
    {
        using var stream = File.OpenRead(path);
        Span<byte> head = stackalloc byte[8];
        stream.ReadExactly(head);
        if (!head[..5].SequenceEqual("%PDF-"u8))
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        var tailLength = (int)Math.Min(stream.Length, 1024);
        stream.Seek(-tailLength, SeekOrigin.End);
        var tail = new byte[tailLength];
        stream.ReadExactly(tail);
        var text = Encoding.ASCII.GetString(tail);
        var start = text.LastIndexOf("startxref", StringComparison.Ordinal);
        if (start < 0 || !text.TrimEnd().EndsWith("%%EOF", StringComparison.Ordinal)
            || !long.TryParse(text[(start + 9)..].Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].Trim(),
                CultureInfo.InvariantCulture, out var xref))
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        stream.Seek(xref, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 1 << 16, leaveOpen: true);
        if (reader.ReadLine() != "xref")
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        var count = int.Parse(reader.ReadLine()!.Split(' ')[1], CultureInfo.InvariantCulture);
        // 4 + sayfa başına 3 nesne; OCR varsa +3 (görünmez yazı tipi, ToUnicode, glif) / +3 font objects with OCR
        var baseCount = 4 + (expectedPages * 3);
        if (count != baseCount && count != baseCount + 3)
        {
            throw new ExportFailedException(ExportErrorKind.InvalidOutput);
        }

        var entries = new List<long>();
        for (var i = 0; i < count; i++)
        {
            entries.Add(long.Parse(reader.ReadLine()![..10], CultureInfo.InvariantCulture));
        }

        Span<byte> probe = stackalloc byte[24];
        for (var id = 1; id < count; id++)
        {
            stream.Seek(entries[id], SeekOrigin.Begin);
            var read = stream.ReadAtLeast(probe, probe.Length, throwOnEndOfStream: false);
            if (!Encoding.ASCII.GetString(probe[..read]).StartsWith($"{id} 0 obj", StringComparison.Ordinal))
            {
                throw new ExportFailedException(ExportErrorKind.InvalidOutput);
            }
        }
    }

    // ---------------------------------------------------------------- Görüntü / images

    private static async Task WriteImageAsync(PdfOut writer, int id, PreparedPage prepared,
        CancellationToken cancellationToken)
    {
        if (prepared.Kind == PreparedKind.G4)
        {
            var data = prepared.DataPath ?? throw new ExportFailedException(ExportErrorKind.SourceMissing);
            var size = new FileInfo(data).Length;
            await writer.BeginObjectAsync(id,
                $"<< /Type /XObject /Subtype /Image /Width {prepared.Page.PixelWidth} /Height {prepared.Page.PixelHeight} " +
                "/ColorSpace /DeviceGray /BitsPerComponent 1 /Filter /CCITTFaxDecode " +
                $"/DecodeParms << /K -1 /Columns {prepared.Page.PixelWidth} /Rows {prepared.Page.PixelHeight} >> " +
                $"/Length {size} >>\nstream\n").ConfigureAwait(false);
            var g4 = File.OpenRead(data);
            await using (g4.ConfigureAwait(false))
            {
                await g4.CopyToAsync(writer.Stream, CopyBuffer, cancellationToken).ConfigureAwait(false);
            }

            await writer.RawAsync("\nendstream\nendobj\n").ConfigureAwait(false);
            return;
        }

        var path = prepared.Kind == PreparedKind.Jpeg
            ? prepared.DataPath ?? throw new ExportFailedException(ExportErrorKind.SourceMissing)
            : prepared.Page.ImagePath;
        if (ImageHeader.DetectFormat(path) == "jpeg")
        {
            var info = ReadJpegInfo(path) ?? throw new ExportFailedException(ExportErrorKind.SourceMissing);
            var length = new FileInfo(path).Length;
            var colorSpace = info.Components switch { 1 => "/DeviceGray", 4 => "/DeviceCMYK", _ => "/DeviceRGB" };
            var decode = info.Components == 4 && info.AdobeInverted ? " /Decode [1 0 1 0 1 0 1 0]" : string.Empty;
            await writer.BeginObjectAsync(id,
                $"<< /Type /XObject /Subtype /Image /Width {info.Width} /Height {info.Height} /ColorSpace {colorSpace} " +
                $"/BitsPerComponent 8{decode} /Filter /DCTDecode /Length {length} >>\nstream\n").ConfigureAwait(false);
            var source = File.OpenRead(path);
            await using (source.ConfigureAwait(false))
            {
                await source.CopyToAsync(writer.Stream, CopyBuffer, cancellationToken).ConfigureAwait(false);
            }

            await writer.RawAsync("\nendstream\nendobj\n").ConfigureAwait(false);
            return;
        }

        var png = ReadPngInfo(path) ?? throw new ExportFailedException(ExportErrorKind.SourceMissing);
        var (space, colors) = png.ColorType switch
        {
            0 => ("/DeviceGray", 1),
            2 => ("/DeviceRGB", 3),
            _ => ($"[/Indexed /DeviceRGB {(png.Palette.Length / 3) - 1} <{Convert.ToHexString(png.Palette)}>]", 1),
        };
        await writer.BeginObjectAsync(id,
            $"<< /Type /XObject /Subtype /Image /Width {png.Width} /Height {png.Height} /ColorSpace {space} " +
            $"/BitsPerComponent {png.BitDepth} /Filter /FlateDecode " +
            $"/DecodeParms << /Predictor 15 /Colors {colors} /BitsPerComponent {png.BitDepth} /Columns {png.Width} >> " +
            $"/Length {png.IdatLength} >>\nstream\n").ConfigureAwait(false);
        var file = File.OpenRead(path);
        await using (file.ConfigureAwait(false))
        {
            var buffer = new byte[CopyBuffer];
            foreach (var (offset, length) in png.IdatChunks)
            {
                file.Seek(offset, SeekOrigin.Begin);
                var remaining = length;
                while (remaining > 0)
                {
                    var read = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)),
                        cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        throw new ExportFailedException(ExportErrorKind.SourceMissing);
                    }

                    await writer.Stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    remaining -= read;
                }
            }
        }

        await writer.RawAsync("\nendstream\nendobj\n").ConfigureAwait(false);
    }

    internal sealed record JpegInfo(int Width, int Height, int Components, bool AdobeInverted);

    internal static JpegInfo? ReadJpegInfo(string path)
    {
        using var stream = File.OpenRead(path);
        var b = new byte[(int)Math.Min(stream.Length, 1 << 20)];
        stream.ReadExactly(b);
        var adobe = false;
        var pos = 2;
        while (pos + 4 <= b.Length)
        {
            if (b[pos] != 0xFF)
            {
                pos++;
                continue;
            }

            var marker = b[pos + 1];
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7) or 0xFF)
            {
                pos += marker == 0xFF ? 1 : 2;
                continue;
            }

            var length = (b[pos + 2] << 8) | b[pos + 3];
            if (marker == 0xEE && pos + 9 < b.Length && b[pos + 4] == (byte)'A' && b[pos + 5] == (byte)'d')
            {
                adobe = true;
            }

            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC && pos + 9 < b.Length)
            {
                // Aritmetik kodlama (C9–CB, CD–CF) PDF okuyucularında sorunlu olabilir → NAPS2 yolu
                if (marker is >= 0xC9 and <= 0xCB or >= 0xCD)
                {
                    return null;
                }

                var components = b[pos + 9];
                return components is 1 or 3 or 4
                    ? new JpegInfo((b[pos + 7] << 8) | b[pos + 8], (b[pos + 5] << 8) | b[pos + 6], components, adobe)
                    : null;
            }

            pos += 2 + length;
        }

        return null;
    }

    internal sealed record PngInfo(int Width, int Height, int BitDepth, int ColorType, byte[] Palette,
        IReadOnlyList<(long Offset, long Length)> IdatChunks, long IdatLength);

    internal static PngInfo? ReadPngInfo(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[8];
        stream.Seek(8, SeekOrigin.Begin);
        int width = 0, height = 0, bitDepth = 0, colorType = -1;
        var palette = Array.Empty<byte>();
        var idat = new List<(long, long)>();
        long total = 0;
        while (stream.Position + 8 <= stream.Length)
        {
            stream.ReadExactly(header);
            var length = BinaryPrimitives.ReadUInt32BigEndian(header);
            var type = Encoding.ASCII.GetString(header[4..]);
            var dataStart = stream.Position;
            switch (type)
            {
                case "IHDR":
                    var ihdr = new byte[13];
                    stream.ReadExactly(ihdr);
                    width = BinaryPrimitives.ReadInt32BigEndian(ihdr);
                    height = BinaryPrimitives.ReadInt32BigEndian(ihdr.AsSpan(4));
                    bitDepth = ihdr[8];
                    colorType = ihdr[9];
                    if (ihdr[12] != 0)
                    {
                        return null; // taramalı (interlaced)
                    }

                    break;
                case "PLTE":
                    palette = new byte[length];
                    stream.ReadExactly(palette);
                    break;
                case "IDAT":
                    idat.Add((dataStart, length));
                    total += length;
                    break;
                case "IEND":
                    stream.Position = stream.Length;
                    break;
            }

            stream.Position = dataStart + length + 4; // + CRC
        }

        var supported = width > 0 && height > 0 && idat.Count > 0 && bitDepth is 1 or 2 or 4 or 8
                        && (colorType == 0 || (colorType == 2 && bitDepth == 8) || (colorType == 3 && palette.Length >= 3));
        return supported ? new PngInfo(width, height, bitDepth, colorType, palette, idat, total) : null;
    }

    // ---------------------------------------------------------------- Yardımcılar / helpers

    private static string N(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string Info(string title)
    {
        var now = DateTimeOffset.Now;
        var offset = now.Offset;
        var date = FormattableString.Invariant(
            $"D:{now:yyyyMMddHHmmss}{(offset < TimeSpan.Zero ? '-' : '+')}{Math.Abs(offset.Hours):D2}'{Math.Abs(offset.Minutes):D2}'");
        // Unicode başlık UTF-16BE (BOM) olarak / Unicode title as UTF-16BE with BOM
        var titleHex = Convert.ToHexString([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(title)]);
        return $"<< /Title <{titleHex}> /Creator (Bilge Scan) /Producer (Bilge Scan) /CreationDate ({date}) >>";
    }

    /// <summary>Nesne konumlarını izleyen yazıcı / writer that records object offsets.</summary>
    internal sealed class PdfOut(Stream stream, List<long> offsets)
    {
        public Stream Stream => stream;

        public int Reserve()
        {
            offsets.Add(0);
            return offsets.Count - 1;
        }

        public Task RawAsync(string text, bool latin1 = false)
        {
            var bytes = latin1 ? Encoding.Latin1.GetBytes(text) : Encoding.ASCII.GetBytes(text);
            return stream.WriteAsync(bytes, 0, bytes.Length);
        }

        public Task BeginObjectAsync(int id, string dictionaryAndStream)
        {
            offsets[id] = stream.Position;
            return RawAsync($"{id} 0 obj\n{dictionaryAndStream}");
        }

        public Task ObjectAsync(int id, string body)
        {
            offsets[id] = stream.Position;
            return RawAsync($"{id} 0 obj\n{body}\nendobj\n");
        }

        /// <summary>Gövdesi hazır bayt olan nesne (başka PDF'ten kopyalanan) / object with a ready-made body.</summary>
        public async Task ObjectBytesAsync(int id, byte[] body)
        {
            offsets[id] = stream.Position;
            await RawAsync($"{id} 0 obj\n").ConfigureAwait(false);
            await stream.WriteAsync(body).ConfigureAwait(false);
            await RawAsync("\nendobj\n").ConfigureAwait(false);
        }

        public async Task StreamObjectAsync(int id, byte[] dictionary, ReadOnlyMemory<byte> data)
        {
            offsets[id] = stream.Position;
            await RawAsync($"{id} 0 obj\n").ConfigureAwait(false);
            await stream.WriteAsync(dictionary).ConfigureAwait(false);
            await RawAsync("\nstream\n").ConfigureAwait(false);
            await stream.WriteAsync(data).ConfigureAwait(false);
            await RawAsync("\nendstream\nendobj\n").ConfigureAwait(false);
        }

        public async Task StreamObjectAsync(int id, string dictionary, byte[] data)
        {
            await BeginObjectAsync(id, dictionary + "\nstream\n").ConfigureAwait(false);
            await stream.WriteAsync(data).ConfigureAwait(false);
            await RawAsync("\nendstream\nendobj\n").ConfigureAwait(false);
        }
    }
}
