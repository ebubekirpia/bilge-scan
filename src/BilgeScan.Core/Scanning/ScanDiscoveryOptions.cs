namespace BilgeScan.Core.Scanning;

/// <summary>
/// Tarayıcı keşfi seçenekleri. <c>BILGESCAN_DISABLE_ESCL=1</c> yalnızca otomatik ölçüm/test içindir:
/// eSCL (ağ) keşfini atlar; WIA ve TWAIN etkilenmez. Normal kullanımda ayar yoktur, davranış değişmez.
/// Discovery options. BILGESCAN_DISABLE_ESCL=1 is for automated measurement/testing only: it skips eSCL (network)
/// discovery so a freshly started test copy does not trigger a firewall prompt; WIA and TWAIN are unaffected.
/// </summary>
public static class ScanDiscoveryOptions
{
    public const string DisableEsclVariable = "BILGESCAN_DISABLE_ESCL";

    public static bool IsDriverEnabled(ScanDriverKind driver) =>
        driver != ScanDriverKind.Escl || !IsEsclDisabled(Environment.GetEnvironmentVariable(DisableEsclVariable));

    public static bool IsEsclDisabled(string? value) =>
        value is not null && (value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase));
}
