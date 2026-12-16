namespace BilgeScan.Core.Documents;

/// <summary>Normalized source image coordinates, independent of preview resolution.</summary>
public readonly record struct DocumentPoint(double X, double Y);

/// <summary>Four corners in clockwise order, starting at the upper left.</summary>
public sealed record DocumentQuad(DocumentPoint TopLeft, DocumentPoint TopRight, DocumentPoint BottomRight, DocumentPoint BottomLeft)
{
    public bool IsValid
    {
        get
        {
            DocumentPoint[] p = [TopLeft, TopRight, BottomRight, BottomLeft];
            if (p.Any(v => !double.IsFinite(v.X) || !double.IsFinite(v.Y) || v.X < 0 || v.X > 1 || v.Y < 0 || v.Y > 1))
                return false;
            double area = 0;
            for (var i = 0; i < 4; i++)
            {
                var a = p[i];
                var b = p[(i + 1) % 4];
                var c = p[(i + 2) % 4];
                var cross = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
                if (cross < 0.001 || Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) < 0.0025)
                    return false;
                area += a.X * b.Y - a.Y * b.X;
            }
            return area > 0.02;
        }
    }
}
