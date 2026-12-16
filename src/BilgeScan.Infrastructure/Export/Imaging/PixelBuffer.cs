using System.Runtime.InteropServices;
using NAPS2.Images;

namespace BilgeScan.Infrastructure.Export.Imaging;

/// <summary>
/// Sıkı dizili gri (1 kanal) veya RGB (3 kanal) piksel tamponu. / Tightly packed grey or RGB pixels.
/// </summary>
internal sealed class PixelBuffer(byte[] data, int width, int height, int channels)
{
    public byte[] Data { get; } = data;

    public int Width { get; } = width;

    public int Height { get; } = height;

    public int Channels { get; } = channels;

    /// <summary>
    /// Görüntüyü okur. <paramref name="grayTolerance"/> &gt; 0 ise renkli görüntü neredeyse gri ise (renkli piksel oranı
    /// <paramref name="maxColoredFraction"/> altında) tek kanala (parlaklık) çevrilir.
    /// </summary>
    public static PixelBuffer Read(IMemoryImage image, int grayTolerance, double maxColoredFraction)
    {
        ArgumentNullException.ThrowIfNull(image);
        var w = image.Width;
        var h = image.Height;
        using var state = image.Lock(LockMode.ReadOnly, out var bits);
        var stride = bits.stride;
        var bpp = bits.bytesPerPixel;
        var row = new byte[Math.Abs(stride)];

        if (bits.bitsPerPixel == 1)
        {
            var gray1 = new byte[w * h];
            for (var y = 0; y < h; y++)
            {
                CopyRow(bits, y, h, row);
                for (var x = 0; x < w; x++)
                {
                    var bit = (row[x >> 3] >> (7 - (x & 7))) & 1;
                    gray1[(y * w) + x] = (byte)(bit == 1 ? 255 : 0);
                }
            }

            return new PixelBuffer(gray1, w, h, 1);
        }

        if (bpp == 1)
        {
            var gray = new byte[w * h];
            for (var y = 0; y < h; y++)
            {
                CopyRow(bits, y, h, row);
                Buffer.BlockCopy(row, 0, gray, y * w, w);
            }

            return new PixelBuffer(gray, w, h, 1);
        }

        var rgb = new byte[w * h * 3];
        long colored = 0;
        for (var y = 0; y < h; y++)
        {
            CopyRow(bits, y, h, row);
            var o = y * w * 3;
            for (var x = 0; x < w; x++)
            {
                var i = x * bpp;
                var r = row[i + bits.rOff];
                var g = row[i + bits.gOff];
                var b = row[i + bits.bOff];
                rgb[o++] = r;
                rgb[o++] = g;
                rgb[o++] = b;
                if (grayTolerance > 0 && Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) > grayTolerance)
                {
                    colored++;
                }
            }
        }

        if (grayTolerance > 0 && colored <= (long)(maxColoredFraction * w * h))
        {
            var gray = new byte[w * h];
            for (var p = 0; p < gray.Length; p++)
            {
                var i = p * 3;
                gray[p] = (byte)(((rgb[i] * 299) + (rgb[i + 1] * 587) + (rgb[i + 2] * 114) + 500) / 1000);
            }

            return new PixelBuffer(gray, w, h, 1);
        }

        return new PixelBuffer(rgb, w, h, 3);
    }

    /// <summary>
    /// Alan ortalamalı küçültme (kesirli kapsama ağırlıklı kutu süzgeci); metin kenarlarını korur ve takma ad (alias)
    /// oluşturmaz. Yalnızca küçültür. / Area-averaging downscale.
    /// </summary>
    public PixelBuffer Scale(int newWidth, int newHeight)
    {
        if (newWidth >= Width && newHeight >= Height)
        {
            return this;
        }

        newWidth = Math.Clamp(newWidth, 1, Width);
        newHeight = Math.Clamp(newHeight, 1, Height);
        var ch = Channels;
        var result = new byte[newWidth * newHeight * ch];
        var acc = new float[Width * ch];
        var scaleY = (double)Height / newHeight;
        var scaleX = (double)Width / newWidth;
        for (var y = 0; y < newHeight; y++)
        {
            Array.Clear(acc);
            var top = y * scaleY;
            var bottom = Math.Min((y + 1) * scaleY, Height);
            var total = 0f;
            for (var sy = (int)top; sy < bottom && sy < Height; sy++)
            {
                var weight = (float)(Math.Min(sy + 1, bottom) - Math.Max(sy, top));
                if (weight <= 0)
                {
                    continue;
                }

                total += weight;
                var src = sy * Width * ch;
                for (var i = 0; i < acc.Length; i++)
                {
                    acc[i] += Data[src + i] * weight;
                }
            }

            for (var x = 0; x < newWidth; x++)
            {
                var left = x * scaleX;
                var right = Math.Min((x + 1) * scaleX, Width);
                for (var c = 0; c < ch; c++)
                {
                    float sum = 0;
                    float wsum = 0;
                    for (var sx = (int)left; sx < right && sx < Width; sx++)
                    {
                        var weight = (float)(Math.Min(sx + 1, right) - Math.Max(sx, left));
                        if (weight <= 0)
                        {
                            continue;
                        }

                        sum += acc[(sx * ch) + c] * weight;
                        wsum += weight;
                    }

                    result[(((y * newWidth) + x) * ch) + c] = (byte)Math.Clamp((sum / (wsum * total)) + 0.5f, 0f, 255f);
                }
            }
        }

        return new PixelBuffer(result, newWidth, newHeight, ch);
    }

    private static void CopyRow(BitwiseImageData bits, int y, int height, byte[] row)
    {
        var index = bits.invertY ? height - 1 - y : y;
        var start = bits.safePtr + (index * bits.stride);
        Marshal.Copy(start, row, 0, Math.Min(row.Length, Math.Abs(bits.stride)));
    }
}
