namespace BilgeScan.Core.Scanning;

/// <summary>Tarayıcı durumu / scanner status shown to the user.</summary>
public enum ScannerStatus
{
    /// <summary>
    /// Bu sürümde tarayıcı bağlantısı yok (P002 öncesi). Hiçbir cihaz "hazır" gösterilmez.
    /// No scanner integration in this build (before P002). No device is ever shown as ready.
    /// </summary>
    NotAvailable,

    Searching,

    Ready,

    NotFound,

    Busy,

    Scanning,
}

/// <summary>
/// Arayüzde gösterilen tarayıcı durumu. Cihaz adı ve ilerleme YALNIZCA gerçek tarayıcı hizmetinden gelir.
/// Scanner state for the UI. Device name and progress come ONLY from the real scanner service.
/// </summary>
public sealed record ScannerState(ScannerStatus Status, string? DeviceName = null, int PageNumber = 0, double PageFraction = 0)
{
    public static ScannerState NotAvailable { get; } = new(ScannerStatus.NotAvailable);

    /// <summary>Gerçek bir cihaz biliniyor mu? / Is a real device known?</summary>
    public bool HasDevice => Status is ScannerStatus.Ready or ScannerStatus.Busy or ScannerStatus.Scanning
                             && !string.IsNullOrWhiteSpace(DeviceName);

    public bool IsScanning => Status == ScannerStatus.Scanning;
}
