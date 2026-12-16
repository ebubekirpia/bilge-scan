namespace BilgeScan.Core.Documents;

public enum PrivacyMode { Blur, Pixelate, Mask }

/// <summary>Normalized coordinates on the unrotated source raster. Mask is the only secure redaction mode.</summary>
public sealed record PrivacyRegion(PrivacyMode Mode, double Left, double Top, double Right, double Bottom)
{
    public bool IsValid => Enum.IsDefined(Mode) &&
        double.IsFinite(Left) && double.IsFinite(Top) && double.IsFinite(Right) && double.IsFinite(Bottom) &&
        Left >= 0 && Top >= 0 && Right <= 1 && Bottom <= 1 && Right > Left && Bottom > Top;
}
