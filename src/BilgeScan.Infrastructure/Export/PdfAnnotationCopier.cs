using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.Advanced;

namespace BilgeScan.Infrastructure.Export;

/// <summary>
/// İçe aktarılan sayfanın GÖRÜNEN açıklamalarını (işaretleme, damga, not, form alanı görünümü, web bağlantısı) çıkarılan tek
/// sayfalık PDF'e taşır. PdfSharp sayfayı alırken /Annots'u düşürüyordu: doldurulmuş form değerleri ve işaretlemeler kayıtta
/// SESSİZCE kayboluyordu (R2, OI-41). Taşınmayanlar: belge içi bağlantılar (hedefsiz kalırdı), açılır notlar, JavaScript/Başlat
/// eylemleri ve alan hiyerarşisi (form alanları durağan görüntü olur). Kaynak dosyaya dokunulmaz.
/// Carries visible annotations into the extracted single-page PDF; PdfSharp dropped /Annots, silently losing filled form
/// values and markup. Dangling links, popups, scripts and the field hierarchy are not carried.
/// </summary>
internal static class PdfAnnotationCopier
{
    private static readonly HashSet<string> DroppedAnnotKeys =
        ["/Parent", "/P", "/Popup", "/Dest", "/StructParent", "/AA", "/IRT", "/Kids"];

    private const int MaxAnnotations = 2000;

    public static void Copy(PdfPage source, PdfPage target)
    {
        if (source.Elements.GetArray("/Annots") is not { } annots)
        {
            return;
        }

        var map = new Dictionary<PdfObject, PdfObject>(ReferenceEqualityComparer.Instance);
        var kept = new PdfArray(target.Owner);
        foreach (var item in annots.Elements.Take(MaxAnnotations))
        {
            if (Resolve(item) is not PdfDictionary annot || !ShouldKeep(annot))
            {
                continue;
            }

            var copy = CloneDictionary(annot, target.Owner, map, DroppedAnnotKeys);
            if (copy.Elements.ContainsKey("/A") && !IsUriAction(Resolve(copy.Elements["/A"]) as PdfDictionary))
            {
                copy.Elements.Remove("/A");
            }

            if (copy.Elements.GetName("/Subtype") == "/Widget")
            {
                Flatten(copy);
            }

            target.Owner.Internals.AddObject(copy);
            kept.Elements.Add(copy.Reference!);
        }

        if (kept.Elements.Count > 0)
        {
            target.Elements["/Annots"] = kept;
        }
    }

    /// <summary>
    /// Form alanı parçasını durağan "damga" açıklamasına çevirir: yalnızca görünümü kalır (her görüntüleyicide çizilir, alan
    /// hiyerarşisi olmadığından doldurulamaz). Onay kutusu/radyo gibi durum sözlüklü görünümlerde seçili durum akışı alınır.
    /// Turns a widget into a static appearance-only stamp so it renders in every viewer.
    /// </summary>
    private static void Flatten(PdfDictionary widget)
    {
        widget.Elements.SetName("/Subtype", "/Stamp");
        foreach (var key in new[] { "/FT", "/T", "/V", "/DV", "/Ff", "/DA", "/MK", "/TU", "/Q", "/Opt", "/MaxLen", "/TI", "/BS", "/H" })
        {
            widget.Elements.Remove(key);
        }

        if (Resolve(widget.Elements["/AP"]) is PdfDictionary ap && Resolve(ap.Elements["/N"]) is PdfDictionary normal
            && normal.Stream is null)
        {
            var state = widget.Elements.GetName("/AS");
            if (state is not null && normal.Elements.ContainsKey(state) && normal.Elements[state] is { } chosen)
            {
                ap.Elements["/N"] = chosen;
            }
            else
            {
                widget.Elements.Remove("/AP");
            }
        }

        widget.Elements.Remove("/AS");
    }

    private static bool ShouldKeep(PdfDictionary annot)
    {
        var subtype = annot.Elements.GetName("/Subtype");
        if (subtype is "/Popup" or "/Movie" or "/Sound" or "/Screen" or "/3D" or "/RichMedia" or "/FileAttachment")
        {
            return false;
        }

        if (subtype == "/Link")
        {
            return !PdfFeatureScanner.IsInternalLink(annot) && IsUriAction(Resolve(annot.Elements["/A"]) as PdfDictionary);
        }

        return true;
    }

    private static bool IsUriAction(PdfDictionary? action) => action is not null && action.Elements.GetName("/S") == "/URI";

    private static PdfItem? Resolve(PdfItem? item) => item is PdfReference reference ? reference.Value : item;

    private static PdfDictionary CloneDictionary(PdfDictionary source, PdfDocument owner,
        Dictionary<PdfObject, PdfObject> map, HashSet<string>? skip)
    {
        var copy = new PdfDictionary(owner);
        map[source] = copy;
        foreach (var key in source.Elements.Keys.ToList())
        {
            if (skip is not null && skip.Contains(key))
            {
                continue;
            }

            if (source.Elements[key] is { } value)
            {
                copy.Elements[key] = CloneItem(value, owner, map);
            }
        }

        if (source.Stream is { } stream)
        {
            copy.CreateStream(stream.Value);
        }

        return copy;
    }

    private static PdfItem CloneItem(PdfItem item, PdfDocument owner, Dictionary<PdfObject, PdfObject> map)
    {
        switch (item)
        {
            case PdfReference reference:
                if (reference.Value is not { } target)
                {
                    return PdfNull.Value;
                }

                if (!map.TryGetValue(target, out var done))
                {
                    done = target switch
                    {
                        PdfDictionary dictionary => CloneDictionary(dictionary, owner, map, null),
                        PdfArray array => CloneArray(array, owner, map),
                        _ => target,
                    };
                    if (!ReferenceEquals(done, target) && done.Reference is null)
                    {
                        owner.Internals.AddObject(done);
                    }
                }

                return done.Reference is { } r ? r : PdfNull.Value;
            case PdfDictionary dictionary:
                return CloneDictionary(dictionary, owner, map, null);
            case PdfArray array:
                return CloneArray(array, owner, map);
            default:
                return item.Clone() as PdfItem ?? item;
        }
    }

    private static PdfArray CloneArray(PdfArray source, PdfDocument owner, Dictionary<PdfObject, PdfObject> map)
    {
        var copy = new PdfArray(owner);
        map[source] = copy;
        foreach (var element in source.Elements)
        {
            copy.Elements.Add(CloneItem(element, owner, map));
        }

        return copy;
    }
}
