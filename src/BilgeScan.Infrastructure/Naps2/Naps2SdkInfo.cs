using System.Reflection;
using NAPS2.Scan;

namespace BilgeScan.Infrastructure.Naps2;

/// <summary>
/// Dağıtılan NAPS2.Sdk sürümü hakkında gerçek bilgiler (Hakkında ekranı ve LGPL kaynak bağlantısı için).
/// Real information about the shipped NAPS2.Sdk (About screen and LGPL source link).
/// </summary>
public static class Naps2SdkInfo
{
    public const string License = "LGPL-2.1-or-later";
    public const string RepositoryUrl = "https://github.com/cyanfish/naps2";

    /// <summary>NuGet paket sürümü (derleme sırasında Directory.Packages.props'tan gömülür).</summary>
    public static string PackageVersion { get; } =
        typeof(Naps2SdkInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "Naps2SdkPackageVersion")?.Value ?? "unknown";

    /// <summary>
    /// SDK derlemesinin kaynak kod commit'i (InformationalVersion içindeki "+hash" kısmı).
    /// LGPL gereği karşılık gelen kaynak koda bağlantı vermek için kullanılır.
    /// Source commit of the SDK binary, used to link the corresponding LGPL source.
    /// </summary>
    public static string? SourceCommit { get; } = ReadSourceCommit();

    public static string SourceUrl =>
        SourceCommit is null ? RepositoryUrl : $"{RepositoryUrl}/tree/{SourceCommit}";

    private static string? ReadSourceCommit()
    {
        var info = typeof(ScanController).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var plus = info?.IndexOf('+', StringComparison.Ordinal) ?? -1;
        return plus >= 0 ? info![(plus + 1)..] : null;
    }
}
