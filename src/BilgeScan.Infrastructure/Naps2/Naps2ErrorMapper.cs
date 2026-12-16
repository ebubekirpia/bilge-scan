using BilgeScan.Core.Scanning;
using NAPS2.Scan.Exceptions;

namespace BilgeScan.Infrastructure.Naps2;

/// <summary>
/// NAPS2.Sdk ve dosya sistemi hatalarını kullanıcıya anlatılabilir <see cref="ScanErrorKind"/> türlerine çevirir.
/// Maps NAPS2.Sdk and file-system exceptions to user-facing error kinds.
/// </summary>
public static class Naps2ErrorMapper
{
    public static ScanErrorKind Map(Exception exception) => exception switch
    {
        ScanFailedException failed => failed.Kind,
        OperationCanceledException => ScanErrorKind.Cancelled,
        DeviceFeederEmptyException => ScanErrorKind.FeederEmpty,
        DevicePaperJamException => ScanErrorKind.PaperJam,
        DeviceCoverOpenException => ScanErrorKind.CoverOpen,
        DeviceBusyException or DeviceWarmingUpException => ScanErrorKind.DeviceBusy,
        DeviceOfflineException or DeviceNotFoundException or DeviceCommunicationException => ScanErrorKind.DeviceOffline,
        DriverNotSupportedException => ScanErrorKind.DriverError,
        ScanDriverException => ScanErrorKind.DriverError,
        IOException or UnauthorizedAccessException => ScanErrorKind.StorageError,
        ArgumentException or NotSupportedException => ScanErrorKind.UnsupportedSetting,
        _ => ScanErrorKind.Unknown,
    };

    public static ScanFailedException ToScanFailed(Exception exception) =>
        exception as ScanFailedException ?? new ScanFailedException(Map(exception), exception);
}
