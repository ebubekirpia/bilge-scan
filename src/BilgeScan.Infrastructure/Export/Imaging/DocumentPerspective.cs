using BilgeScan.Core.Documents;

namespace BilgeScan.Infrastructure.Export.Imaging;

/// <summary>Multi-threshold document boundary proposal; rectification is explicit.</summary>
internal static class DocumentPerspective
{
    public static DocumentQuad? Detect(PixelBuffer source, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var small = PixelOps.ScaleToMax(source, 720);
        var w = small.Width;
        var h = small.Height;
        if (w < 40 || h < 40) return null;
        var gray = PixelOps.ToGray(small).Data;
        var chroma = new byte[gray.Length];
        if (small.Channels == 3)
        {
            for (var i = 0; i < gray.Length; i++)
            {
                var r = small.Data[3 * i];
                var g = small.Data[3 * i + 1];
                var b = small.Data[3 * i + 2];
                chroma[i] = (byte)(Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)));
            }
        }

        // Several thresholds allow a light wall/floor or a strongly coloured table at the
        // image perimeter. A candidate touching the frame is rejected individually.
        var candidates = new List<BoundaryCandidate>();
        var visited = new bool[gray.Length];
        var queue = new int[gray.Length];
        foreach (var (light, saturation) in new (int, int)[] { (130, 255), (165, 255), (195, 255), (220, 255),
                     (130, 38), (155, 65), (180, 95), (205, 65) })
        {
            token.ThrowIfCancellationRequested();
            Array.Clear(visited);
            for (var i = 0; i < gray.Length; i++)
            {
                if (i % w == 0) token.ThrowIfCancellationRequested();
                if (visited[i] || !Included(i)) continue;
                int head = 0, tail = 0;
                bool touchesFrame = false;
                Enqueue(i);
                while (head < tail)
                {
                    var k = queue[head++];
                    if ((head & 4095) == 0) token.ThrowIfCancellationRequested();
                    int x = k % w, y = k / w;
                    if (x == 0 || y == 0 || x == w - 1 || y == h - 1) touchesFrame = true;
                    if (x > 0) Enqueue(k - 1);
                    if (x + 1 < w) Enqueue(k + 1);
                    if (y > 0) Enqueue(k - w);
                    if (y + 1 < h) Enqueue(k + w);
                }

                if (touchesFrame || tail < gray.Length * 0.055) continue;
                // Row extrema suffice for the convex hull of a connected component;
                // interior text and pictures need not be white.
                var left = new int[h];
                var right = new int[h];
                Array.Fill(left, w);
                Array.Fill(right, -1);
                for (var n = 0; n < tail; n++)
                {
                    var k = queue[n]; var x = k % w; var y = k / w;
                    left[y] = Math.Min(left[y], x);
                    right[y] = Math.Max(right[y], x);
                }
                var points = new List<(int X, int Y)>(2 * h);
                for (var y = 0; y < h; y++)
                {
                    if (right[y] < 0) continue;
                    points.Add((left[y], y));
                    if (right[y] != left[y]) points.Add((right[y], y));
                }
                var hull = ConvexHull(points);
                if (hull.Count < 4) continue;
                var hullArea = PolygonArea(hull);
                while (hull.Count > 4)
                {
                    var least = double.PositiveInfinity;
                    var index = -1;
                    for (var k = 0; k < hull.Count; k++)
                    {
                        var loss = Math.Abs(Cross(hull[(k + hull.Count - 1) % hull.Count],
                            hull[k], hull[(k + 1) % hull.Count]));
                        if (loss < least) { least = loss; index = k; }
                    }
                    hull.RemoveAt(index);
                }
                var area = PolygonArea(hull);
                if (area < gray.Length * .055 || area > gray.Length * .92 ||
                    area < hullArea * .87 || tail < area * .55 || tail > area * 1.12)
                    continue;

                var start = Enumerable.Range(0, 4).MinBy(k => hull[k].X / (double)w + hull[k].Y / (double)h);
                DocumentPoint Point(int k)
                {
                    var p = hull[(start + k) % 4];
                    return new(p.X / (double)(w - 1), p.Y / (double)(h - 1));
                }
                var quad = new DocumentQuad(Point(0), Point(1), Point(2), Point(3));
                if (!quad.IsValid) continue;
                var contrast = BoundaryContrast(quad, small);
                if (contrast < 24) continue;
                var score = area * (0.65 + .35 * Math.Min(1, contrast / 85));
                candidates.Add(new BoundaryCandidate(quad, area, score));

                bool Included(int k) => gray[k] >= light && chroma[k] <= saturation;
                void Enqueue(int k)
                {
                    if (visited[k] || !Included(k)) return;
                    visited[k] = true;
                    queue[tail++] = k;
                }
            }
        }

        if (candidates.Count == 0) return DocumentEdgeProposal.Detect(source, token);
        var best = candidates.MaxBy(c => c.Score)!;
        // Threshold variants of the same boundary are not competing documents.
        // Reject another separate, similarly sized credible sheet rather than guessing.
        if (candidates.Any(c => c.Area > best.Area * .35 && !SameBoundary(best.Quad, c.Quad)
            && !ContainsCenter(best.Quad, c.Quad) && !ContainsCenter(c.Quad, best.Quad)))
            return null;
        return best.Quad;
    }

    private sealed record BoundaryCandidate(DocumentQuad Quad, double Area, double Score);

    private static double Cross((int X, int Y) a, (int X, int Y) b, (int X, int Y) c) =>
        (double)(b.X - a.X) * (c.Y - a.Y) - (double)(b.Y - a.Y) * (c.X - a.X);

    private static List<(int X, int Y)> ConvexHull(List<(int X, int Y)> points)
    {
        var sorted = points.OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        var hull = new List<(int X, int Y)>();
        foreach (var p in sorted)
        {
            while (hull.Count >= 2 && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }
        var lower = hull.Count;
        for (var i = sorted.Length - 2; i >= 0; i--)
        {
            var p = sorted[i];
            while (hull.Count > lower && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
            hull.Add(p);
        }
        if (hull.Count > 1) hull.RemoveAt(hull.Count - 1);
        return hull;
    }

    private static double PolygonArea(List<(int X, int Y)> points)
    {
        double sum = 0;
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[i]; var b = points[(i + 1) % points.Count];
            sum += (double)a.X * b.Y - (double)b.X * a.Y;
        }
        return Math.Abs(sum) / 2;
    }

    private static DocumentPoint[] Corners(DocumentQuad q) =>
        [q.TopLeft, q.TopRight, q.BottomRight, q.BottomLeft];

    private static bool SameBoundary(DocumentQuad a, DocumentQuad b) =>
        Corners(a).Zip(Corners(b)).All(pair =>
            Math.Abs(pair.First.X - pair.Second.X) < .065 && Math.Abs(pair.First.Y - pair.Second.Y) < .065);

    private static bool ContainsCenter(DocumentQuad outer, DocumentQuad inner)
    {
        var p = Corners(outer);
        var q = Corners(inner);
        var x = q.Average(v => v.X);
        var y = q.Average(v => v.Y);
        for (var i = 0; i < 4; i++)
        {
            var a = p[i]; var b = p[(i + 1) % 4];
            if ((b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X) < 0) return false;
        }
        return true;
    }

    private static double BoundaryContrast(DocumentQuad quad, PixelBuffer image)
    {
        var p = Corners(quad);
        var w = image.Width;
        var h = image.Height;
        var ch = image.Channels;
        var distance = Math.Clamp(Math.Min(w, h) * .012, 2, 7);
        var sides = new double[4];
        for (var k = 0; k < 4; k++)
        {
            var a = p[k]; var b = p[(k + 1) % 4];
            var dx = (b.X - a.X) * (w - 1);
            var dy = (b.Y - a.Y) * (h - 1);
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1) return 0;
            var nx = -dy / length * distance;
            var ny = dx / length * distance;
            var samples = new List<double>(11);
            for (var i = 1; i <= 11; i++)
            {
                var t = i / 12.0;
                var x = a.X * (w - 1) + dx * t;
                var y = a.Y * (h - 1) + dy * t;
                var ix = (int)Math.Round(x + nx); var iy = (int)Math.Round(y + ny);
                var ox = (int)Math.Round(x - nx); var oy = (int)Math.Round(y - ny);
                if (ix < 0 || ix >= w || iy < 0 || iy >= h || ox < 0 || ox >= w || oy < 0 || oy >= h) continue;
                var inside = (iy * w + ix) * ch;
                var outside = (oy * w + ox) * ch;
                double diff = 0;
                for (var c = 0; c < ch; c++) diff += Math.Abs(image.Data[inside + c] - image.Data[outside + c]);
                samples.Add(diff / ch);
            }
            if (samples.Count < 6) return 0;
            samples.Sort();
            sides[k] = samples[samples.Count / 2];
        }
        // A convincing edge must be present on all four sides; don't crop based on a bright patch.
        return sides.Min() < 15 ? 0 : sides.Average();
    }

    public static PixelBuffer Rectify(PixelBuffer source, DocumentQuad quad, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!quad.IsValid) throw new ArgumentException("Invalid document corners.", nameof(quad));
        // Map the output unit rectangle to the source quadrilateral with a projective transform.
        var a = quad.TopLeft;
        var b = quad.TopRight;
        var c = quad.BottomRight;
        var d = quad.BottomLeft;
        double dx1 = b.X - c.X, dx2 = d.X - c.X, dx3 = a.X - b.X + c.X - d.X;
        double dy1 = b.Y - c.Y, dy2 = d.Y - c.Y, dy3 = a.Y - b.Y + c.Y - d.Y;
        var den = dx1 * dy2 - dx2 * dy1;
        if (Math.Abs(den) < 1e-9) throw new ArgumentException("Degenerate document corners.", nameof(quad));
        var g = (dx3 * dy2 - dx2 * dy3) / den;
        var h = (dx1 * dy3 - dx3 * dy1) / den;
        if (1 + g <= 0 || 1 + h <= 0 || 1 + g + h <= 0)
            throw new ArgumentException("Invalid perspective mapping.", nameof(quad));
        var ax = b.X - a.X + g * b.X;
        var bx = d.X - a.X + h * d.X;
        var ay = b.Y - a.Y + g * b.Y;
        var by = d.Y - a.Y + h * d.Y;

        double Distance(DocumentPoint p, DocumentPoint r) => Math.Sqrt(
            Math.Pow((p.X - r.X) * (source.Width - 1), 2) + Math.Pow((p.Y - r.Y) * (source.Height - 1), 2));
        var width = Math.Max(2, (int)Math.Round(Math.Max(Distance(a, b), Distance(d, c))) + 1);
        var height = Math.Max(2, (int)Math.Round(Math.Max(Distance(a, d), Distance(b, c))) + 1);
        if ((long)width * height > 60_000_000 || width > 32768 || height > 32768)
            throw new ArgumentException("Document output is too large.", nameof(quad));

        var channels = source.Channels;
        var result = new byte[checked(width * height * channels)];
        for (var y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            var v = (double)y / (height - 1);
            for (var x = 0; x < width; x++)
            {
                var u = (double)x / (width - 1);
                var z = g * u + h * v + 1;
                var sx = Math.Clamp((ax * u + bx * v + a.X) / z * (source.Width - 1), 0, source.Width - 1);
                var sy = Math.Clamp((ay * u + by * v + a.Y) / z * (source.Height - 1), 0, source.Height - 1);
                var x0 = (int)sx; var y0 = (int)sy;
                var x1 = Math.Min(x0 + 1, source.Width - 1); var y1 = Math.Min(y0 + 1, source.Height - 1);
                var fx = sx - x0; var fy = sy - y0;
                for (var k = 0; k < channels; k++)
                {
                    var top = source.Data[(y0 * source.Width + x0) * channels + k] * (1 - fx)
                        + source.Data[(y0 * source.Width + x1) * channels + k] * fx;
                    var bottom = source.Data[(y1 * source.Width + x0) * channels + k] * (1 - fx)
                        + source.Data[(y1 * source.Width + x1) * channels + k] * fx;
                    result[(y * width + x) * channels + k] = (byte)Math.Clamp(Math.Round(top * (1 - fy) + bottom * fy), 0, 255);
                }
            }
        }
        return new PixelBuffer(result, width, height, channels);
    }
}
