using Microsoft.Win32;
using BilgeScan.App.Services;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.Tests.Documents;

public sealed class WindowsQuickRegistrationTests
{
    [Fact]
    public void Opt_in_classic_verb_does_not_change_defaults_and_can_be_removed()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = @"Software\PIA\BilgeScanTest\" + Guid.NewGuid().ToString("N");
        const string exe = @"C:\Program Files\Bilge Scan\current\BilgeScan.exe";
        try
        {
            using var classes = Registry.CurrentUser.CreateSubKey(path);
            using (var pdf = classes.CreateSubKey(".pdf")) pdf.SetValue("", "Other.Reader");
            WindowsQuickRegistration.Set(classes, exe, true, "Bilge Quick Actions");
            WindowsQuickRegistration.Set(classes, exe, true, "Bilge Quick Actions");
            foreach (var extension in QuickFileProcessor.Extensions)
            {
                using var key = classes.OpenSubKey(WindowsQuickRegistration.Key(extension));
                using var command = key!.OpenSubKey("command");
                Assert.Equal(WindowsQuickRegistration.Command(exe), command!.GetValue(""));
                Assert.Equal("Single", key.GetValue("MultiSelectModel"));
            }
            WindowsQuickRegistration.Set(classes, @"D:\Other\BilgeScan.exe", false, "");
            using (var still = classes.OpenSubKey(WindowsQuickRegistration.Key(".jfif"))) Assert.NotNull(still);
            WindowsQuickRegistration.Set(classes, exe, false, "");
            foreach (var extension in QuickFileProcessor.Extensions)
                Assert.Null(classes.OpenSubKey(WindowsQuickRegistration.Key(extension)));
            using var original = classes.OpenSubKey(".pdf");
            Assert.Equal("Other.Reader", original!.GetValue(""));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, false); }
    }
}
