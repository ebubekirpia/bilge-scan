namespace BilgeScan.Infrastructure.Export.Imaging;

/// <summary>Clockwise rotation with expanded bounds; no intentional clipping of the source.</summary>
internal static class FreeRotation
{
    internal static PixelBuffer Rotate(PixelBuffer source, double degrees, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!double.IsFinite(degrees) || Math.Abs(degrees) > 45)
            throw new ArgumentOutOfRangeException(nameof(degrees));
        if (Math.Abs(degrees) < .05) return source;

        var radians = degrees * Math.PI / 180;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        var sw = source.Width;
        var sh = source.Height;
        var w = (int)Math.Ceiling(sw * Math.Abs(cos) + sh * Math.Abs(sin));
        var h = (int)Math.Ceiling(sw * Math.Abs(sin) + sh * Math.Abs(cos));
        if ((long)w * h > Naps2DocumentImporter.MaxPixels)
            throw new ArgumentException("Rotated image is too large.");

        var ch = source.Channels;
        var output = new byte[checked(w * h * ch)];
        var sx0 = (sw - 1) / 2.0;
        var sy0 = (sh - 1) / 2.0;
        var dx0 = (w - 1) / 2.0;
        var dy0 = (h - 1) / 2.0;
        int At(int x, int y, int c) =>
            (uint)x < (uint)sw && (uint)y < (uint)sh ? source.Data[(y * sw + x) * ch + c] : 255;

        Parallel.For(0, h, new ParallelOptions { CancellationToken = token }, y =>
        {
            for (var x = 0; x < w; x++)
            {
                var dx = x - dx0;
                var dy = y - dy0;
                var sx = dx * cos + dy * sin + sx0;
                var sy = -dx * sin + dy * cos + sy0;
                var ix = (int)Math.Floor(sx);
                var iy = (int)Math.Floor(sy);
                var fx = sx - ix;
                var fy = sy - iy;
                for (var c = 0; c < ch; c++)
                {
                    var top = At(ix, iy, c) * (1 - fx) + At(ix + 1, iy, c) * fx;
                    var bottom = At(ix, iy + 1, c) * (1 - fx) + At(ix + 1, iy + 1, c) * fx;
                    output[(y * w + x) * ch + c] = (byte)Math.Clamp(Math.Round(top * (1 - fy) + bottom * fy), 0, 255);
                }
            }
        });
        return new PixelBuffer(output, w, h, ch);
    }
}
