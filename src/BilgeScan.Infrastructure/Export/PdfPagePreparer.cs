using BilgeScan.Core.Documents;
using BilgeScan.Infrastructure.Export.Imaging;
using NAPS2.Images;

namespace BilgeScan.Infrastructure.Export;

/// <summary>Hazırlanan sayfa verisinin türü / kind of prepared page data.</summary>
internal enum PreparedKind
{
    /// <summary>Sayfa dosyası aynen (JPEG: DCT, PNG: IDAT) gömülür / page file embedded unchanged.</summary>
    Original,

    /// <summary>Yeniden kodlanmış JPEG (gri veya renkli) / re-encoded JPEG.</summary>
    Jpeg,

    /// <summary>Kayıpsız CCITT G4 (1 bit siyah-beyaz) / lossless CCITT G4.</summary>
    G4,

    /// <summary>İçe aktarılmış vektör/metin PDF sayfası: nesneleri aynen kopyalanır (OI-30) / vector page copied as objects.</summary>
    Vector,
}

/// <summary>
/// Akışlı yazıcıya verilen sayfa: <see cref="Page"/> ölçüleri (yeniden örneklemeden sonra) fiziksel boyutu korur.
/// A page handed to the streaming writer; <see cref="Page"/> keeps the physical size after resampling.
/// </summary>
internal sealed record PreparedPage(ExportPage Page, PreparedKind Kind, string? DataPath = null, int Components = 0);

/// <summary>
/// PDF kalite profiline göre sayfaları hazırlar (P005, D-067):
/// <list type="bullet">
/// <item>1 bit PNG → kayıpsız CCITT G4 (Flate'ten küçükse; tüm profillerde). JBIG2 kullanılmaz.</item>
/// <item>Renkli/gri JPEG ve PNG → Dengeli/Küçük profilde gerekirse küçültülür (DPI sınırı, fiziksel ölçü aynı) ve
/// yeniden JPEG'lenir (neredeyse gri sayfa tek bileşen). Sonuç büyükse özgün dosya korunur.</item>
/// <item>Yüksek kalite: JPEG ve çok bitli PNG aynen.</item>
/// </list>
/// Özgün sayfa dosyalarına dokunulmaz; çıktılar çalışma klasörüne yazılır. / Originals are never modified.
/// </summary>
internal static class PdfPagePreparer
{
    private const int GrayTolerance = 20;
    private const double MaxColoredFraction = 0.0001;

    public static async Task<IReadOnlyList<PreparedPage>> PrepareAsync(IReadOnlyList<ExportPage> pages,
        PdfProfileSpec spec, ImageContext? context, string workDirectory, IProgress<TransferProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(spec);
        Directory.CreateDirectory(workDirectory);
        var prepared = new PreparedPage[pages.Count];
        var done = 0;
        using var gate = new SemaphoreSlim(Math.Clamp(Environment.ProcessorCount / 2, 1, 4));
        var tasks = new List<Task>(pages.Count);
        try
        {
            for (var i = 0; i < pages.Count; i++)
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                var index = i;
                tasks.Add(Task.Run(() =>
                {
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        prepared[index] = PreparePage(pages[index], spec, context,
                            Path.Combine(workDirectory, $"p{index:D5}"));
                        progress?.Report(new TransferProgress(Interlocked.Increment(ref done), pages.Count));
                    }
                    finally
                    {
                        gate.Release();
                    }
                }, cancellationToken));
                if (tasks.Count > 64)
                {
                    tasks.RemoveAll(t => t.IsCompletedSuccessfully);
                }
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch
        {
            // İptal/hata: başlamış sayfa görevleri bitmeden çıkılmaz; çalışma klasörü altlarından silinmesin
            // On cancel/failure wait for started page tasks before leaving, so the work folder is not deleted under them.
            await Task.WhenAll(tasks.Select(t => t.ContinueWith(_ => { }, TaskScheduler.Default))).ConfigureAwait(false);
            throw;
        }

        return prepared;
    }

    internal static PreparedPage PreparePage(ExportPage page, PdfProfileSpec spec, ImageContext? context, string tempBase)
    {
        if (page.VectorPdfPath is not null)
        {
            // Vektör sayfanın önizleme resmi PDF'e girmez; sayfa nesneleri kopyalanır / the preview image is not exported
            return new PreparedPage(page, PreparedKind.Vector);
        }

        var format = ImageHeader.DetectFormat(page.ImagePath);
        if (format == "png")
        {
            var info = StreamingPdfWriter.ReadPngInfo(page.ImagePath);
            if (info is not null && info.BitDepth == 1 && info.ColorType is 0 or 3)
            {
                return TryG4(page, info, tempBase) ?? new PreparedPage(page, PreparedKind.Original);
            }

            if (info is not null && info.BitDepth == 8 && spec.Recompress && context is not null)
            {
                return Recompress(page, spec, context, tempBase, sourceQuality: 100, pngSource: true);
            }

            return new PreparedPage(page, PreparedKind.Original);
        }

        if (format == "jpeg" && spec.Recompress && context is not null)
        {
            var jpeg = StreamingPdfWriter.ReadJpegInfo(page.ImagePath);
            if (jpeg is null || jpeg.Components == 4)
            {
                return new PreparedPage(page, PreparedKind.Original);
            }

            var quality = JpegQualityEstimate.TryEstimate(page.ImagePath);
            return Recompress(page, spec, context, tempBase, quality ?? 100, pngSource: false);
        }

        return new PreparedPage(page, PreparedKind.Original);
    }

    private static PreparedPage? TryG4(ExportPage page, StreamingPdfWriter.PngInfo info, string tempBase)
    {
        // Siyah bit değeri: gri 1 bit → 0; paletli → daha koyu giriş / the bit value that means black
        var blackBit = 0;
        if (info.ColorType == 3)
        {
            if (info.Palette.Length < 6)
            {
                return null;
            }

            var l0 = Luma(info.Palette, 0);
            var l1 = Luma(info.Palette, 1);
            blackBit = l0 <= l1 ? 0 : 1;
        }

        using var rows = new PngRows(page.ImagePath, info);
        using var encoder = new CcittG4Encoder.Encoder(info.Width, (int)Math.Max(4096, info.IdatLength / 2));
        try
        {
            for (var y = 0; y < info.Height; y++)
            {
                encoder.AddRow(rows.ReadRow(), blackBit);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or IOException)
        {
            return null; // çözülemeyen PNG: özgün Flate yolu / undecodable: keep the original Flate path
        }

        var data = encoder.Finish();
        if (data.Length >= info.IdatLength)
        {
            return null; // G4 daha büyük (ör. noktalı yarım ton): Flate kalsın / Flate wins on halftones
        }

        var path = tempBase + ".g4";
        File.WriteAllBytes(path, data);
        return new PreparedPage(page, PreparedKind.G4, path, 1);
    }

    private static int Luma(byte[] palette, int index)
    {
        var i = index * 3;
        return ((palette[i] * 299) + (palette[i + 1] * 587) + (palette[i + 2] * 114)) / 1000;
    }

    private static PreparedPage Recompress(ExportPage page, PdfProfileSpec spec, ImageContext context, string tempBase,
        int sourceQuality, bool pngSource)
    {
        var dpi = page.Dpi;
        var scale = dpi > spec.MaxDpi ? spec.MaxDpi / dpi : 1.0;
        // Yeniden kodlama gerekmiyorsa özgün: kalite zaten hedefin altında ve küçültme yok / nothing to gain
        if (!pngSource && scale >= 0.98 && sourceQuality <= spec.JpegQuality + 3)
        {
            return new PreparedPage(page, PreparedKind.Original);
        }

        PixelBuffer pixels;
        try
        {
            using var image = context.Load(page.ImagePath);
            pixels = PixelBuffer.Read(image, GrayTolerance, MaxColoredFraction);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException
                                       or ArgumentException)
        {
            return new PreparedPage(page, PreparedKind.Original);
        }

        var newDpi = dpi;
        if (scale < 0.98)
        {
            var w = Math.Max(1, (int)Math.Round(pixels.Width * scale));
            var h = Math.Max(1, (int)Math.Round(pixels.Height * scale));
            pixels = pixels.Scale(w, h);
            newDpi = dpi * (pixels.Width + pixels.Height) / (page.PixelWidth + page.PixelHeight); // iki eksendeki yuvarlama hatasını böler
        }

        var bytes = JpegEncoder.Encode(pixels.Data, pixels.Width, pixels.Height, pixels.Channels, spec.JpegQuality,
            spec.Subsample420, newDpi);
        var original = new FileInfo(page.ImagePath).Length;
        if (bytes.Length >= original * 0.97 && scale >= 0.98)
        {
            return new PreparedPage(page, PreparedKind.Original); // kazanç yok / no gain
        }

        var path = tempBase + ".jpg";
        File.WriteAllBytes(path, bytes);
        var adjusted = page with { PixelWidth = pixels.Width, PixelHeight = pixels.Height, Dpi = newDpi };
        return new PreparedPage(adjusted, PreparedKind.Jpeg, path, pixels.Channels);
    }
}

/// <summary>JPEG dosyasının yaklaşık libjpeg kalitesi (nicemleme tablosundan) / estimates the JPEG quality.</summary>
internal static class JpegQualityEstimate
{
    private static readonly int[] _baseLuminance =
    [
        16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55, 14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51,
        87, 80, 62, 18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92, 49, 64, 78, 87, 103, 121, 120,
        101, 72, 92, 95, 98, 112, 100, 103, 99,
    ];

    public static int? TryEstimate(string path)
    {
        using var stream = File.OpenRead(path);
        var b = new byte[(int)Math.Min(stream.Length, 1 << 16)];
        stream.ReadExactly(b);
        var pos = 2;
        while (pos + 4 <= b.Length)
        {
            if (b[pos] != 0xFF)
            {
                pos++;
                continue;
            }

            var marker = b[pos + 1];
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7) or 0xFF)
            {
                pos += marker == 0xFF ? 1 : 2;
                continue;
            }

            var length = (b[pos + 2] << 8) | b[pos + 3];
            if (marker == 0xDB && pos + 4 + 65 <= b.Length && (b[pos + 4] >> 4) == 0 && (b[pos + 4] & 15) == 0)
            {
                long sum = 0;
                for (var i = 0; i < 64; i++)
                {
                    sum += b[pos + 5 + i];
                }

                long baseSum = _baseLuminance.Sum();
                var scale = sum * 100.0 / baseSum;
                var quality = scale <= 100 ? (200 - scale) / 2 : 5000 / scale;
                return (int)Math.Clamp(Math.Round(quality), 1, 100);
            }

            if (marker == 0xDA)
            {
                return null;
            }

            pos += 2 + length;
        }

        return null;
    }
}
