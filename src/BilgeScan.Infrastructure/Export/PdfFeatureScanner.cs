using BilgeScan.Core.Documents;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.Advanced;
using PdfSharpCore.Pdf.IO;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// İçe aktarılan PDF'in, Bilge Scan'in sayfa tabanlı kaydında KORUNAMAYAN belge düzeyi özelliklerini saptar (R2, OI-41).
/// Özgün dosyaya dokunulmaz (yalnızca okunur). Tam incelenemeyen (büyük, şifreli, okunamayan) dosya "yok" sayılmaz: Unknown bayrağı döner (P007B).
/// Detects document-level features that page-based saving cannot keep. Read-only; unreadable sources report none.
/// </summary>
internal static class PdfFeatureScanner
{
    /// <summary>Bu boyutun üstündeki dosyalar PdfSharp ile belleğe yüklenmez (OI-38); yalnızca ham işaretçi taraması yapılır.</summary>
    internal const long DeepScanLimit = 64L << 20;

    public static PdfFeatureLoss Scan(string sourcePdf)
    {
        try
        {
            if (new FileInfo(sourcePdf).Length > DeepScanLimit)
            {
                // Tam yapı çözümlenmedi: bulunanlara ek olarak "incelenemedi" işareti (güvence yok).
                return ScanMarkers(sourcePdf) | PdfFeatureLoss.Unknown;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return PdfFeatureLoss.Unknown;
        }

        return ScanDocument(sourcePdf);
    }

    /// <summary>
    /// Büyük dosyalar için akışlı ham tarama: katalog sıkıştırılmış nesne akışındaysa görünmeyebilir (sınırlama; belgelenmiştir).
    /// Streaming raw scan for big files; a catalog inside a compressed object stream may stay hidden.
    /// </summary>
    internal static PdfFeatureLoss ScanMarkers(string path)
    {
        var markers = new (byte[] Text, PdfFeatureLoss Flag)[]
        {
            ("/AcroForm"u8.ToArray(), PdfFeatureLoss.Forms), ("/Outlines"u8.ToArray(), PdfFeatureLoss.Bookmarks),
            ("/ByteRange"u8.ToArray(), PdfFeatureLoss.Signature), ("/JavaScript"u8.ToArray(), PdfFeatureLoss.ActiveContent),
            ("/EmbeddedFiles"u8.ToArray(), PdfFeatureLoss.ActiveContent), ("/GoTo"u8.ToArray(), PdfFeatureLoss.InternalLinks),
        };
        const int Chunk = 1 << 20;
        const int Overlap = 16;
        var lost = PdfFeatureLoss.None;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            var buffer = new byte[Chunk + Overlap];
            var carried = 0;
            int read;
            while ((read = stream.Read(buffer, carried, Chunk)) > 0)
            {
                var span = buffer.AsSpan(0, carried + read);
                foreach (var (text, flag) in markers)
                {
                    if (span.IndexOf(text) >= 0)
                    {
                        lost |= flag;
                    }
                }

                carried = Math.Min(Overlap, span.Length);
                span[^carried..].CopyTo(buffer);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return lost | PdfFeatureLoss.Unknown;
        }

        return lost;
    }

    private static PdfFeatureLoss ScanDocument(string sourcePdf)
    {
        try
        {
            using var doc = PdfReader.Open(sourcePdf, PdfDocumentOpenMode.Import);
            var lost = PdfFeatureLoss.None;
            var catalog = doc.Internals.Catalog;

            if (catalog.Elements.GetDictionary("/AcroForm") is { } form)
            {
                var fields = form.Elements.GetArray("/Fields");
                if (fields is { Elements.Count: > 0 })
                {
                    lost |= PdfFeatureLoss.Forms;
                    if (HasSignature(fields, 0))
                    {
                        lost |= PdfFeatureLoss.Signature;
                    }
                }
            }

            if (catalog.Elements.GetDictionary("/Outlines") is { } outlines && outlines.Elements.ContainsKey("/First"))
            {
                lost |= PdfFeatureLoss.Bookmarks;
            }

            if (catalog.Elements.ContainsKey("/OpenAction") || catalog.Elements.ContainsKey("/AA"))
            {
                lost |= PdfFeatureLoss.ActiveContent;
            }

            if (catalog.Elements.GetDictionary("/Names") is { } names
                && (names.Elements.ContainsKey("/JavaScript") || names.Elements.ContainsKey("/EmbeddedFiles")))
            {
                lost |= PdfFeatureLoss.ActiveContent;
            }

            for (var i = 0; i < doc.PageCount && (lost & PdfFeatureLoss.InternalLinks) == 0; i++)
            {
                if (doc.Pages[i].Elements.GetArray("/Annots") is { } annots)
                {
                    foreach (var item in annots.Elements)
                    {
                        if (Resolve(item) is PdfDictionary annot && IsInternalLink(annot))
                        {
                            lost |= PdfFeatureLoss.InternalLinks;
                            break;
                        }
                    }
                }
            }

            return lost;
        }
        catch (Exception ex) when (ex is PdfReaderException or InvalidOperationException or IOException
                                       or NotSupportedException or ArgumentException or NullReferenceException)
        {
            return PdfFeatureLoss.Unknown;
        }
    }

    internal static bool IsInternalLink(PdfDictionary annot)
    {
        if (annot.Elements.GetName("/Subtype") != "/Link")
        {
            return false;
        }

        if (annot.Elements.ContainsKey("/Dest"))
        {
            return true;
        }

        return Resolve(annot.Elements["/A"]) is PdfDictionary action && action.Elements.GetName("/S") is "/GoTo" or "/GoToR";
    }

    private static bool HasSignature(PdfArray fields, int depth)
    {
        if (depth > 8)
        {
            return false;
        }

        foreach (var item in fields.Elements)
        {
            if (Resolve(item) is not PdfDictionary field)
            {
                continue;
            }

            if (field.Elements.GetName("/FT") == "/Sig")
            {
                return true;
            }

            if (field.Elements.GetArray("/Kids") is { } kids && HasSignature(kids, depth + 1))
            {
                return true;
            }
        }

        return false;
    }

    private static PdfItem? Resolve(PdfItem? item) => item is PdfReference reference ? reference.Value : item;
}
