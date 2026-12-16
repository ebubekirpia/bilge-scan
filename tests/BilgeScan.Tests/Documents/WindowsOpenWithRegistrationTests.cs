using Microsoft.Win32;
using BilgeScan.App.Services;

namespace BilgeScan.Tests.Documents;

public sealed class WindowsOpenWithRegistrationTests
{
    [Fact]
    public void Register_and_remove_touch_only_our_alternate_handlers()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = @"Software\PIA\BilgeScanTest\" + Guid.NewGuid().ToString("N");
        using var root = Registry.CurrentUser;
        const string exe = @"C:\Program Files\Bilge Scan\current\BilgeScan.exe";
        try
        {
            using var classes = root.CreateSubKey(path);
            using (var pdf = classes.CreateSubKey(".pdf"))
            {
                pdf.SetValue("", "Other.Reader");
                using var other = pdf.CreateSubKey("OpenWithProgids");
                other.SetValue("Other.Reader", "");
            }
            WindowsOpenWithRegistration.Register(classes, exe);
            WindowsOpenWithRegistration.Register(classes, exe);
            foreach (var extension in WindowsFileAssociation.SupportedExtensions)
            {
                var id = WindowsOpenWithRegistration.ProgId(extension);
                using var open = classes.OpenSubKey(id + @"\shell\open\command");
                Assert.Equal(WindowsFileAssociation.BuildOpenCommand(exe), open!.GetValue(""));
                using var alternate = classes.OpenSubKey(extension + @"\OpenWithProgids");
                Assert.Contains(id, alternate!.GetValueNames());
            }
            // Wrong installation must not remove or overwrite the original registration.
            WindowsOpenWithRegistration.Unregister(classes, @"D:\Other\BilgeScan.exe");
            Assert.Throws<InvalidOperationException>(() => { if (OperatingSystem.IsWindows()) WindowsOpenWithRegistration.Register(classes, @"D:\Other\BilgeScan.exe"); });
            WindowsOpenWithRegistration.Unregister(classes, exe);
            WindowsOpenWithRegistration.Unregister(classes, exe);
            using var remaining = classes.OpenSubKey(".pdf");
            Assert.Equal("Other.Reader", remaining!.GetValue(""));
            using var others = remaining.OpenSubKey("OpenWithProgids");
            Assert.Contains("Other.Reader", others!.GetValueNames());
            foreach (var extension in WindowsFileAssociation.SupportedExtensions)
            {
                var id = WindowsOpenWithRegistration.ProgId(extension);
                Assert.Null(classes.OpenSubKey(id));
                using var alternate = classes.OpenSubKey(extension + @"\OpenWithProgids");
                Assert.DoesNotContain(id, alternate!.GetValueNames());
            }
        }
        finally
        {
            root.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }
}
