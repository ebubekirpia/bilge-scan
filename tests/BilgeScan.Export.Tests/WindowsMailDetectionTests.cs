using BilgeScan.Infrastructure.Export;

namespace BilgeScan.Export.Tests;

public sealed class WindowsMailDetectionTests
{
    [Theory]
    [InlineData("Microsoft Outlook", null, "mapi32.dll", true, true)]
    [InlineData("Microsoft Outlook", null, "mapi32.dll", false, false)]
    [InlineData("Microsoft Outlook", "0", "mapi32.dll", true, false)]
    [InlineData("Microsoft Outlook", null, null, true, false)]
    [InlineData("Thunderbird", "1", "mozMapi32.dll", false, true)]
    [InlineData("Thunderbird", null, "mozMapi32.dll", true, false)]
    [InlineData("Outlook (new)", null, "mapi32.dll", true, false)]
    [InlineData("Other", "1", null, false, false)]
    public void Registration_recognizes_classic_outlook_without_legacy_flag(
        string name, string? flag, string? dllPath, bool providerExists, bool expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows registry adapter");
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(expected, WindowsMapiEmailComposer.IsCompatibleRegistration(name, flag, dllPath, providerExists));
        }
    }

    [Fact]
    public void Owner_pc_detects_registered_outlook_without_opening_or_sending_mail()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows()
            && Environment.GetEnvironmentVariable("BILGESCAN_VERIFY_OWNER_OUTLOOK") == "1",
            "Opt-in owner PC registry check");
        if (OperatingSystem.IsWindows())
        {
            var client = new WindowsMapiEmailComposer(Path.GetTempPath()).DetectClient();
            Assert.NotNull(client);
            Assert.Equal("Microsoft Outlook", client.Name);
        }
    }
}
