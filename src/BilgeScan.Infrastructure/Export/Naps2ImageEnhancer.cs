using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export.Imaging;
using BilgeScan.Infrastructure.Storage;
using NAPS2.Images;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// Sayfa iyileştirme: kaynak dosya okunur, işlenir ve oturum klasöründe YENİ bir dosyaya yazılır (kaynağa dokunulmaz).
/// Sıra: eğrilik → otomatik kırp → kenar kırpma → parlaklık/kontrast → renk kipi. Siyah-beyaz 1 bit PNG, diğerleri JPEG.
/// Enhances a page into a new session file; the source is never touched.
/// </summary>
public sealed class Naps2ImageEnhancer(ImageContext context, SessionPageStore store) : IImageEnhancer
{
    private const int JpegQuality = 92;

    public bool SupportsPageSplit => true;
    public bool SupportsBarcodeRecognition => true;

    public Task<IReadOnlyList<BarcodeValue>> RecognizeBarcodesAsync(string sourcePath, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return BarcodeRecognition.Read(Load(sourcePath), cancellationToken);
        }, cancellationToken);

    public Task<(EnhancedImage First, EnhancedImage Second)> SplitPageAsync(string sourcePath, double dpi,
        int rotation, bool vertical, double fraction, CancellationToken cancellationToken) => Task.Run(() =>
    {
        string? firstPath = null;
        string? secondPath = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pixels = Load(sourcePath);
            var regions = PageSplitGeometry.Calculate(pixels.Width, pixels.Height, rotation, vertical, fraction);
            EnhancedImage Write(PageSplitGeometry.Region region)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var crop = PixelOps.Crop(pixels, region.X, region.Y, region.Width, region.Height);
                var rgb = PrivacyPixels.AsRgb(crop);
                var path = store.WriteAutoCorrectionAtomically("png",
                    temp => PngWriter.WriteRgb(temp, rgb, crop.Width, crop.Height, dpi, cancellationToken));
                return new EnhancedImage(path, crop.Width, crop.Height, 0);
            }

            var first = Write(regions.First);
            firstPath = first.Path;
            var second = Write(regions.Second);
            secondPath = second.Path;
            cancellationToken.ThrowIfCancellationRequested();
            return (first, second);
        }
        catch
        {
            if (firstPath is not null) SessionPageStore.TryDelete(firstPath);
            if (secondPath is not null) SessionPageStore.TryDelete(secondPath);
            throw;
        }
    }, cancellationToken);

    public Task<DocumentQuad?> DetectDocumentAsync(string sourcePath, CancellationToken cancellationToken) =>
        Task.Run(() => DocumentPerspective.Detect(Load(sourcePath), cancellationToken), cancellationToken);

    public Task<EnhancedImage> EnhanceAsync(string sourcePath, double dpi, EnhanceOptions options,
        CancellationToken cancellationToken) => RunAsync(sourcePath, dpi, options, 0, autoCorrection: false, cancellationToken);

    /// <summary>P018A-R2: çökme güvenliği için ayrı, kurtarma yedek taramasında fark edilmeyen dosya adı kullanır.</summary>
    public Task<EnhancedImage> EnhanceForAutoCorrectionAsync(string sourcePath, double dpi, EnhanceOptions options,
        CancellationToken cancellationToken) => RunAsync(sourcePath, dpi, options, 0, autoCorrection: true, cancellationToken);

    public Task<EnhancedImage> PreviewAsync(string sourcePath, double dpi, EnhanceOptions options, int maxSide,
        CancellationToken cancellationToken) =>
        RunAsync(sourcePath, dpi, options, Math.Max(200, maxSide), autoCorrection: false, cancellationToken);

    private Task<EnhancedImage> RunAsync(string sourcePath, double dpi, EnhanceOptions options, int maxSide,
        bool autoCorrection, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(options);
        var o = options.Normalize();
        return Task.Run(() =>
        {
            try
            {
                var pixels = Load(sourcePath);
                if (maxSide > 0)
                {
                    pixels = PixelOps.ScaleToMax(pixels, maxSide);
                }

                if (o.Privacy is { Count: > 0 } regions)
                {
                    if (!(o with { Privacy = null }).IsNoOp || autoCorrection)
                        throw new ArgumentException("Privacy must be applied as a separate raster edit.");
                    var redacted = PrivacyPixels.Apply(pixels, regions, cancellationToken);
                    var rgb = PrivacyPixels.AsRgb(redacted);
                    var target = store.WriteAutoCorrectionAtomically("png", temp => PngWriter.WriteRgb(temp, rgb, redacted.Width, redacted.Height, dpi, cancellationToken));
                    return new EnhancedImage(target, redacted.Width, redacted.Height, 0);
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (o.Perspective is { } quad)
                {
                    pixels = DocumentPerspective.Rectify(pixels, quad, cancellationToken);
                }

                var skew = 0.0;
                if (o.Deskew)
                {
                    skew = PixelOps.EstimateSkew(pixels);
                    if (skew != 0)
                    {
                        pixels = PixelOps.Deskew(pixels, skew);
                    }
                }

                if (o.RotationDegrees != 0)
                {
                    pixels = FreeRotation.Rotate(pixels, o.RotationDegrees, cancellationToken);
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (o.AutoCrop && PixelOps.FindContentBox(pixels) is { } box)
                {
                    pixels = PixelOps.Crop(pixels, box.Left, box.Top, box.Width, box.Height);
                }

                if (o.Box is { } b)
                {
                    var w = pixels.Width;
                    var h = pixels.Height;
                    var left = (int)Math.Round(b.Left * w);
                    var top = (int)Math.Round(b.Top * h);
                    pixels = PixelOps.Crop(pixels, left, top, (int)Math.Round(b.Right * w) - left, (int)Math.Round(b.Bottom * h) - top);
                }

                pixels = PixelOps.CropPercent(pixels, o.CropPercent);
                if (o.BackgroundCleanup)
                {
                    pixels = PixelOps.CleanLightBackground(pixels, cancellationToken);
                }

                pixels = PixelOps.Tone(pixels, o.Brightness, o.Contrast);
                cancellationToken.ThrowIfCancellationRequested();

                string path;
                if (o.Mode == EnhanceColorMode.BlackWhite)
                {
                    var packed = PixelOps.BlackWhite(pixels);
                    Action<string> writePng = temp => PngWriter.WriteBilevel(temp, packed, pixels.Width, pixels.Height, dpi);
                    path = autoCorrection || o.BackgroundCleanup || o.Perspective is not null ? store.WriteAutoCorrectionAtomically("png", writePng) : store.WriteAtomically("png", writePng);
                }
                else if (o.RotationDegrees != 0)
                {
                    if (o.Mode == EnhanceColorMode.Grayscale) pixels = PixelOps.ToGray(pixels);
                    var rgb = PrivacyPixels.AsRgb(pixels);
                    path = store.WriteAutoCorrectionAtomically("png",
                        temp => PngWriter.WriteRgb(temp, rgb, pixels.Width, pixels.Height, dpi, cancellationToken));
                }
                else
                {
                    if (o.Mode == EnhanceColorMode.Grayscale)
                    {
                        pixels = PixelOps.ToGray(pixels);
                    }

                    var final = pixels;
                    var bytes = JpegEncoder.Encode(final.Data, final.Width, final.Height, final.Channels, JpegQuality,
                        subsample420: false, dpi);
                    Action<string> writeJpg = temp => File.WriteAllBytes(temp, bytes);
                    path = autoCorrection || o.BackgroundCleanup || o.Perspective is not null ? store.WriteAutoCorrectionAtomically("jpg", writeJpg) : store.WriteAtomically("jpg", writeJpg);
                }

                return new EnhancedImage(path, pixels.Width, pixels.Height, skew);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                           or NotSupportedException or ArgumentException)
            {
                throw new EnhanceFailedException("Görüntü iyileştirilemedi.", ex);
            }
        }, cancellationToken);
    }

    public Task<bool> IsBlankAsync(string sourcePath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        return Task.Run(() =>
        {
            try
            {
                return PixelOps.IsBlank(Load(sourcePath));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                           or NotSupportedException or ArgumentException)
            {
                throw new EnhanceFailedException("Görüntü okunamadı.", ex);
            }
        }, cancellationToken);
    }

    /// <summary>P018A-R1: otomatik aday işaretleme için ayrı, tutucu yol (bkz. <see cref="PixelOps.IsBlankCandidate"/>).</summary>
    public Task<bool> IsBlankCandidateAsync(string sourcePath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        return Task.Run(() =>
        {
            try
            {
                return PixelOps.IsBlankCandidate(Load(sourcePath), cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                           or NotSupportedException or ArgumentException)
            {
                throw new EnhanceFailedException("Görüntü okunamadı.", ex);
            }
        }, cancellationToken);
    }

    private PixelBuffer Load(string path)
    {
        using var image = context.Load(path);
        return PixelBuffer.Read(image, 0, 0);
    }
}
