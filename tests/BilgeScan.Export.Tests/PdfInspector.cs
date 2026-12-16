using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.Advanced;
using PdfSharpCore.Pdf.IO;

namespace BilgeScan.Export.Tests;

/// <summary>PDF çıktısını bağımsız okur (PdfSharp) / reads PDF output independently.</summary>
internal sealed record PdfImageInfo(int Width, int Height, int BitsPerComponent, string Filter, byte[] Raw,
    string ColorSpace = "");

internal sealed record PdfPageInfo(double WidthPt, double HeightPt, int Rotate, IReadOnlyList<PdfImageInfo> Images,
    int ContentBytes);

internal static class PdfInspector
{
    private static string ColorSpaceName(PdfDictionary image) => image.Elements["/ColorSpace"] switch
    {
        PdfName n => n.Value,
        PdfArray a when a.Elements.Count > 0 => a.Elements[0].ToString() ?? string.Empty,
        _ => string.Empty,
    };

    public static IReadOnlyList<PdfPageInfo> Read(string path)
    {
        using var doc = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        var pages = new List<PdfPageInfo>();
        foreach (var page in doc.Pages)
        {
            var images = new List<PdfImageInfo>();
            var xobjects = page.Resources.Elements.GetDictionary("/XObject");
            if (xobjects is not null)
            {
                foreach (var key in xobjects.Elements.Keys)
                {
                    if (xobjects.Elements.GetReference(key)?.Value is PdfDictionary x
                        && x.Elements.GetName("/Subtype") == "/Image")
                    {
                        var filter = x.Elements["/Filter"] switch
                        {
                            PdfName n => n.Value,
                            PdfArray a when a.Elements.Count > 0 => a.Elements[0].ToString() ?? string.Empty,
                            _ => string.Empty,
                        };
                        images.Add(new PdfImageInfo(x.Elements.GetInteger("/Width"), x.Elements.GetInteger("/Height"),
                            x.Elements.GetInteger("/BitsPerComponent"), filter, x.Stream?.Value ?? [], ColorSpaceName(x)));
                    }
                }
            }

            var box = page.MediaBox;
            var content = page.Contents.Elements.Sum(e => (e as PdfReference)?.Value is PdfDictionary d ? d.Stream?.Length ?? 0 : 0);
            pages.Add(new PdfPageInfo(box.Width, box.Height, page.Rotate, images, content));
        }

        return pages;
    }
}
