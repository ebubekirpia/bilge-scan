namespace BilgeScan.Core.Documents;

/// <summary>Otomatik tablo tanımanın sonucu / outcome of automatic table detection.</summary>
public enum TableRecognitionStatus
{
    /// <summary>Sayfada hiç sözcük yok / no words on the page.</summary>
    Empty,

    /// <summary>Yinelenen, güvenilir bir sütun düzeni bulunamadı / no recurring, reliable column layout found.</summary>
    NoColumns,

    /// <summary>Yerleşim belirsiz: çok satırlı/birleşik hücreler olası / layout is ambiguous: likely multiline/merged cells.</summary>
    Ambiguous,

    /// <summary>Yinelenen sütunlardan bir tablo çıkarıldı / a table was derived from recurring columns.</summary>
    Recognized,
}

/// <summary>
/// <see cref="TableRecognizer"/>'ın sonucu. <see cref="Status"/> <see cref="TableRecognitionStatus.Recognized"/>
/// değilse <see cref="Rows"/> null'dur; arayüz bu durumda kullanıcıya sınırlamayı açıklar ve elle düzenlemeye izin
/// verir (hiçbir satır/sütun uydurulmaz).
/// Result of <see cref="TableRecognizer"/>. <see cref="Rows"/> is null unless <see cref="Status"/> is
/// <see cref="TableRecognitionStatus.Recognized"/>; callers must explain the limitation and allow manual editing
/// instead of fabricating structure.
/// </summary>
public sealed record RecognizedTableResult(TableRecognitionStatus Status, IReadOnlyList<IReadOnlyList<string>>? Rows)
{
    public static RecognizedTableResult None(TableRecognitionStatus status) => new(status, null);
}

/// <summary>
/// Yerel, tahribatsız tablo çıkarımı: var olan OCR sözcük kutularının (bkz. <see cref="OcrTextFormatter.GroupLines"/>)
/// geometrisine bakar; OCR yeniden çalıştırılmaz. Yalnızca birden fazla satırda YİNELENEN, tutarlı bir sütun
/// boşluğu düzeni varsa "tablo" olarak kabul eder. Normal düz yazı veya belirsiz (çok satırlı/birleşik hücreli)
/// yerleşim, mükemmel yeniden yapılandırma iddia etmeden, açık bir sınırlama olarak bildirilir — tek bir hücreye
/// tüm metin dökülmez.
/// Local, non-destructive table inference from existing OCR word-box geometry; OCR is never re-run. A layout is
/// only accepted as a "table" when multiple lines share a RECURRING, consistent column-gap pattern. Plain prose or
/// an ambiguous (multiline/merged) layout is reported as an explicit limitation, never silently dumped into one
/// cell nor claimed as a perfect reconstruction.
/// </summary>
public static class TableRecognizer
{
    public static RecognizedTableResult Recognize(OcrPageResult page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.Words.Count == 0)
        {
            return RecognizedTableResult.None(TableRecognitionStatus.Empty);
        }

        var lines = OcrTextFormatter.GroupLines(page.Words)
            .Select(line => line.OrderBy(w => w.X).ToList())
            .ToList();
        var multiWordLines = lines.Where(l => l.Count >= 2).ToList();
        if (multiWordLines.Count < 2)
        {
            // Tek bir sözcüklü satırlar düz yazı olabilir; sahte bir tablo göstermek yerine sınırlamayı bildir.
            return RecognizedTableResult.None(TableRecognitionStatus.NoColumns);
        }

        var gaps = new List<double>();
        foreach (var line in multiWordLines)
        {
            var rowHeight = line.Average(w => w.Height);
            var threshold = Math.Max(14.0, rowHeight * 0.6);
            for (var i = 0; i < line.Count - 1; i++)
            {
                var gap = line[i + 1].X - (line[i].X + line[i].Width);
                if (gap >= threshold)
                {
                    gaps.Add((line[i].X + line[i].Width + line[i + 1].X) / 2.0);
                }
            }
        }

        if (gaps.Count == 0)
        {
            return RecognizedTableResult.None(TableRecognitionStatus.NoColumns);
        }

        var avgHeight = lines.SelectMany(l => l).Average(w => w.Height);
        var clusterTolerance = Math.Max(16.0, avgHeight * 0.75);
        var clusters = ClusterPositions(gaps, clusterTolerance);

        var minSupport = Math.Max(2, (int)Math.Ceiling(multiWordLines.Count * 0.5));
        var boundaries = clusters.Where(c => c.Support >= minSupport).Select(c => c.Center).OrderBy(x => x).ToList();
        if (boundaries.Count == 0)
        {
            return RecognizedTableResult.None(TableRecognitionStatus.NoColumns);
        }

        // Belirsizlik denetimi: sözcüklerin önemli bir kısmı bir sütun sınırını ortadan bölüyorsa (ör. birleşik
        // hücreler/kayık satırlar), düzen güvenilir sayılmaz / ambiguity check for words straddling a boundary.
        var totalWords = 0;
        var straddles = 0;
        foreach (var line in lines)
        {
            foreach (var word in line)
            {
                totalWords++;
                foreach (var boundary in boundaries)
                {
                    if (word.X < boundary && word.X + word.Width > boundary)
                    {
                        var overlapLeft = boundary - word.X;
                        var overlapRight = word.X + word.Width - boundary;
                        if (Math.Min(overlapLeft, overlapRight) > word.Width * 0.25)
                        {
                            straddles++;
                        }

                        break;
                    }
                }
            }
        }

        if (totalWords > 0 && straddles > totalWords * 0.15)
        {
            return RecognizedTableResult.None(TableRecognitionStatus.Ambiguous);
        }

        var columnCount = boundaries.Count + 1;
        var rows = new List<IReadOnlyList<string>>();
        foreach (var line in lines)
        {
            var cells = new string?[columnCount];
            foreach (var word in line)
            {
                var col = 0;
                while (col < boundaries.Count && word.X >= boundaries[col])
                {
                    col++;
                }

                cells[col] = cells[col] is null ? word.Text : cells[col] + " " + word.Text;
            }

            rows.Add(cells.Select(c => c ?? string.Empty).ToList());
        }

        return new RecognizedTableResult(TableRecognitionStatus.Recognized, rows);
    }

    private sealed record Cluster(double Center, int Support);

    /// <summary>Yakın konumları tek bir sınıra toplar (ortalama) ve kaç satırda görüldüğünü sayar.
    /// Groups nearby positions into one boundary (average) and counts how many lines contained it.</summary>
    private static List<Cluster> ClusterPositions(List<double> positions, double tolerance)
    {
        var sorted = positions.OrderBy(p => p).ToList();
        var clusters = new List<List<double>>();
        foreach (var position in sorted)
        {
            if (clusters.Count > 0 && position - clusters[^1][^1] <= tolerance)
            {
                clusters[^1].Add(position);
            }
            else
            {
                clusters.Add([position]);
            }
        }

        return clusters.Select(c => new Cluster(c.Average(), c.Count)).ToList();
    }
}
