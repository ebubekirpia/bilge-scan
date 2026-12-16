using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace BilgeScan.App.Services;

// Opt-in, per-user alternate handlers only. Never write extension defaults or UserChoice.
[SupportedOSPlatform("windows")]
internal static class WindowsOpenWithRegistration
{
    internal static string ProgId(string extension) => "PIA.BilgeScan" + extension.ToLowerInvariant();

    internal static void Register(RegistryKey classes, string exePath)
    {
        var command = WindowsFileAssociation.BuildOpenCommand(exePath);
        // Preflight all owned names before writing anything.
        foreach (var extension in WindowsFileAssociation.SupportedExtensions)
        {
            using var existing = classes.OpenSubKey(ProgId(extension));
            if (existing is not null && !Owns(existing, command))
                throw new InvalidOperationException("An existing registration belongs to a different installation.");
        }

        foreach (var extension in WindowsFileAssociation.SupportedExtensions)
        {
            var id = ProgId(extension);
            using var key = classes.CreateSubKey(id);
            key.SetValue("", "BILGE Scan " + extension.ToUpperInvariant().TrimStart('.') + " document");
            key.SetValue("PIAOwner", "BilgeScan");
            using (var icon = key.CreateSubKey("DefaultIcon"))
                icon.SetValue("", WindowsFileAssociation.QuoteArgument(exePath) + ",0");
            using (var app = key.CreateSubKey("Application"))
                app.SetValue("ApplicationName", "BILGE Scan");
            using (var open = key.CreateSubKey(@"shell\open\command"))
                open.SetValue("", command);
            using var alternate = classes.CreateSubKey(extension + @"\OpenWithProgids");
            alternate.SetValue(id, Array.Empty<byte>(), RegistryValueKind.None);
        }
    }

    internal static void Unregister(RegistryKey classes, string exePath)
    {
        var command = WindowsFileAssociation.BuildOpenCommand(exePath);
        foreach (var extension in WindowsFileAssociation.SupportedExtensions)
        {
            var id = ProgId(extension);
            using (var existing = classes.OpenSubKey(id))
                if (existing is null || !Owns(existing, command))
                    continue;
            using (var alternate = classes.OpenSubKey(extension + @"\OpenWithProgids", writable: true))
                alternate?.DeleteValue(id, throwOnMissingValue: false);
            classes.DeleteSubKeyTree(id, throwOnMissingSubKey: false);
        }
    }

    private static bool Owns(RegistryKey key, string command)
    {
        using var open = key.OpenSubKey(@"shell\open\command");
        return Equals(key.GetValue("PIAOwner"), "BilgeScan")
            && string.Equals(open?.GetValue("") as string, command, StringComparison.OrdinalIgnoreCase);
    }

    internal static string? InstalledExecutable()
    {
        var dir = new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        if (!dir.Name.Equals("current", StringComparison.OrdinalIgnoreCase) || dir.Parent is not { } root ||
            !File.Exists(Path.Combine(root.FullName, "Update.exe")) ||
            BilgeScan.Infrastructure.AppPaths.Detect().IsPortable)
            return null;
        var exe = Path.Combine(dir.FullName, "BilgeScan.exe");
        return File.Exists(exe) ? exe : null;
    }

    internal static void SetCurrentUser(bool register)
    {
        var exe = InstalledExecutable() ?? throw new InvalidOperationException("Installed Windows copy required.");
        using var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes");
        if (register) Register(classes, exe);
        else Unregister(classes, exe);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    internal static void CleanupOnUninstall()
    {
        // Best effort; never block the uninstaller or touch unrelated/default handlers.
        try { if (InstalledExecutable() is not null) SetCurrentUser(false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException) { }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
}
