namespace BilgeScan.Infrastructure.Export.Imaging;

/// <summary>
/// Belge taraması için piksel işlemleri: ton eğrisi, gri/siyah-beyaz, eğrilik tahmini ve düzeltme, kırpma, boş sayfa.
/// Hepsi sıkı dizili gri (1) veya RGB (3) tamponlar üzerinde; dış bağımlılık yok.
/// Pixel operations for scanned documents on tightly packed grey/RGB buffers.
/// </summary>
internal static class PixelOps
{
    // ------------------------------------------------------------------ ton

    /// <summary>Parlaklık ve kontrast (−100…100): tek arama tablosu / one lookup table.</summary>
    public static PixelBuffer Tone(PixelBuffer source, int brightness, int contrast)
    {
        if (brightness == 0 && contrast == 0)
        {
            return source;
        }

        var factor = contrast >= 0 ? 1 + (contrast / 33.0) : 1 + (contrast / 100.0);
        var shift = brightness * 1.0;
        var lut = new byte[256];
        for (var v = 0; v < 256; v++)
        {
            lut[v] = (byte)Math.Clamp((int)Math.Round(((v - 128) * factor) + 128 + shift), 0, 255);
        }

        var data = new byte[source.Data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = lut[source.Data[i]];
        }

        return new PixelBuffer(data, source.Width, source.Height, source.Channels);
    }

    /// <summary>
    /// Explicit, conservative highlight cleanup: lighten only pale, nearly neutral pixels.
    /// Dark pixels and distinctly colored pixels are left intact. Faint gray marks may
    /// also lighten, so this is a previewable manual tool, never an automatic scan step.
    /// </summary>
    public static PixelBuffer CleanLightBackground(PixelBuffer source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var data = (byte[])source.Data.Clone();
        var channels = source.Channels;
        for (var y = 0; y < source.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var end = (y + 1) * source.Width * channels;
            for (var i = y * source.Width * channels; i < end; i += channels)
            {
                int low = data[i];
                int high = low;
                for (var c = 1; c < channels; c++)
                {
                    low = Math.Min(low, data[i + c]);
                    high = Math.Max(high, data[i + c]);
                }

                if (low <= 200 || high - low > 10)
                {
                    continue;
                }

                var boost = Math.Min(255 - high, ((low - 200) * 3) / 4);
                for (var c = 0; c < channels; c++)
                {
                    data[i + c] = (byte)(data[i + c] + boost);
                }
            }
        }

        return new PixelBuffer(data, source.Width, source.Height, channels);
    }

    public static PixelBuffer ToGray(PixelBuffer source)
    {
        if (source.Channels == 1)
        {
            return source;
        }

        var gray = new byte[source.Width * source.Height];
        for (var p = 0; p < gray.Length; p++)
        {
            var i = p * 3;
            gray[p] = (byte)(((source.Data[i] * 299) + (source.Data[i + 1] * 587) + (source.Data[i + 2] * 114) + 500) / 1000);
        }

        return new PixelBuffer(gray, source.Width, source.Height, 1);
    }

    /// <summary>
    /// Uyarlamalı eşik (Bradley): düzensiz aydınlatma ve gölgeli taramalarda da metni korur. Dönüş: satır başına
    /// (genişlik+7)/8 bayt, bit 1 = beyaz.
    /// </summary>
    public static byte[] BlackWhite(PixelBuffer source)
    {
        var gray = ToGray(source);
        var w = gray.Width;
        var h = gray.Height;
        var integral = new long[(w + 1) * (h + 1)];
        for (var y = 0; y < h; y++)
        {
            long row = 0;
            for (var x = 0; x < w; x++)
            {
                row += gray.Data[(y * w) + x];
                integral[((y + 1) * (w + 1)) + x + 1] = integral[(y * (w + 1)) + x + 1] + row;
            }
        }

        var half = Math.Max(8, w / 16);
        const double t = 0.12;
        var rowBytes = (w + 7) / 8;
        var packed = new byte[rowBytes * h];
        for (var y = 0; y < h; y++)
        {
            var y0 = Math.Max(0, y - half);
            var y1 = Math.Min(h - 1, y + half);
            for (var x = 0; x < w; x++)
            {
                var x0 = Math.Max(0, x - half);
                var x1 = Math.Min(w - 1, x + half);
                var count = (x1 - x0 + 1) * (y1 - y0 + 1);
                var sum = integral[((y1 + 1) * (w + 1)) + x1 + 1] - integral[(y0 * (w + 1)) + x1 + 1]
                          - integral[((y1 + 1) * (w + 1)) + x0] + integral[(y0 * (w + 1)) + x0];
                var value = gray.Data[(y * w) + x];
                // Yerel ortalamadan belirgin koyu = mürekkep; çok koyu mutlak değer de mürekkep
                var white = !(value * count < sum * (1 - t) || value < 40);
                if (white)
                {
                    packed[(y * rowBytes) + (x >> 3)] |= (byte)(0x80 >> (x & 7));
                }
            }
        }

        return packed;
    }

    // ------------------------------------------------------------------ kırpma

    public static PixelBuffer Crop(PixelBuffer source, int left, int top, int width, int height)
    {
        left = Math.Clamp(left, 0, source.Width - 1);
        top = Math.Clamp(top, 0, source.Height - 1);
        width = Math.Clamp(width, 1, source.Width - left);
        height = Math.Clamp(height, 1, source.Height - top);
        if (left == 0 && top == 0 && width == source.Width && height == source.Height)
        {
            return source;
        }

        var ch = source.Channels;
        var data = new byte[width * height * ch];
        for (var y = 0; y < height; y++)
        {
            Buffer.BlockCopy(source.Data, (((top + y) * source.Width) + left) * ch, data, y * width * ch, width * ch);
        }

        return new PixelBuffer(data, width, height, ch);
    }

    /// <summary>Her kenardan yüzde olarak kırpar / crops a percentage from every side.</summary>
    public static PixelBuffer CropPercent(PixelBuffer source, int percent)
    {
        if (percent <= 0)
        {
            return source;
        }

        var dx = (int)(source.Width * percent / 100.0);
        var dy = (int)(source.Height * percent / 100.0);
        return Crop(source, dx, dy, source.Width - (2 * dx), source.Height - (2 * dy));
    }

    /// <summary>
    /// Tarayıcı zemini (koyu kenar) kırpma: kenar şeridi koyuysa, kâğıdın (zeminden belirgin açık bölge) sınır kutusu.
    /// Kenar zaten açık renkse (beyaz kâğıt) veya kâğıt neredeyse tüm görüntüyse null; sayfanın kendi beyaz
    /// kenar boşluklarına dokunulmaz. Removes a dark scanner bed around the paper; white margins are never cut.
    /// </summary>
    public static (int Left, int Top, int Width, int Height)? FindContentBox(PixelBuffer source)
    {
        var gray = ToGray(source);
        var small = ScaleToMax(gray, 900);
        var w = small.Width;
        var h = small.Height;
        var background = BorderMedian(small);
        if (background > 190)
        {
            return null;
        }

        var rowHits = new int[h];
        var colHits = new int[w];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (Math.Abs(small.Data[(y * w) + x] - background) > 45)
                {
                    rowHits[y]++;
                    colHits[x]++;
                }
            }
        }

        // Tek tük toz değil, en az birkaç piksellik hat / ignore isolated specks
        int First(int[] hits, int minHits) => Array.FindIndex(hits, v => v >= minHits);
        int Last(int[] hits, int minHits) => Array.FindLastIndex(hits, v => v >= minHits);
        var minRow = Math.Max(3, w / 50);
        var minCol = Math.Max(3, h / 50);
        var top = First(rowHits, minRow);
        var bottom = Last(rowHits, minRow);
        var left = First(colHits, minCol);
        var right = Last(colHits, minCol);
        if (top < 0 || left < 0 || bottom <= top || right <= left)
        {
            return null;
        }

        var padX = Math.Max(2, w / 100);
        var padY = Math.Max(2, h / 100);
        left = Math.Max(0, left - padX);
        top = Math.Max(0, top - padY);
        right = Math.Min(w - 1, right + padX);
        bottom = Math.Min(h - 1, bottom + padY);
        var covered = (double)(right - left + 1) * (bottom - top + 1) / (w * h);
        if (covered > 0.97)
        {
            return null;
        }

        var sx = (double)source.Width / w;
        var sy = (double)source.Height / h;
        return ((int)(left * sx), (int)(top * sy), (int)Math.Min(source.Width - (left * sx), (right - left + 1) * sx),
            (int)Math.Min(source.Height - (top * sy), (bottom - top + 1) * sy));
    }

    // ------------------------------------------------------------------ eğrilik

    /// <summary>
    /// Metin satırlarının eğimini derece olarak tahmin eder (görüntüde satır sağa doğru AŞAĞI iniyorsa pozitif).
    /// Güvenilir bir eğim bulunamazsa 0. Yansıtma profili: doğru açıda satır toplamları en keskindir.
    /// Estimates the text skew in degrees (positive when lines descend to the right); 0 when not reliable.
    /// </summary>
    public static double EstimateSkew(PixelBuffer source, double maxDegrees = 8)
    {
        var gray = ScaleToMax(ToGray(source), 1000);
        var w = gray.Width;
        var h = gray.Height;
        var threshold = Otsu(gray.Data);
        var xs = new List<int>();
        var ys = new List<int>();
        var step = 1;
        // Çok fazla koyu piksel varsa seyrelt / thin out dense dark areas
        long dark = 0;
        for (var i = 0; i < gray.Data.Length; i++)
        {
            if (gray.Data[i] < threshold)
            {
                dark++;
            }
        }

        if (dark < 200 || dark > gray.Data.Length * 0.5)
        {
            return 0;
        }

        step = (int)Math.Max(1, dark / 150_000);
        var n = 0;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (gray.Data[(y * w) + x] < threshold && (n++ % step) == 0)
                {
                    xs.Add(x);
                    ys.Add(y);
                }
            }
        }

        var cx = w / 2.0;
        var cy = h / 2.0;
        double Score(double degrees)
        {
            var rad = degrees * Math.PI / 180;
            var cos = Math.Cos(rad);
            var sin = Math.Sin(rad);
            var bins = new int[h + w + 6];
            var offset = ((h + w) / 2) + 2;
            for (var i = 0; i < xs.Count; i++)
            {
                var yy = ((ys[i] - cy) * cos) - ((xs[i] - cx) * sin);
                bins[(int)Math.Round(yy) + offset]++;
            }

            double sum = 0;
            foreach (var b in bins)
            {
                sum += (double)b * b;
            }

            return sum;
        }

        var baseline = Score(0);
        var best = 0.0;
        var bestScore = baseline;
        for (var a = -maxDegrees; a <= maxDegrees + 1e-9; a += 0.5)
        {
            var s = Score(a);
            if (s > bestScore)
            {
                bestScore = s;
                best = a;
            }
        }

        for (var a = best - 0.5; a <= best + 0.5 + 1e-9; a += 0.1)
        {
            var s = Score(a);
            if (s > bestScore)
            {
                bestScore = s;
                best = a;
            }
        }

        // Anlamlı keskinleşme yoksa (ör. fotoğraf, çizim) dokunma / require a clear gain
        return bestScore > baseline * 1.03 && Math.Abs(best) >= 0.2 ? Math.Round(best, 1) : 0;
    }

    /// <summary>
    /// Görüntüyü merkez etrafında, satırları yatay yapacak şekilde çevirir (çift doğrusal). Boş kalan köşeler arka
    /// plan renginde. Boyut değişmez. / Rotates about the centre to level the lines; corners take the background.
    /// </summary>
    public static PixelBuffer Deskew(PixelBuffer source, double degrees)
    {
        if (Math.Abs(degrees) < 0.05)
        {
            return source;
        }

        var w = source.Width;
        var h = source.Height;
        var ch = source.Channels;
        var rad = degrees * Math.PI / 180;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);
        var cx = (w - 1) / 2.0;
        var cy = (h - 1) / 2.0;
        var fill = new byte[ch];
        BorderColor(source, fill);
        var result = new byte[source.Data.Length];
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                var xo = x - cx;
                var yo = y - cy;
                var xs = (xo * cos) - (yo * sin) + cx;
                var ys = (xo * sin) + (yo * cos) + cy;
                var o = ((y * w) + x) * ch;
                if (xs < 0 || ys < 0 || xs > w - 1 || ys > h - 1)
                {
                    for (var c = 0; c < ch; c++)
                    {
                        result[o + c] = fill[c];
                    }

                    continue;
                }

                var x0 = (int)xs;
                var y0 = (int)ys;
                var x1 = Math.Min(x0 + 1, w - 1);
                var y1 = Math.Min(y0 + 1, h - 1);
                var fx = xs - x0;
                var fy = ys - y0;
                for (var c = 0; c < ch; c++)
                {
                    var v00 = source.Data[(((y0 * w) + x0) * ch) + c];
                    var v10 = source.Data[(((y0 * w) + x1) * ch) + c];
                    var v01 = source.Data[(((y1 * w) + x0) * ch) + c];
                    var v11 = source.Data[(((y1 * w) + x1) * ch) + c];
                    var top = v00 + ((v10 - v00) * fx);
                    var bottom = v01 + ((v11 - v01) * fx);
                    result[o + c] = (byte)Math.Clamp((int)Math.Round(top + ((bottom - top) * fy)), 0, 255);
                }
            }
        });
        return new PixelBuffer(result, w, h, ch);
    }

    // ------------------------------------------------------------------ boş sayfa

    /// <summary>
    /// Sayfa boş mu: kenar payı dışında arka plandan belirgin farklı (mürekkep) piksel oranı çok düşükse. Tarama
    /// gürültüsü ve birkaç toz lekesi boş sayfayı bozmaz. / Nearly no ink beyond background noise.
    /// </summary>
    public static bool IsBlank(PixelBuffer source)
    {
        var gray = ScaleToMax(ToGray(source), 800);
        var w = gray.Width;
        var h = gray.Height;
        var marginX = w / 25;
        var marginY = h / 25;
        var background = BorderMedian(gray, marginX, marginY, interior: true);
        long ink = 0;
        long total = 0;
        for (var y = marginY; y < h - marginY; y++)
        {
            for (var x = marginX; x < w - marginX; x++)
            {
                total++;
                if (Math.Abs(gray.Data[(y * w) + x] - background) > 35)
                {
                    ink++;
                }
            }
        }

        return total > 0 && ink <= total * 0.0006;
    }

    /// <summary>
    /// P018A-R1: otomatik boş sayfa ADAYI tespiti; <see cref="IsBlank"/> ile kullanılan elle "boş sayfaları bul"
    /// akışından TAMAMEN AYRI ve çok daha tutucu bir yoldur (o akışın eşikleri/davranışı değişmez). Kenar payı
    /// dışlanmaz (köşeye yakın küçük işaretler de sayılır), eşik daha düşüktür (soluk metin/damga da yakalanır) ve
    /// renkli iz (düşük parlaklık farkı ama belirgin renk sapması) tek başına "boş değil" sonucunu verir.
    /// Belirsizlikte her zaman "boş değil" tercih edilir (yanlış negatif, yanlış pozitiften çok daha güvenlidir —
    /// hiçbir sayfa bu sonuçla silinmez/dışlanmaz, yalnızca incelemeye işaretlenir). Bellek, orantılı küçültme ile
    /// sınırlıdır; iptal isteği satır satır denetlenir.
    /// Conservative, dedicated automatic blank-CANDIDATE check — independent from the manual "find blank pages"
    /// path (which keeps its own thresholds/behaviour unchanged). No excluded margin, a much lower ink threshold,
    /// and a dedicated colour-ink check so faint text, tiny marks near the edge and coloured stamps/signatures are
    /// never missed. Biased towards false negatives (not blank) over false positives; bounded memory; cancellable.
    /// </summary>
    public static bool IsBlankCandidate(PixelBuffer source, CancellationToken cancellationToken)
    {
        // Çok büyük görüntülerde belleği sınırlar ama elle akıştaki (800) küçültmeden ÇOK daha az kayıpla
        const int MaxSide = 2600;
        var scaled = ScaleToMax(source, MaxSide);
        cancellationToken.ThrowIfCancellationRequested();
        if (scaled.Channels == 3 && HasColorInk(scaled, cancellationToken))
        {
            return false;
        }

        var gray = ToGray(scaled);
        var w = gray.Width;
        var h = gray.Height;

        // Kenar payı YOK: köşeye yakın küçük bir işaret de sayılmalı / no excluded margin on purpose
        var background = BorderMedian(gray, 0, 0, interior: true);
        const int Contrast = 16; // elle akıştan (35) düşük: soluk metin/damga da mürekkep sayılır
        long ink = 0;
        var total = (long)w * h;
        for (var y = 0; y < h; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < w; x++)
            {
                if (Math.Abs(gray.Data[(y * w) + x] - background) > Contrast)
                {
                    ink++;
                }
            }
        }

        // Elle akıştan (0.0006, kenar payı hariç) ÇOK daha sıkı: birkaç pikselden fazla iz varsa aday değildir.
        // Belirsizlikte "boş değil" tercih edilir; gerçek tarama gürültüsünü de "aday değil" sonucuna itebilir —
        // bu KASITLIDIR (yanlış negatif, bu özellik için yanlış pozitiften çok daha güvenlidir).
        const double InkRatio = 0.000002;
        var threshold = Math.Max(3, (long)(total * InkRatio));
        return total > 0 && ink <= threshold;
    }

    /// <summary>
    /// Belirgin renk sapması olan (gri/beyaz/siyah olmayan) anlamlı bir piksel kümesi var mı? Soluk ama renkli bir
    /// damga/imza, gri tonlamada düşük parlaklık farkıyla ink testinden kaçabilir; bu kontrol onu ayrıca yakalar.
    /// Tek tük yalıtık piksel (JPEG gürültüsü) sayılmaz; eşik görüntü boyutuna göre ölçeklenir.
    /// Detects a meaningful cluster of colour-saturated pixels (not grey/white/black); catches faint but coloured
    /// marks that a pure luminance test could miss. A handful of isolated pixels (JPEG noise) does not count.
    /// </summary>
    private static bool HasColorInk(PixelBuffer rgb, CancellationToken cancellationToken)
    {
        var w = rgb.Width;
        var h = rgb.Height;
        long colorPixels = 0;
        var minPixels = Math.Max(8, (long)w * h / 200_000);
        for (var y = 0; y < h; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var x = 0; x < w; x++)
            {
                var o = ((y * w) + x) * 3;
                var r = rgb.Data[o];
                var g = rgb.Data[o + 1];
                var b = rgb.Data[o + 2];
                var max = Math.Max(r, Math.Max(g, b));
                var min = Math.Min(r, Math.Min(g, b));
                if (max - min > 40 && max > 60)
                {
                    colorPixels++;
                    if (colorPixels > minPixels)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    // ------------------------------------------------------------------ yardımcılar

    public static PixelBuffer ScaleToMax(PixelBuffer source, int maxSide)
    {
        var longest = Math.Max(source.Width, source.Height);
        if (longest <= maxSide)
        {
            return source;
        }

        var scale = (double)maxSide / longest;
        return source.Scale(Math.Max(1, (int)(source.Width * scale)), Math.Max(1, (int)(source.Height * scale)));
    }

    private static int Otsu(byte[] data)
    {
        var hist = new long[256];
        foreach (var v in data)
        {
            hist[v]++;
        }

        long total = data.Length;
        double sum = 0;
        for (var i = 0; i < 256; i++)
        {
            sum += i * (double)hist[i];
        }

        double sumB = 0;
        long wB = 0;
        double best = -1;
        var threshold = 128;
        for (var t = 0; t < 256; t++)
        {
            wB += hist[t];
            if (wB == 0)
            {
                continue;
            }

            var wF = total - wB;
            if (wF == 0)
            {
                break;
            }

            sumB += t * (double)hist[t];
            var mB = sumB / wB;
            var mF = (sum - sumB) / wF;
            var between = wB * (double)wF * (mB - mF) * (mB - mF);
            if (between > best)
            {
                best = between;
                threshold = t;
            }
        }

        return threshold;
    }

    /// <summary>Kenar şeridinin ortanca değeri (sayfa arka planı) / median of the border strip.</summary>
    private static int BorderMedian(PixelBuffer gray) => BorderMedian(gray, 0, 0, interior: false);

    private static int BorderMedian(PixelBuffer gray, int marginX, int marginY, bool interior)
    {
        var w = gray.Width;
        var h = gray.Height;
        var hist = new int[256];
        if (interior)
        {
            // Çalışma alanının kendi ortancası: baskın değer arka plandır / dominant value inside the work area
            for (var y = marginY; y < h - marginY; y += 2)
            {
                for (var x = marginX; x < w - marginX; x += 2)
                {
                    hist[gray.Data[(y * w) + x]]++;
                }
            }
        }
        else
        {
            var band = Math.Max(2, Math.Min(w, h) / 50);
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    if (y < band || y >= h - band || x < band || x >= w - band)
                    {
                        hist[gray.Data[(y * w) + x]]++;
                    }
                }
            }
        }

        var half = hist.Sum() / 2;
        var acc = 0;
        for (var v = 0; v < 256; v++)
        {
            acc += hist[v];
            if (acc > half)
            {
                return v;
            }
        }

        return 255;
    }

    private static void BorderColor(PixelBuffer source, byte[] fill)
    {
        var w = source.Width;
        var h = source.Height;
        var ch = source.Channels;
        var band = Math.Max(2, Math.Min(w, h) / 50);
        for (var c = 0; c < ch; c++)
        {
            var hist = new int[256];
            for (var y = 0; y < h; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    if (y < band || y >= h - band || x < band || x >= w - band)
                    {
                        hist[source.Data[(((y * w) + x) * ch) + c]]++;
                    }
                }
            }

            var half = hist.Sum() / 2;
            var acc = 0;
            fill[c] = 255;
            for (var v = 0; v < 256; v++)
            {
                acc += hist[v];
                if (acc > half)
                {
                    fill[c] = (byte)v;
                    break;
                }
            }
        }
    }
}
