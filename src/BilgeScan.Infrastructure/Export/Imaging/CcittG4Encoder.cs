namespace BilgeScan.Infrastructure.Export.Imaging;

/// <summary>
/// CCITT Group 4 (T.6) kayıpsız kodlayıcı (P005). 1 bit siyah-beyaz sayfa için PDF /CCITTFaxDecode (/K -1).
/// Lossless CCITT G4 encoder for 1-bit pages (PDF /CCITTFaxDecode with /K -1).
/// </summary>
internal static class CcittG4Encoder
{
    private static readonly (int Run, string Code)[] _whiteCodes =
    [
        (0, "00110101"),
        (1, "000111"),
        (2, "0111"),
        (3, "1000"),
        (4, "1011"),
        (5, "1100"),
        (6, "1110"),
        (7, "1111"),
        (8, "10011"),
        (9, "10100"),
        (10, "00111"),
        (11, "01000"),
        (12, "001000"),
        (13, "000011"),
        (14, "110100"),
        (15, "110101"),
        (16, "101010"),
        (17, "101011"),
        (18, "0100111"),
        (19, "0001100"),
        (20, "0001000"),
        (21, "0010111"),
        (22, "0000011"),
        (23, "0000100"),
        (24, "0101000"),
        (25, "0101011"),
        (26, "0010011"),
        (27, "0100100"),
        (28, "0011000"),
        (29, "00000010"),
        (30, "00000011"),
        (31, "00011010"),
        (32, "00011011"),
        (33, "00010010"),
        (34, "00010011"),
        (35, "00010100"),
        (36, "00010101"),
        (37, "00010110"),
        (38, "00010111"),
        (39, "00101000"),
        (40, "00101001"),
        (41, "00101010"),
        (42, "00101011"),
        (43, "00101100"),
        (44, "00101101"),
        (45, "00000100"),
        (46, "00000101"),
        (47, "00001010"),
        (48, "00001011"),
        (49, "01010010"),
        (50, "01010011"),
        (51, "01010100"),
        (52, "01010101"),
        (53, "00100100"),
        (54, "00100101"),
        (55, "01011000"),
        (56, "01011001"),
        (57, "01011010"),
        (58, "01011011"),
        (59, "01001010"),
        (60, "01001011"),
        (61, "00110010"),
        (62, "00110011"),
        (63, "00110100"),
        (64, "11011"),
        (128, "10010"),
        (192, "010111"),
        (256, "0110111"),
        (320, "00110110"),
        (384, "00110111"),
        (448, "01100100"),
        (512, "01100101"),
        (576, "01101000"),
        (640, "01100111"),
        (704, "011001100"),
        (768, "011001101"),
        (832, "011010010"),
        (896, "011010011"),
        (960, "011010100"),
        (1024, "011010101"),
        (1088, "011010110"),
        (1152, "011010111"),
        (1216, "011011000"),
        (1280, "011011001"),
        (1344, "011011010"),
        (1408, "011011011"),
        (1472, "010011000"),
        (1536, "010011001"),
        (1600, "010011010"),
        (1664, "011000"),
        (1728, "010011011"),
        (1792, "00000001000"),
        (1856, "00000001100"),
        (1920, "00000001101"),
        (1984, "000000010010"),
        (2048, "000000010011"),
        (2112, "000000010100"),
        (2176, "000000010101"),
        (2240, "000000010110"),
        (2304, "000000010111"),
        (2368, "000000011100"),
        (2432, "000000011101"),
        (2496, "000000011110"),
        (2560, "000000011111")
    ];

    private static readonly (int Run, string Code)[] _blackCodes =
    [
        (0, "0000110111"),
        (1, "010"),
        (2, "11"),
        (3, "10"),
        (4, "011"),
        (5, "0011"),
        (6, "0010"),
        (7, "00011"),
        (8, "000101"),
        (9, "000100"),
        (10, "0000100"),
        (11, "0000101"),
        (12, "0000111"),
        (13, "00000100"),
        (14, "00000111"),
        (15, "000011000"),
        (16, "0000010111"),
        (17, "0000011000"),
        (18, "0000001000"),
        (19, "00001100111"),
        (20, "00001101000"),
        (21, "00001101100"),
        (22, "00000110111"),
        (23, "00000101000"),
        (24, "00000010111"),
        (25, "00000011000"),
        (26, "000011001010"),
        (27, "000011001011"),
        (28, "000011001100"),
        (29, "000011001101"),
        (30, "000001101000"),
        (31, "000001101001"),
        (32, "000001101010"),
        (33, "000001101011"),
        (34, "000011010010"),
        (35, "000011010011"),
        (36, "000011010100"),
        (37, "000011010101"),
        (38, "000011010110"),
        (39, "000011010111"),
        (40, "000001101100"),
        (41, "000001101101"),
        (42, "000011011010"),
        (43, "000011011011"),
        (44, "000001010100"),
        (45, "000001010101"),
        (46, "000001010110"),
        (47, "000001010111"),
        (48, "000001100100"),
        (49, "000001100101"),
        (50, "000001010010"),
        (51, "000001010011"),
        (52, "000000100100"),
        (53, "000000110111"),
        (54, "000000111000"),
        (55, "000000100111"),
        (56, "000000101000"),
        (57, "000001011000"),
        (58, "000001011001"),
        (59, "000000101011"),
        (60, "000000101100"),
        (61, "000001011010"),
        (62, "000001100110"),
        (63, "000001100111"),
        (64, "0000001111"),
        (128, "000011001000"),
        (192, "000011001001"),
        (256, "000001011011"),
        (320, "000000110011"),
        (384, "000000110100"),
        (448, "000000110101"),
        (512, "0000001101100"),
        (576, "0000001101101"),
        (640, "0000001001010"),
        (704, "0000001001011"),
        (768, "0000001001100"),
        (832, "0000001001101"),
        (896, "0000001110010"),
        (960, "0000001110011"),
        (1024, "0000001110100"),
        (1088, "0000001110101"),
        (1152, "0000001110110"),
        (1216, "0000001110111"),
        (1280, "0000001010010"),
        (1344, "0000001010011"),
        (1408, "0000001010100"),
        (1472, "0000001010101"),
        (1536, "0000001011010"),
        (1600, "0000001011011"),
        (1664, "0000001100100"),
        (1728, "0000001100101"),
        (1792, "00000001000"),
        (1856, "00000001100"),
        (1920, "00000001101"),
        (1984, "000000010010"),
        (2048, "000000010011"),
        (2112, "000000010100"),
        (2176, "000000010101"),
        (2240, "000000010110"),
        (2304, "000000010111"),
        (2368, "000000011100"),
        (2432, "000000011101"),
        (2496, "000000011110"),
        (2560, "000000011111")
    ];

    private static readonly (int Bits, int Length)[] _white = BuildTable(_whiteCodes);
    private static readonly (int Bits, int Length)[] _black = BuildTable(_blackCodes);

    /// <summary>Kodlanan görüntü akışı satır satır beslenir / rows are fed one at a time.</summary>
    public sealed class Encoder : IDisposable
    {
        private readonly int _width;
        private readonly MemoryStream _output;
        private readonly Bits _bits;
        private int[] _reference;
        private int[] _current;
        private int _referenceCount;

        public Encoder(int width, int estimatedBytes = 4096)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);

            _width = width;
            _output = new MemoryStream(Math.Max(1024, estimatedBytes));
            _bits = new Bits(_output);
            _reference = new int[width + 4];
            _current = new int[width + 4];
            _referenceCount = 0; // tamamen beyaz referans satırı / all-white reference
            FillSentinels(_reference, _referenceCount);
        }

        /// <summary>
        /// Bir satırı ekler. <paramref name="packedRow"/>: MSB önce 1 bit/piksel; <paramref name="blackBitValue"/>
        /// hangi bit değerinin siyah olduğunu söyler (PNG gri 1 bit için 0).
        /// </summary>
        public void AddRow(ReadOnlySpan<byte> packedRow, int blackBitValue)
        {
            var count = FindChanges(packedRow, _width, blackBitValue, _current);
            FillSentinels(_current, count);
            EncodeLine(count);
            (_reference, _current) = (_current, _reference);
            _referenceCount = count;
        }

        public void Dispose() => _output.Dispose();

        public byte[] Finish()
        {
            _bits.Write(0b000000000001, 12);
            _bits.Write(0b000000000001, 12);
            _bits.Flush();
            return _output.ToArray();
        }

        private void EncodeLine(int curCount)
        {
            var cur = _current;
            var refl = _reference;
            var width = _width;
            var a0 = -1;
            var black = false;
            var ci = 0;
            var ri = 0;
            while (a0 < width)
            {
                var a1 = cur[ci];
                // b1: a0'ın sağındaki, a0 rengine zıt geçiş / first transition right of a0 of the opposite colour
                while (ri > 0 && refl[ri - 1] > a0)
                {
                    ri--;
                }

                while (refl[ri] < width && (refl[ri] <= a0 || ((ri & 1) == 1) != black))
                {
                    ri++;
                }

                var b1 = refl[ri];
                var b2 = refl[ri + 1];
                if (b2 < a1)
                {
                    _bits.Write(0b0001, 4); // geçiş / pass
                    a0 = b2;
                    continue;
                }

                var d = a1 - b1;
                if (d is >= -3 and <= 3)
                {
                    switch (d)
                    {
                        case 0: _bits.Write(0b1, 1); break;
                        case 1: _bits.Write(0b011, 3); break;
                        case 2: _bits.Write(0b000011, 6); break;
                        case 3: _bits.Write(0b0000011, 7); break;
                        case -1: _bits.Write(0b010, 3); break;
                        case -2: _bits.Write(0b000010, 6); break;
                        default: _bits.Write(0b0000010, 7); break;
                    }

                    a0 = a1;
                    black = !black;
                    ci++;
                    continue;
                }

                var a2 = cur[ci + 1];
                _bits.Write(0b001, 3); // yatay / horizontal
                var start = a0 < 0 ? 0 : a0;
                WriteRun(a1 - start, black);
                WriteRun(a2 - a1, !black);
                a0 = a2;
                ci += 2;
            }
        }

        private void WriteRun(int run, bool black)
        {
            var table = black ? _black : _white;
            while (run >= 2560)
            {
                WriteCode(_white[LongIndex(2560)]);
                run -= 2560;
            }

            if (run >= 64)
            {
                var makeup = run / 64 * 64;
                var entry = makeup >= 1792 ? _white[LongIndex(makeup)] : table[MakeupIndex(makeup)];
                WriteCode(entry);
                run -= makeup;
            }

            WriteCode(table[run]);
        }

        private void WriteCode((int Bits, int Length) code) => _bits.Write(code.Bits, code.Length);
    }

    /// <summary>Kod tabloları (sınama çözücüsü için) / code tables (for the test decoder).</summary>
    internal static IReadOnlyList<(int Run, string Code)> CodeTable(bool black) => black ? _blackCodes : _whiteCodes;

    // Tablo dizini: 0..63 sonlandırıcı, 64..1728 (27) ve 1792..2560 (13) / table index layout
    private static int MakeupIndex(int makeup) => 64 + (makeup / 64) - 1;

    private static int LongIndex(int makeup) => 64 + 27 + ((makeup - 1792) / 64);

    private static (int Bits, int Length)[] BuildTable((int Run, string Code)[] codes)
    {
        var table = new (int Bits, int Length)[104];
        foreach (var (run, code) in codes)
        {
            var index = run < 64 ? run : run < 1792 ? MakeupIndex(run) : LongIndex(run);
            table[index] = (Convert.ToInt32(code, 2), code.Length);
        }

        return table;
    }

    /// <summary>
    /// Satırdaki renk değişim konumlarını yazar: çift indeks beyaz→siyah, tek indeks siyah→beyaz. Döndürülen sayı
    /// değişim adedidir.
    /// </summary>
    internal static int FindChanges(ReadOnlySpan<byte> row, int width, int blackBitValue, int[] changes)
    {
        var count = 0;
        var black = false;
        var x = 0;
        while (x < width)
        {
            // aynı renkte bayt atlama / skip whole bytes of the current colour
            if ((x & 7) == 0 && x + 8 <= width)
            {
                var b = row[x >> 3];
                var skipValue = (black ? blackBitValue : 1 - blackBitValue) == 1 ? (byte)0xFF : (byte)0x00;
                if (b == skipValue)
                {
                    x += 8;
                    continue;
                }
            }

            var bit = (row[x >> 3] >> (7 - (x & 7))) & 1;
            var isBlack = bit == blackBitValue;
            if (isBlack != black)
            {
                changes[count++] = x;
                black = isBlack;
            }

            x++;
        }

        return count;
    }

    private static void FillSentinels(int[] changes, int count)
    {
        // genişlik değerleri: çözümleyici sınır aşmasın / width sentinels keep lookups in range
        var width = changes.Length - 4;
        for (var i = count; i < changes.Length; i++)
        {
            changes[i] = width;
        }
    }

    private sealed class Bits(Stream stream)
    {
        private uint _buffer;
        private int _count;

        public void Write(int value, int length)
        {
            _buffer = (_buffer << length) | ((uint)value & (uint)((1L << length) - 1));
            _count += length;
            while (_count >= 8)
            {
                stream.WriteByte((byte)(_buffer >> (_count - 8)));
                _count -= 8;
            }
        }

        public void Flush()
        {
            if (_count > 0)
            {
                Write(0, 8 - _count);
            }
        }
    }
}
