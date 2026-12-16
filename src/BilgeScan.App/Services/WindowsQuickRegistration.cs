using System.Runtime.Versioning;
using Microsoft.Win32;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.App.Services;

[SupportedOSPlatform("windows")]
internal static class WindowsQuickRegistration
{
    internal static string Key(string extension) => @"SystemFileAssociations\" + extension + @"\shell\PIA.BilgeScan.Quick";
    internal static string Command(string exe) => WindowsFileAssociation.QuoteArgument(exe) + " --quick \"%1\"";

    internal static void Set(RegistryKey classes, string exe, bool enabled, string label)
    {
        var command = Command(exe);
        bool Owned(RegistryKey key)
        {
            using var sub = key.OpenSubKey("command");
            return Equals(key.GetValue("PIAOwner"), "BilgeScan") &&
                string.Equals(sub?.GetValue("") as string, command, StringComparison.OrdinalIgnoreCase);
        }
        if (enabled)
            foreach (var extension in QuickFileProcessor.Extensions)
            {
                using var existing = classes.OpenSubKey(Key(extension));
                if (existing is not null && !Owned(existing))
                    throw new InvalidOperationException("Different registration.");
            }
        foreach (var extension in QuickFileProcessor.Extensions)
        {
            var name = Key(extension);
            if (enabled)
            {
                using var key = classes.CreateSubKey(name);
                key.SetValue("", label);
                key.SetValue("PIAOwner", "BilgeScan");
                key.SetValue("Icon", WindowsFileAssociation.QuoteArgument(exe) + ",0");
                key.SetValue("MultiSelectModel", "Single");
                using var sub = key.CreateSubKey("command");
                sub.SetValue("", command);
            }
            else
            {
                using (var key = classes.OpenSubKey(name))
                    if (key is null || !Owned(key)) continue;
                classes.DeleteSubKeyTree(name, false);
            }
        }
    }

    internal static void SetCurrentUser(bool enabled, string label)
    {
        var exe = WindowsOpenWithRegistration.InstalledExecutable() ?? throw new InvalidOperationException("Installed copy required.");
        using var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
        Set(classes, exe, enabled, label);
        Notify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    internal static void CleanupOnUninstall()
    {
        try { if (WindowsOpenWithRegistration.InstalledExecutable() is not null) SetCurrentUser(false, ""); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException) { }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", EntryPoint = "SHChangeNotify")]
    private static extern void Notify(uint eventId, uint flags, IntPtr first, IntPtr second);
}
