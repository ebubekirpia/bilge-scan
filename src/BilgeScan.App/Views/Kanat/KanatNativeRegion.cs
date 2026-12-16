using System.Runtime.InteropServices;
using SkiaSharp;

namespace BilgeScan.App.Views.Kanat;

// A Win32 region limits the actual window, not just Avalonia's visual hit test.
// Keep all nonzero alpha pixels; no rectangular transparent input surface.
// The OS owns the HRGN after successful SetWindowRgn.
internal static class KanatNativeRegion
{
    internal static bool Apply(IntPtr hwnd, SKBitmap mask, int width, int height)
    {
        if (!OperatingSystem.IsWindows() || hwnd == IntPtr.Zero || width <= 0 || height <= 0) return false;
        var region = CreateRectRgn(0, 0, 0, 0);
        if (region == IntPtr.Zero) return false;
        try
        {
            var scale = Math.Min(width / (double)mask.Width, height / (double)mask.Height);
            var left = (width - mask.Width * scale) / 2;
            var top = (height - mask.Height * scale) / 2;
            // Cache the source pixels once. Each scanline contributes contiguous opaque spans.
            var pixels = mask.Pixels;
            for (var y = 0; y < height; y++)
            {
                var sy = (int)Math.Floor((y + .5 - top) / scale);
                if (sy < 0 || sy >= mask.Height) continue;
                var start = -1;
                for (var x = 0; x <= width; x++)
                {
                    var sx = (int)Math.Floor((x + .5 - left) / scale);
                    var visible = x < width && sx >= 0 && sx < mask.Width && pixels[sy * mask.Width + sx].Alpha != 0;
                    if (visible && start < 0) start = x;
                    if (!visible && start >= 0)
                    {
                        var span = CreateRectRgn(start, y, x, y + 1);
                        if (span == IntPtr.Zero) return false;
                        try { if (CombineRgn(region, region, span, 2) == 0) return false; }
                        finally { _ = DeleteObject(span); }
                        start = -1;
                    }
                }
            }
            if (SetWindowRgn(hwnd, region, true) == 0) return false;
            region = IntPtr.Zero;
            return true;
        }
        finally { if (region != IntPtr.Zero) _ = DeleteObject(region); }
    }

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int CombineRgn(IntPtr dest, IntPtr first, IntPtr second, int mode);
    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr handle);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
}