using BilgeScan.Core.Scanning;
using Xunit;

namespace BilgeScan.Tests.Scanning;

public sealed class ScanDiscoveryOptionsTests
{
    [Theory]
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Escl_disable_switch_is_only_set_by_explicit_values(string? value, bool expected) =>
        Assert.Equal(expected, ScanDiscoveryOptions.IsEsclDisabled(value));

    [Fact]
    public void Local_drivers_are_never_filtered_by_the_switch()
    {
        var old = Environment.GetEnvironmentVariable(ScanDiscoveryOptions.DisableEsclVariable);
        try
        {
            Environment.SetEnvironmentVariable(ScanDiscoveryOptions.DisableEsclVariable, "1");
            Assert.True(ScanDiscoveryOptions.IsDriverEnabled(ScanDriverKind.Wia));
            Assert.True(ScanDiscoveryOptions.IsDriverEnabled(ScanDriverKind.Twain));
            Assert.False(ScanDiscoveryOptions.IsDriverEnabled(ScanDriverKind.Escl));
            Environment.SetEnvironmentVariable(ScanDiscoveryOptions.DisableEsclVariable, null);
            Assert.True(ScanDiscoveryOptions.IsDriverEnabled(ScanDriverKind.Escl));
        }
        finally
        {
            Environment.SetEnvironmentVariable(ScanDiscoveryOptions.DisableEsclVariable, old);
        }
    }
}
