using BilgeScan.Infrastructure.Export.Imaging;

namespace BilgeScan.Export.Tests;

/// <summary>
/// Sınama için bağımsız yazılmış CCITT G4 çözücü (kodlayıcıyla aynı kod tablosu, farklı algoritma): satırları
/// 1 = beyaz, 0 = siyah paketli bayt olarak döndürür.
/// </summary>
internal static class G4Decoder
{
    private sealed class Node
    {
        public Node?[] Next { get; } = new Node?[2];

        public int Run { get; set; } = -1;
    }

    private static readonly Node _white = Build(white: true);
    private static readonly Node _black = Build(white: false);

    private static Node Build(bool white)
    {
        var root = new Node();
        foreach (var (run, code) in CcittG4Encoder.CodeTable(black: !white))
        {
            var node = root;
            foreach (var c in code)
            {
                var bit = c - '0';
                node = node.Next[bit] ??= new Node();
            }

            node.Run = run;
        }

        return root;
    }

    public static byte[][] Decode(byte[] data, int width, int height)
    {
        var pos = 0;
        int Bit() => pos >= data.Length * 8 ? 0 : (data[pos >> 3] >> (7 - (pos++ & 7))) & 1;
        int Peek(int n)
        {
            var save = pos;
            var v = 0;
            for (var i = 0; i < n; i++)
            {
                v = (v << 1) | Bit();
            }

            pos = save;
            return v;
        }

        int Run(bool black)
        {
            var total = 0;
            while (true)
            {
                var node = black ? _black : _white;
                while (node.Run < 0)
                {
                    node = node.Next[Bit()] ?? throw new InvalidDataException("G4 kodu geçersiz");
                }

                total += node.Run;
                if (node.Run < 64)
                {
                    return total;
                }
            }
        }

        var rows = new byte[height][];
        var reference = new List<int>(); // değişim konumları, çift = siyaha / change positions
        for (var y = 0; y < height; y++)
        {
            var changes = new List<int>();
            var a0 = -1;
            var black = false;
            while (a0 < width)
            {
                // b1, b2
                var b1 = width;
                var b2 = width;
                for (var i = 0; i < reference.Count; i++)
                {
                    if (reference[i] > a0 && ((i & 1) == 1) == black)
                    {
                        b1 = reference[i];
                        b2 = i + 1 < reference.Count ? reference[i + 1] : width;
                        break;
                    }
                }

                if (Peek(1) == 1)
                {
                    pos += 1;
                    Mark(b1);
                }
                else if (Peek(3) == 0b011)
                {
                    pos += 3;
                    Mark(b1 + 1);
                }
                else if (Peek(3) == 0b010)
                {
                    pos += 3;
                    Mark(b1 - 1);
                }
                else if (Peek(3) == 0b001)
                {
                    pos += 3;
                    var start = a0 < 0 ? 0 : a0;
                    var r1 = Run(black);
                    var r2 = Run(!black);
                    changes.Add(start + r1);
                    changes.Add(start + r1 + r2);
                    a0 = start + r1 + r2;
                }
                else if (Peek(4) == 0b0001)
                {
                    pos += 4;
                    a0 = b2;
                }
                else if (Peek(6) == 0b000011)
                {
                    pos += 6;
                    Mark(b1 + 2);
                }
                else if (Peek(6) == 0b000010)
                {
                    pos += 6;
                    Mark(b1 - 2);
                }
                else if (Peek(7) == 0b0000011)
                {
                    pos += 7;
                    Mark(b1 + 3);
                }
                else if (Peek(7) == 0b0000010)
                {
                    pos += 7;
                    Mark(b1 - 3);
                }
                else
                {
                    throw new InvalidDataException("G4 modu geçersiz");
                }

                void Mark(int a1)
                {
                    changes.Add(a1);
                    a0 = a1;
                    black = !black;
                }
            }

            // değişim listesinden satır (genişliğin ötesindekiler atılır) / row from the changes
            var row = new byte[(width + 7) / 8];
            var current = true; // beyaz = 1 bit
            var idx = 0;
            for (var x = 0; x < width; x++)
            {
                while (idx < changes.Count && changes[idx] <= x)
                {
                    current = !current;
                    idx++;
                }

                if (current)
                {
                    row[x >> 3] |= (byte)(0x80 >> (x & 7));
                }
            }

            rows[y] = row;
            reference = changes.Where(c => c < width).ToList();
        }

        return rows;
    }
}
