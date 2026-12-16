using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export;
using SkiaSharp;

namespace BilgeScan.App.Services;

// Avalonia already ships the Skia 3.x decoder. Keep the NAPS2/GDI scan engine unchanged.
internal static class WebpDecoder
{
    internal static void ConvertToPng(string source, string target)
    {
        using var codec = SKCodec.Create(source);
        if (codec is null)
            throw new ImportFailedException(ImportErrorKind.Corrupt);

        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0)
            throw new ImportFailedException(ImportErrorKind.Corrupt);
        if ((long)info.Width * info.Height > Naps2DocumentImporter.MaxPixels)
            throw new ImportFailedException(ImportErrorKind.TooLarge);
        // Do not silently discard the remaining frames of an animated image.
        if (codec.FrameCount > 1)
            throw new ImportFailedException(ImportErrorKind.Unsupported);

        using var bitmap = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (bitmap.GetPixels() == IntPtr.Zero)
            throw new ImportFailedException(ImportErrorKind.TooLarge);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new ImportFailedException(ImportErrorKind.Corrupt);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        if (encoded is null || encoded.Size == 0)
            throw new ImportFailedException(ImportErrorKind.Corrupt);
        using var output = File.Create(target);
        encoded.SaveTo(output);
    }
}
