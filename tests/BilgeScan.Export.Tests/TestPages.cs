using BilgeScan.Infrastructure.Naps2;
using NAPS2.Images;
using NAPS2.Images.Skia;

namespace BilgeScan.Export.Tests;

/// <summary>
/// Test sayfaları üretir (gerçek belge içeriği yok). Görüntü bağlamı: Windows'ta GDI (uygulamayla aynı), aksi halde Skia.
/// Synthetic test pages; GDI on Windows (same as the app), Skia elsewhere.
/// </summary>
internal static class TestPages
{
    private static readonly Lazy<ImageContext> _context = new(() =>
        ImageContextFactory.CreateForCurrentPlatform() ?? new SkiaImageContext());

    public static ImageContext Context => _context.Value;

    /// <summary>TIFF yazıcısı var mı (Windows GDI: evet; testteki Skia: hayır) / is a TIFF writer available?</summary>
    public static bool SupportsTiff
    {
        get
        {
            try
            {
                return Context.TiffWriter is not null;
            }
            catch (NotSupportedException)
            {
                return false;
            }
        }
    }

    public static string NewDir(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-export-tests", name + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Renkli, gürültülü (gerçekçi boyutta) JPEG / colour JPEG with noise (realistic size).</summary>
    public static string ColorJpeg(string dir, string name, int width, int height, float dpi, int seed = 1)
    {
        var path = Path.Combine(dir, name);
        using var image = Context.Create(width, height, ImagePixelFormat.RGB24);
        Fill(image, seed, bw: false);
        image.SetResolution(dpi, dpi);
        image.Save(path, ImageFileFormat.Jpeg, new ImageSaveOptions { Quality = 92 });
        return path;
    }

    /// <summary>
    /// Gerçek 1 bit siyah-beyaz PNG (metin benzeri satırlar); kodlayıcıdan bağımsız olsun diye elle yazılır.
    /// A true 1-bit PNG with text-like rows, written by hand so it does not depend on the codec.
    /// </summary>
    public static string BwPng(string dir, string name, int width, int height, float dpi, bool palette = false)
    {
        var path = Path.Combine(dir, name);
        var rowBytes = (width + 7) / 8;
        var random = new Random(7);
        var raw = new byte[(rowBytes + 1) * height];
        for (var y = 0; y < height; y++)
        {
            var offset = y * (rowBytes + 1);
            raw[offset] = 0; // filtre yok / no filter
            for (var x = 0; x < rowBytes; x++)
            {
                var ink = (y / 12) % 3 == 0 && (x / 6) % 5 != 0;
                raw[offset + 1 + x] = ink ? (byte)random.Next(0, 256) : (byte)0xFF;
            }
        }

        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 1; // bit derinliği / bit depth
        ihdr[9] = palette ? (byte)3 : (byte)0; // GDI 1 bit PNG'yi paletli yazar / GDI writes 1-bit as palette
        Chunk(file, "IHDR", ihdr);
        if (palette)
        {
            Chunk(file, "PLTE", [0, 0, 0, 0xFF, 0xFF, 0xFF]);
        }

        var phys = new byte[9];
        var ppm = (int)Math.Round(dpi / 0.0254);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(phys, ppm);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(phys.AsSpan(4), ppm);
        phys[8] = 1;
        Chunk(file, "pHYs", phys);
        using (var compressed = new MemoryStream())
        {
            using (var z = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
            {
                z.Write(raw);
            }

            Chunk(file, "IDAT", compressed.ToArray());
        }

        Chunk(file, "IEND", []);
        return path;
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        var header = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, data.Length);
        System.Text.Encoding.ASCII.GetBytes(type, header.AsSpan(4));
        stream.Write(header);
        stream.Write(data);
        var crc = Crc32(header.AsSpan(4).ToArray().Concat(data).ToArray());
        var crcBytes = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    /// <summary>Renkli JPEG olarak saklanmış ama içeriği gri sayfa / grey content stored as an RGB JPEG.</summary>
    public static string GrayLookingJpeg(string dir, string name, int width, int height, float dpi)
    {
        var path = Path.Combine(dir, name);
        using var image = Context.Create(width, height, ImagePixelFormat.RGB24);
        Fill(image, 5, bw: false, gray: true);
        image.SetResolution(dpi, dpi);
        image.Save(path, ImageFileFormat.Jpeg, new ImageSaveOptions { Quality = 92 });
        return path;
    }

    /// <summary>
    /// Metin benzeri 1 bit PNG: satırlar halinde harf benzeri 5x7 desenler (rastgele ama sabit tohumlu), her piksel
    /// <paramref name="scale"/> kat büyütülür. Gerçek belge içeriği değildir.
    /// </summary>
    public static string BwTextPng(string dir, string name, int width, int height, float dpi, int scale = 3, int seed = 11)
    {
        var path = Path.Combine(dir, name);
        var rowBytes = (width + 7) / 8;
        var random = new Random(seed);
        var pixels = new bool[height, width];
        var glyph = new bool[5, 7];
        var lineHeight = 7 * scale;
        for (var top = 4 * scale; top + lineHeight < height - (4 * scale); top += lineHeight + (5 * scale))
        {
            var x = 6 * scale;
            while (x + (5 * scale) < width - (6 * scale))
            {
                if (random.Next(6) == 0)
                {
                    x += 4 * scale; // kelime boşluğu / word gap
                    continue;
                }

                // Harf benzeri: rastgele çubuklar (dikey/yatay) / letter-like random strokes
                Array.Clear(glyph);
                for (var stroke = random.Next(2, 5); stroke > 0; stroke--)
                {
                    switch (random.Next(5))
                    {
                        case 0: for (var gy = 0; gy < 7; gy++) { glyph[0, gy] = true; } break;
                        case 1: for (var gy = 0; gy < 7; gy++) { glyph[4, gy] = true; } break;
                        case 2: for (var gx = 0; gx < 5; gx++) { glyph[gx, 0] = true; } break;
                        case 3: for (var gx = 0; gx < 5; gx++) { glyph[gx, 3] = true; } break;
                        default: for (var gx = 0; gx < 5; gx++) { glyph[gx, 6] = true; } break;
                    }
                }

                for (var gx = 0; gx < 5; gx++)
                {
                    for (var gy = 0; gy < 7; gy++)
                    {
                        if (!glyph[gx, gy])
                        {
                            continue;
                        }

                        for (var sy = 0; sy < scale; sy++)
                        {
                            for (var sx = 0; sx < scale; sx++)
                            {
                                pixels[top + (gy * scale) + sy, x + (gx * scale) + sx] = true;
                            }
                        }
                    }
                }

                x += 6 * scale;
            }
        }

        // Kenar gürültüsü: tarayıcı kenarları piksel piksel aynı çıkarmaz / edge noise like a real scan
        var noisy = new bool[height, width];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var v = pixels[y, x];
                var edge = (x > 0 && pixels[y, x - 1] != v) || (x < width - 1 && pixels[y, x + 1] != v) ||
                           (y > 0 && pixels[y - 1, x] != v) || (y < height - 1 && pixels[y + 1, x] != v);
                noisy[y, x] = edge && random.Next(100) < 6 ? !v : v;
            }
        }

        WriteBwPng(path, width, height, dpi, rowBytes, (y, x) => noisy[y, x]);
        return path;
    }

    /// <summary>1 bit PNG'yi (siyah = 0 bit) yazar / writes a 1-bit grey PNG where black is the 0 bit.</summary>
    private static void WriteBwPng(string path, int width, int height, float dpi, int rowBytes, Func<int, int, bool> isBlack)
    {
        var raw = new byte[(rowBytes + 1) * height];
        for (var y = 0; y < height; y++)
        {
            var offset = y * (rowBytes + 1);
            for (var x = 0; x < width; x++)
            {
                if (!isBlack(y, x))
                {
                    raw[offset + 1 + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                }
            }

            for (var x = width; x < rowBytes * 8; x++)
            {
                raw[offset + 1 + (x >> 3)] |= (byte)(0x80 >> (x & 7));
            }
        }

        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 1;
        ihdr[9] = 0;
        Chunk(file, "IHDR", ihdr);
        var phys = new byte[9];
        var ppm = (int)Math.Round(dpi / 0.0254);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(phys, ppm);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(phys.AsSpan(4), ppm);
        phys[8] = 1;
        Chunk(file, "pHYs", phys);
        using (var compressed = new MemoryStream())
        {
            using (var z = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            {
                z.Write(raw);
            }

            Chunk(file, "IDAT", compressed.ToArray());
        }

        Chunk(file, "IEND", []);
    }

    /// <summary>Gri tonlamalı PNG / grayscale PNG.</summary>
    public static string GrayPng(string dir, string name, int width, int height, float dpi)
    {
        var path = Path.Combine(dir, name);
        using var image = Context.Create(width, height, ImagePixelFormat.RGB24);
        Fill(image, 3, bw: false, gray: true);
        image.SetResolution(dpi, dpi);
        image.Save(path, ImageFileFormat.Png, new ImageSaveOptions { PixelFormatHint = ImagePixelFormat.Gray8 });
        return path;
    }

    private static unsafe void Fill(IMemoryImage image, int seed, bool bw = false, bool gray = false)
    {
        using var state = image.Lock(LockMode.WriteOnly, out var data);
        var random = new Random(seed);
        for (var y = 0; y < data.h; y++)
        {
            var row = data.ptr + (y * data.stride);
            if (bw)
            {
                var bytes = (data.w + 7) / 8;
                for (var x = 0; x < bytes; x++)
                {
                    // Satır grupları "metin" gibi / text-like rows
                    var ink = (y / 12) % 3 == 0 && (x / 6) % 5 != 0;
                    row[x] = ink ? (byte)random.Next(0, 256) : (byte)0xFF;
                }

                continue;
            }

            var bpp = data.bitsPerPixel / 8;
            for (var x = 0; x < data.w; x++)
            {
                // Taranmış belgeye benzer: açık zemin, metin satırları, hafif gürültü (≈2 MB JPEG A4@300)
                // Scan-like: light paper, text rows, mild noise
                var text = (y / 18) % 3 == 0 && ((x / 9) + seed) % 7 != 0;
                var v = (byte)(text ? 40 + random.Next(0, 60) : 235 + random.Next(0, 12) - ((x + y + seed) % 9));
                for (var c = 0; c < bpp; c++)
                {
                    row[(x * bpp) + c] = gray ? v : (byte)(v ^ (c * 85));
                }
            }
        }
    }
}
