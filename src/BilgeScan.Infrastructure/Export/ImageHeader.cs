using System.Buffers.Binary;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// JPEG/PNG/TIFF başlığından boyut ve çözünürlüğü okur; görüntü belleğe açılmadan çok büyük dosyalar reddedilebilir.
/// Reads size and resolution from JPEG/PNG headers without decoding, so oversized images can be rejected safely.
/// </summary>
public sealed record ImageHeader(string Format, int Width, int Height, double Dpi, int BitDepth)
{
    private const int MaxScanBytes = 1 << 20;

    /// <summary>İlk baytlara göre biçim: pdf, jpeg, png, tiff veya null / format by magic bytes.</summary>
    public static string? DetectFormat(string path)
    {
        Span<byte> head = stackalloc byte[12];
        using var stream = File.OpenRead(path);
        var read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        head = head[..read];
        if (head.Length == 12 && head[4..8].SequenceEqual("ftyp"u8))
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(head);
            if (length >= 16 && length <= 4096 && length <= stream.Length)
            {
                stream.Position = 0;
                var brands = new byte[(int)length];
                stream.ReadExactly(brands);
                bool heic = false, generic = false, avif = false;
                for (var pos = 8; pos + 4 <= brands.Length; pos += 4)
                {
                    if (pos == 12) continue; // minor version, not a brand
                    var brand = System.Text.Encoding.ASCII.GetString(brands, pos, 4);
                    heic |= brand is "heic" or "heix" or "heim" or "heis" or "hevc" or "hevx" or "hevm" or "hevs";
                    generic |= brand is "mif1" or "msf1";
                    avif |= brand is "avif" or "avis";
                }
                if (heic || (generic && !avif)) return "heic";
            }
        }
        return head switch
        {
            [0x25, 0x50, 0x44, 0x46, ..] => "pdf",
            [0xFF, 0xD8, 0xFF, ..] => "jpeg",
            [0x89, 0x50, 0x4E, 0x47, ..] => "png",
            [0x49, 0x49, 0x2A, 0x00, ..] or [0x4D, 0x4D, 0x00, 0x2A, ..] => "tiff",
            [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50] => "webp",
            _ => null,
        };
    }

    /// <summary>JPEG veya PNG başlığını okur; okunamazsa null / reads a JPEG or PNG header.</summary>
    public static ImageHeader? TryRead(string path)
    {
        var format = DetectFormat(path);
        var bytes = ReadHead(path);
        return format switch
        {
            "png" => ReadPng(bytes),
            "jpeg" => ReadJpeg(bytes),
            _ => null,
        };
    }

    private static byte[] ReadHead(string path)
    {
        using var stream = File.OpenRead(path);
        var buffer = new byte[(int)Math.Min(stream.Length, MaxScanBytes)];
        stream.ReadExactly(buffer);
        return buffer;
    }

    private static ImageHeader? ReadPng(byte[] b)
    {
        if (b.Length < 33)
        {
            return null;
        }

        var width = (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(16));
        var height = (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(20));
        int bitDepth = b[24];
        int colorType = b[25];
        var dpi = 0.0;
        var pos = 8;
        while (pos + 12 <= b.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(pos));
            var type = System.Text.Encoding.ASCII.GetString(b, pos + 4, 4);
            if (type == "pHYs" && pos + 17 <= b.Length && b[pos + 16] == 1)
            {
                dpi = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(pos + 8)) * 0.0254;
                break;
            }

            if (type is "IDAT" or "IEND" || length < 0)
            {
                break;
            }

            pos += 12 + length;
        }

        var channels = colorType switch { 2 => 3, 4 => 2, 6 => 4, _ => 1 };
        return new ImageHeader("png", width, height, dpi, bitDepth * channels);
    }

    private static ImageHeader? ReadJpeg(byte[] b)
    {
        var dpi = 0.0;
        var pos = 2;
        while (pos + 4 <= b.Length)
        {
            if (b[pos] != 0xFF)
            {
                pos++;
                continue;
            }

            var marker = b[pos + 1];
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))
            {
                pos += 2;
                continue;
            }

            var length = (b[pos + 2] << 8) | b[pos + 3];
            if (marker == 0xE0 && pos + 18 <= b.Length && b[pos + 4] == (byte)'J' && b[pos + 5] == (byte)'F')
            {
                var units = b[pos + 11];
                var x = (b[pos + 12] << 8) | b[pos + 13];
                dpi = units switch { 1 => x, 2 => x * 2.54, _ => 0 };
            }

            // SOF0..SOF15 (DHT C4, JPG C8, DAC CC hariç) / start of frame
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC && pos + 9 < b.Length)
            {
                var height = (b[pos + 5] << 8) | b[pos + 6];
                var width = (b[pos + 7] << 8) | b[pos + 8];
                var components = b[pos + 9];
                return new ImageHeader("jpeg", width, height, dpi, 8 * components);
            }

            pos += 2 + length;
        }

        return null;
    }

    /// <summary>
    /// Fiziksel ölçü için güvenilir DPI: yoksa veya sayfa A3'ten büyük görünüyorsa sayfa A4'e sığacak DPI seçilir
    /// (ör. 72 DPI telefon fotoğrafı). Picks a sane DPI: missing/oversized pages are fitted to A4.
    /// </summary>
    public static double SanitizeDpi(double dpi, int width, int height)
    {
        var longSide = Math.Max(width, height);
        if (dpi >= 50 && longSide / dpi <= 17.0)
        {
            return dpi;
        }

        return Math.Max(longSide / 11.69, 1);
    }
}
