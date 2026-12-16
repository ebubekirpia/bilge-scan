namespace BilgeScan.Infrastructure.Export.Imaging;

/// <summary>
/// Temel (baseline) JPEG kodlayıcı (P005). Gri (1 bileşen) ve renkli (YCbCr, isteğe bağlı 4:2:0) sayfaları yazar;
/// standart Huffman tablolarını ve libjpeg uyumlu kalite ölçeklemesini kullanır. Platformdan bağımsızdır (GDI+/Skia
/// farkı yok), böylece çıktı her yerde aynıdır ve gri sayfa gerçekten tek bileşenli yazılır.
/// Baseline JPEG encoder (grey and YCbCr, optional 4:2:0); platform independent.
/// </summary>
internal static class JpegEncoder
{
    private static readonly byte[] DcLuminanceBits = [0x00, 0x01, 0x05, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
    private static readonly byte[] DcLuminanceValues = [0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B];
    private static readonly byte[] DcChrominanceBits = [0x00, 0x03, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00];
    private static readonly byte[] DcChrominanceValues = [0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B];
    private static readonly byte[] AcLuminanceBits = [0x00, 0x02, 0x01, 0x03, 0x03, 0x02, 0x04, 0x03, 0x05, 0x05, 0x04, 0x04, 0x00, 0x00, 0x01, 0x7D];
    private static readonly byte[] AcLuminanceValues = [0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07, 0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xA1, 0x08, 0x23, 0x42, 0xB1, 0xC1, 0x15, 0x52, 0xD1, 0xF0, 0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0A, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2A, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4A, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6A, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89, 0x8A, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xC2, 0xC3, 0xC4, 0xC5, 0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA, 0xE1, 0xE2, 0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF1, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF8, 0xF9, 0xFA];
    private static readonly byte[] AcChrominanceBits = [0x00, 0x02, 0x01, 0x02, 0x04, 0x04, 0x03, 0x04, 0x07, 0x05, 0x04, 0x04, 0x00, 0x01, 0x02, 0x77];
    private static readonly byte[] AcChrominanceValues = [0x00, 0x01, 0x02, 0x03, 0x11, 0x04, 0x05, 0x21, 0x31, 0x06, 0x12, 0x41, 0x51, 0x07, 0x61, 0x71, 0x13, 0x22, 0x32, 0x81, 0x08, 0x14, 0x42, 0x91, 0xA1, 0xB1, 0xC1, 0x09, 0x23, 0x33, 0x52, 0xF0, 0x15, 0x62, 0x72, 0xD1, 0x0A, 0x16, 0x24, 0x34, 0xE1, 0x25, 0xF1, 0x17, 0x18, 0x19, 0x1A, 0x26, 0x27, 0x28, 0x29, 0x2A, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49, 0x4A, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69, 0x6A, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89, 0x8A, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xC2, 0xC3, 0xC4, 0xC5, 0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA, 0xE2, 0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF8, 0xF9, 0xFA];

    private static readonly int[] _zigzag =
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21,
        28, 35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61,
        54, 47, 55, 62, 63,
    ];

    private static readonly int[] _unzigzag = InvertZigzag();

    private static readonly int[] _baseLuminance =
    [
        16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55, 14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51,
        87, 80, 62, 18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92, 49, 64, 78, 87, 103, 121, 120,
        101, 72, 92, 95, 98, 112, 100, 103, 99,
    ];

    private static readonly int[] _baseChrominance =
    [
        17, 18, 24, 47, 99, 99, 99, 99, 18, 21, 26, 66, 99, 99, 99, 99, 24, 26, 56, 99, 99, 99, 99, 99, 47, 66, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99,
    ];

    private static readonly float[] _dct = BuildDctMatrix();

    private static readonly HuffmanTable _dcLum = new(DcLuminanceBits, DcLuminanceValues);
    private static readonly HuffmanTable _acLum = new(AcLuminanceBits, AcLuminanceValues);
    private static readonly HuffmanTable _dcChr = new(DcChrominanceBits, DcChrominanceValues);
    private static readonly HuffmanTable _acChr = new(AcChrominanceBits, AcChrominanceValues);

    /// <summary>
    /// JPEG kodlar. <paramref name="pixels"/>: sıkı dizili gri (1 kanal) veya RGB (3 kanal) örnekler, satır başına
    /// <c>width * channels</c> bayt.
    /// </summary>
    public static byte[] Encode(ReadOnlySpan<byte> pixels, int width, int height, int channels, int quality,
        bool subsample420, double dpi)
    {
        if (channels is not (1 or 3))
        {
            throw new ArgumentOutOfRangeException(nameof(channels));
        }

        if (width <= 0 || height <= 0 || width > 65535 || height > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (pixels.Length < (long)width * height * channels)
        {
            throw new ArgumentException("Piksel verisi eksik.", nameof(pixels));
        }

        var color = channels == 3;
        var sub = color && subsample420;
        var qLum = ScaleTable(_baseLuminance, quality);
        var qChr = ScaleTable(_baseChrominance, quality);
        using var output = new MemoryStream(Math.Max(4096, width * height / 8));
        WriteHeaders(output, width, height, color, sub, qLum, qChr, dpi);

        var bits = new BitWriter(output);
        var mcuW = sub ? 16 : 8;
        var mcuCols = (width + mcuW - 1) / mcuW;
        var mcuRows = (height + mcuW - 1) / mcuW;
        var block = new float[64];
        var coef = new int[64];
        int dcY = 0, dcCb = 0, dcCr = 0;

        for (var my = 0; my < mcuRows; my++)
        {
            for (var mx = 0; mx < mcuCols; mx++)
            {
                var x0 = mx * mcuW;
                var y0 = my * mcuW;
                if (!color)
                {
                    FetchGray(pixels, width, height, x0, y0, block);
                    dcY = EncodeBlock(bits, block, coef, qLum, dcY, _dcLum, _acLum);
                    continue;
                }

                var blocksAcross = sub ? 2 : 1;
                for (var by = 0; by < blocksAcross; by++)
                {
                    for (var bx = 0; bx < blocksAcross; bx++)
                    {
                        FetchLuma(pixels, width, height, x0 + (bx * 8), y0 + (by * 8), block);
                        dcY = EncodeBlock(bits, block, coef, qLum, dcY, _dcLum, _acLum);
                    }
                }

                FetchChroma(pixels, width, height, x0, y0, sub ? 2 : 1, block, cr: false);
                dcCb = EncodeBlock(bits, block, coef, qChr, dcCb, _dcChr, _acChr);
                FetchChroma(pixels, width, height, x0, y0, sub ? 2 : 1, block, cr: true);
                dcCr = EncodeBlock(bits, block, coef, qChr, dcCr, _dcChr, _acChr);
            }
        }

        bits.Flush();
        output.WriteByte(0xFF);
        output.WriteByte(0xD9);
        return output.ToArray();
    }

    // ------------------------------------------------------------------------------------------ örnekler / samples

    private static void FetchGray(ReadOnlySpan<byte> px, int w, int h, int x0, int y0, float[] block)
    {
        for (var y = 0; y < 8; y++)
        {
            var row = Math.Min(y0 + y, h - 1) * w;
            for (var x = 0; x < 8; x++)
            {
                block[(y * 8) + x] = px[row + Math.Min(x0 + x, w - 1)] - 128f;
            }
        }
    }

    private static void FetchLuma(ReadOnlySpan<byte> px, int w, int h, int x0, int y0, float[] block)
    {
        for (var y = 0; y < 8; y++)
        {
            var row = Math.Min(y0 + y, h - 1) * w * 3;
            for (var x = 0; x < 8; x++)
            {
                var i = row + (Math.Min(x0 + x, w - 1) * 3);
                block[(y * 8) + x] = (0.299f * px[i]) + (0.587f * px[i + 1]) + (0.114f * px[i + 2]) - 128f;
            }
        }
    }

    private static void FetchChroma(ReadOnlySpan<byte> px, int w, int h, int x0, int y0, int factor, float[] block,
        bool cr)
    {
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                float sum = 0;
                for (var dy = 0; dy < factor; dy++)
                {
                    var row = Math.Min(y0 + (y * factor) + dy, h - 1) * w * 3;
                    for (var dx = 0; dx < factor; dx++)
                    {
                        var i = row + (Math.Min(x0 + (x * factor) + dx, w - 1) * 3);
                        float r = px[i], g = px[i + 1], b = px[i + 2];
                        sum += cr
                            ? (0.5f * r) - (0.418688f * g) - (0.081312f * b)
                            : (-0.168736f * r) - (0.331264f * g) + (0.5f * b);
                    }
                }

                block[(y * 8) + x] = sum / (factor * factor);
            }
        }
    }

    // ------------------------------------------------------------------------------------ DCT + nicemleme / DCT, quantise

    private static int[] InvertZigzag()
    {
        var inverse = new int[64];
        for (var i = 0; i < 64; i++)
        {
            inverse[_zigzag[i]] = i;
        }

        return inverse;
    }

    private static float[] BuildDctMatrix()
    {
        var m = new float[64];
        for (var u = 0; u < 8; u++)
        {
            var cu = u == 0 ? Math.Sqrt(0.125) : 0.5;
            for (var x = 0; x < 8; x++)
            {
                m[(u * 8) + x] = (float)(cu * Math.Cos((((2 * x) + 1) * u * Math.PI) / 16.0));
            }
        }

        return m;
    }

    private static int EncodeBlock(BitWriter bits, float[] block, int[] coef, int[] quant, int previousDc,
        HuffmanTable dc, HuffmanTable ac)
    {
        Span<float> tmp = stackalloc float[64];
        // satırlar / rows
        for (var y = 0; y < 8; y++)
        {
            for (var u = 0; u < 8; u++)
            {
                float s = 0;
                for (var x = 0; x < 8; x++)
                {
                    s += _dct[(u * 8) + x] * block[(y * 8) + x];
                }

                tmp[(y * 8) + u] = s;
            }
        }

        // sütunlar + nicemleme / columns + quantise (zigzag sırasına yazılır)
        for (var u = 0; u < 8; u++)
        {
            for (var v = 0; v < 8; v++)
            {
                float s = 0;
                for (var y = 0; y < 8; y++)
                {
                    s += _dct[(v * 8) + y] * tmp[(y * 8) + u];
                }

                var index = (v * 8) + u;
                coef[_unzigzag[index]] = (int)MathF.Round(s / quant[index]);
            }
        }

        var diff = coef[0] - previousDc;
        var cat = Category(diff);
        dc.Write(bits, cat);
        if (cat > 0)
        {
            bits.Write(diff < 0 ? diff - 1 : diff, cat);
        }

        var run = 0;
        for (var i = 1; i < 64; i++)
        {
            var c = coef[i];
            if (c == 0)
            {
                run++;
                continue;
            }

            while (run > 15)
            {
                ac.Write(bits, 0xF0);
                run -= 16;
            }

            var size = Category(c);
            ac.Write(bits, (run << 4) | size);
            bits.Write(c < 0 ? c - 1 : c, size);
            run = 0;
        }

        if (run > 0)
        {
            ac.Write(bits, 0x00);
        }

        return coef[0];
    }

    private static int Category(int value)
    {
        var v = Math.Abs(value);
        var n = 0;
        while (v != 0)
        {
            n++;
            v >>= 1;
        }

        return n;
    }

    private static int[] ScaleTable(int[] baseTable, int quality)
    {
        quality = Math.Clamp(quality, 1, 100);
        var scale = quality < 50 ? 5000 / quality : 200 - (quality * 2);
        var table = new int[64];
        for (var i = 0; i < 64; i++)
        {
            table[i] = Math.Clamp(((baseTable[i] * scale) + 50) / 100, 1, 255);
        }

        return table;
    }

    // ------------------------------------------------------------------------------------------- başlıklar / headers

    private static void WriteHeaders(Stream o, int width, int height, bool color, bool sub, int[] qLum, int[] qChr,
        double dpi)
    {
        o.WriteByte(0xFF);
        o.WriteByte(0xD8);

        var density = (int)Math.Clamp(Math.Round(dpi), 1, 65535);
        Marker(o, 0xE0, [0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x01, (byte)(density >> 8), (byte)density,
            (byte)(density >> 8), (byte)density, 0, 0]);

        Quant(o, 0, qLum);
        if (color)
        {
            Quant(o, 1, qChr);
        }

        var sof = new List<byte> { 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width,
            (byte)(color ? 3 : 1) };
        sof.AddRange([1, (byte)(sub ? 0x22 : 0x11), 0]);
        if (color)
        {
            sof.AddRange([2, 0x11, 1, 3, 0x11, 1]);
        }

        Marker(o, 0xC0, [.. sof]);

        Huffman(o, 0x00, DcLuminanceBits, DcLuminanceValues);
        Huffman(o, 0x10, AcLuminanceBits, AcLuminanceValues);
        if (color)
        {
            Huffman(o, 0x01, DcChrominanceBits, DcChrominanceValues);
            Huffman(o, 0x11, AcChrominanceBits, AcChrominanceValues);
        }

        var sos = new List<byte> { (byte)(color ? 3 : 1), 1, 0x00 };
        if (color)
        {
            sos.AddRange([2, 0x11, 3, 0x11]);
        }

        sos.AddRange([0, 63, 0]);
        Marker(o, 0xDA, [.. sos]);
    }

    private static void Marker(Stream o, byte marker, byte[] payload)
    {
        var length = payload.Length + 2;
        o.WriteByte(0xFF);
        o.WriteByte(marker);
        o.WriteByte((byte)(length >> 8));
        o.WriteByte((byte)length);
        o.Write(payload, 0, payload.Length);
    }

    private static void Quant(Stream o, int id, int[] table)
    {
        var payload = new byte[65];
        payload[0] = (byte)id;
        for (var i = 0; i < 64; i++)
        {
            payload[i + 1] = (byte)table[_zigzag[i]];
        }

        Marker(o, 0xDB, payload);
    }

    private static void Huffman(Stream o, byte tableClass, byte[] bits, byte[] values)
    {
        var payload = new byte[1 + 16 + values.Length];
        payload[0] = tableClass;
        Array.Copy(bits, 0, payload, 1, 16);
        Array.Copy(values, 0, payload, 17, values.Length);
        Marker(o, 0xC4, payload);
    }

    // -------------------------------------------------------------------------------------------- yardımcı / helpers

    private sealed class HuffmanTable
    {
        private readonly int[] _code = new int[256];
        private readonly int[] _size = new int[256];

        public HuffmanTable(byte[] bits, byte[] values)
        {
            var code = 0;
            var k = 0;
            for (var length = 1; length <= 16; length++)
            {
                for (var i = 0; i < bits[length - 1]; i++)
                {
                    _code[values[k]] = code++;
                    _size[values[k]] = length;
                    k++;
                }

                code <<= 1;
            }
        }

        public void Write(BitWriter writer, int symbol) => writer.Write(_code[symbol], _size[symbol]);
    }

    private sealed class BitWriter(Stream stream)
    {
        private uint _buffer;
        private int _count;

        public void Write(int value, int length)
        {
            if (length == 0)
            {
                return;
            }

            _buffer = (_buffer << length) | ((uint)value & (uint)((1 << length) - 1));
            _count += length;
            while (_count >= 8)
            {
                var b = (byte)(_buffer >> (_count - 8));
                stream.WriteByte(b);
                if (b == 0xFF)
                {
                    stream.WriteByte(0);
                }

                _count -= 8;
            }
        }

        public void Flush()
        {
            if (_count > 0)
            {
                Write(0x7F, 8 - _count);
            }
        }
    }
}
