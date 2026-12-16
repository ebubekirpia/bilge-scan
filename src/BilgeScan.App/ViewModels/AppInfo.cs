namespace BilgeScan.App.ViewModels;

/// <summary>
/// Hakkında ve Ayarlar ekranlarında gösterilen gerçek ortam bilgileri.
/// Real environment facts shown in the About and Settings screens.
/// </summary>
public sealed record AppInfo(
    string Version,
    string Runtime,
    string Naps2SdkVersion,
    string Naps2SdkLicense,
    string Naps2SourceUrl,
    string SettingsFilePath,
    string? ThirdPartyNoticesPath)
{
    public const string Developer = "PİA Teknoloji";
    public const string ProductName = "Bilge Scan";
}
