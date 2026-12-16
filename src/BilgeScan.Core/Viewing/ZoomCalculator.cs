namespace BilgeScan.Core.Viewing;

/// <summary>Önizleme yakınlaştırma modu / preview zoom mode.</summary>
public enum ZoomMode
{
    FitPage,
    FitWidth,
    Custom,
}

/// <summary>
/// Belge önizlemesi için saf yakınlaştırma hesapları (UI'dan bağımsız, test edilebilir).
/// 1.0 ölçek = görüntünün bir pikseli ekranda bir cihazdan bağımsız piksele (DIP) karşılık gelir.
/// Pure zoom maths for the preview. Scale 1.0 = one image pixel per device-independent pixel.
/// </summary>
public static class ZoomCalculator
{
    public const double MinScale = 0.05;
    public const double MaxScale = 8.0;

    /// <summary>Sayfanın çevresinde bırakılan boşluk (DIP) / margin around the page.</summary>
    public const double PageMargin = 24;

    public static IReadOnlyList<double> Steps { get; } =
        [0.05, 0.1, 0.125, 0.25, 0.33, 0.5, 0.67, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0, 4.0, 6.0, 8.0];

    public static double FitPage(double imageWidth, double imageHeight, double viewportWidth, double viewportHeight)
    {
        if (!IsPositive(imageWidth, imageHeight) || !IsPositive(viewportWidth, viewportHeight))
        {
            return 1.0;
        }

        var w = Math.Max(1, viewportWidth - (2 * PageMargin));
        var h = Math.Max(1, viewportHeight - (2 * PageMargin));
        return Clamp(Math.Min(w / imageWidth, h / imageHeight));
    }

    public static double FitWidth(double imageWidth, double viewportWidth)
    {
        if (!IsPositive(imageWidth, 1) || !IsPositive(viewportWidth, 1))
        {
            return 1.0;
        }

        return Clamp(Math.Max(1, viewportWidth - (2 * PageMargin)) / imageWidth);
    }

    /// <summary>Mevcut ölçekten büyük ilk adım / next larger step.</summary>
    public static double ZoomIn(double current)
    {
        foreach (var step in Steps)
        {
            if (step > current + 1e-6)
            {
                return step;
            }
        }

        return MaxScale;
    }

    /// <summary>Mevcut ölçekten küçük ilk adım / next smaller step.</summary>
    public static double ZoomOut(double current)
    {
        for (var i = Steps.Count - 1; i >= 0; i--)
        {
            if (Steps[i] < current - 1e-6)
            {
                return Steps[i];
            }
        }

        return MinScale;
    }

    public static double Clamp(double scale) =>
        double.IsFinite(scale) ? Math.Clamp(scale, MinScale, MaxScale) : 1.0;

    private static bool IsPositive(double a, double b) =>
        double.IsFinite(a) && double.IsFinite(b) && a > 0 && b > 0;
}
