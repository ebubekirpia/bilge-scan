using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// PDF sayfa geometrisi (MediaBox, CropBox, /Rotate). İçe aktarılan metin/vektör sayfa kaynak PDF'ten ayrı bir tek
/// sayfalık PDF olarak, geometrisi aynen korunarak çıkarılır; dışa aktarmada çıktı sayfası bu geometriye ve kullanıcı
/// döndürmesine göre düzeltilir. Böylece bir ara kütüphanenin sayfa ölçüsü yorumu (ör. yatay MediaBox + /Rotate 90 =
/// çift döndürme, Windows'ta gerçek cihaz testinde bulundu) görünen yönü değiştiremez.
/// Page geometry helpers so a re-imported rotated page never ends up rotated twice.
/// </summary>
internal static class PdfPageGeometry
{
    internal sealed record Geometry(double X1, double Y1, double X2, double Y2, double? CX1, double? CY1, double? CX2,
        double? CY2, int Rotate)
    {
        public bool IsLandscapeBox => Math.Abs(X2 - X1) > Math.Abs(Y2 - Y1);
    }

    /// <summary>Kaynak PDF'in bir sayfasını geometrisiyle tek sayfalık PDF'e çıkarır; olmazsa false.</summary>
    public static bool TryExtractPage(string sourcePdf, int pageIndex, string targetPdf)
    {
        try
        {
            using var input = PdfReader.Open(sourcePdf, PdfDocumentOpenMode.Import);
            if (pageIndex < 0 || pageIndex >= input.PageCount)
            {
                return false;
            }

            var source = input.Pages[pageIndex];
            var geometry = Read(source);
            using var output = new PdfDocument();
            var page = output.AddPage(source);
            Apply(page, geometry, 0);
            PdfAnnotationCopier.Copy(source, page);
            output.Save(targetPdf);
            return true;
        }
        catch (Exception ex) when (ex is PdfReaderException or InvalidOperationException or IOException
                                       or NotSupportedException or ArgumentException or NullReferenceException)
        {
            // Şifreli veya PdfSharp'ın okuyamadığı dosya: NAPS2'nin çıkardığı sayfa kullanılır / fall back
            return false;
        }
    }

    public static Geometry? TryReadFirstPage(string pdf)
    {
        try
        {
            using var doc = PdfReader.Open(pdf, PdfDocumentOpenMode.Import);
            return doc.PageCount > 0 ? Read(doc.Pages[0]) : null;
        }
        catch (Exception ex) when (ex is PdfReaderException or InvalidOperationException or IOException
                                       or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    // Ham sözlük girdileri kullanılır: PdfSharp'ın MediaBox/Rotate/Orientation özellikleri /Rotate 90'da kutuyu
    // yatay/dikey olarak yeniden yorumlayıp değiştirebiliyor. Raw dictionary entries: PdfSharp's properties may
    // swap the box when /Rotate is 90.
    public static Geometry Read(PdfPage page)
    {
        var media = page.Elements.GetRectangle("/MediaBox", true);
        double? cx1 = null, cy1 = null, cx2 = null, cy2 = null;
        if (page.Elements.ContainsKey("/CropBox"))
        {
            var crop = page.Elements.GetRectangle("/CropBox", true);
            (cx1, cy1, cx2, cy2) = (crop.X1, crop.Y1, crop.X2, crop.Y2);
        }

        var rotate = page.Elements.ContainsKey("/Rotate") ? page.Elements.GetInteger("/Rotate") : 0;
        return new Geometry(media.X1, media.Y1, media.X2, media.Y2, cx1, cy1, cx2, cy2, Normalize(rotate));
    }

    /// <summary>Geometriyi uygular; /Rotate = kaynak + ek döndürme / applies geometry plus extra rotation.</summary>
    public static void Apply(PdfPage page, Geometry geometry, int extraRotation)
    {
        page.Elements["/MediaBox"] = new PdfRectangle(new PdfSharpCore.Drawing.XPoint(geometry.X1, geometry.Y1),
            new PdfSharpCore.Drawing.XPoint(geometry.X2, geometry.Y2));
        if (geometry.CX1 is { } x1 && geometry.CY1 is { } y1 && geometry.CX2 is { } x2 && geometry.CY2 is { } y2)
        {
            page.Elements["/CropBox"] = new PdfRectangle(new PdfSharpCore.Drawing.XPoint(x1, y1),
                new PdfSharpCore.Drawing.XPoint(x2, y2));
        }
        else
        {
            page.Elements.Remove("/CropBox");
        }

        page.Elements.SetInteger("/Rotate", Normalize(geometry.Rotate + extraRotation));
        KeepBox(page);
    }

    /// <summary>
    /// PdfSharp, /Rotate 90 ile okunan sayfayı "yatay" işaretler ve kaydederken (/Rotate 0/180 olursa) MediaBox'ı
    /// çevirir. Yönelim bayrağı dikey yapılınca kutu hiçbir zaman çevrilmez; kutu zaten olduğu gibi yazılır.
    /// PdfSharp flips the box on save for pages it flagged landscape; a portrait flag disables that hack.
    /// </summary>
    public static void KeepBox(PdfPage page) => page.Orientation = PdfSharpCore.PageOrientation.Portrait;

    public static int Normalize(int degrees) => ((degrees % 360) + 360) % 360;
}
