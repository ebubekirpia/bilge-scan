using System.Buffers.Binary;
using System.IO.Compression;

namespace BilgeScan.Infrastructure.Export.Imaging;

/// <summary>1 bit siyah-beyaz PNG yazar (DPI bilgisiyle); 0 = siyah. / Writes a 1-bit PNG with pHYs.</summary>
internal static class PngWriter
{
    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <param name="packedRows">Satır başına (width+7)/8 bayt; bit 1 = beyaz.</param>
    public static void WriteBilevel(string path, ReadOnlySpan<byte> packedRows, int width, int height, double dpi)
    {
        var rowBytes = (width + 7) / 8;
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        file.Write(Signature);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 1; // bit derinliği
        ihdr[9] = 0; // gri
        Chunk(file, "IHDR", ihdr);

        var ppm = (int)Math.Round(dpi / 0.0254);
        var phys = new byte[9];
        BinaryPrimitives.WriteInt32BigEndian(phys, ppm);
        BinaryPrimitives.WriteInt32BigEndian(phys.AsSpan(4), ppm);
        phys[8] = 1;
        Chunk(file, "pHYs", phys);

        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            var filter = new byte[] { 0 };
            for (var y = 0; y < height; y++)
            {
                z.Write(filter);
                z.Write(packedRows.Slice(y * rowBytes, rowBytes));
            }
        }

        Chunk(file, "IDAT", raw.ToArray());
        Chunk(file, "IEND", []);
    }

    public static void WriteRgb(string path, byte[] rgb, int width, int height, double dpi, CancellationToken ct)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(Signature);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8;
        ihdr[9] = 2; // RGB
        Chunk(file, "IHDR", ihdr);
        var ppm = (int)Math.Round(dpi / 0.0254);
        var phys = new byte[9];
        BinaryPrimitives.WriteInt32BigEndian(phys, ppm);
        BinaryPrimitives.WriteInt32BigEndian(phys.AsSpan(4), ppm);
        phys[8] = 1;
        Chunk(file, "pHYs", phys);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                ct.ThrowIfCancellationRequested();
                z.WriteByte(0);
                z.Write(rgb.AsSpan(y * width * 3, width * 3));
            }
        }

        Chunk(file, "IDAT", raw.ToArray());
        Chunk(file, "IEND", []);
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(header, data.Length);
        System.Text.Encoding.ASCII.GetBytes(type, header[4..]);
        stream.Write(header);
        stream.Write(data);
        var crc = Crc(0xFFFFFFFFu, header[4..]);
        crc = Crc(crc, data) ^ 0xFFFFFFFFu;
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(tail, crc);
        stream.Write(tail);
    }

    private static readonly uint[] _table = BuildTable();

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
        {
            crc = _table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }
}
