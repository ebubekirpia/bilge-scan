using System.Text.Json;
using System.Text.Json.Serialization;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Infrastructure.Export;

namespace BilgeScan.Infrastructure.Settings;

/// <summary>Versioned, local settings backup. No scanned documents, update state, or recent file locations.</summary>
public sealed record SettingsBackup
{
    public const string FormatId = "bilgescan-settings-backup";
    public required string Format { get; init; }
    public required int Version { get; init; }
    public required AppSettings Settings { get; init; }

    public static Task ExportAsync(string path, AppSettings settings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var backup = new SettingsBackup
        {
            Format = FormatId,
            Version = 1,
            Settings = settings with
            {
                LastSaveFolder = null,
                LastImportFolder = null,
                AutoCheckForUpdates = false,
                UpdateChannel = Core.Updates.UpdateChannelPreference.Automatic,
                InstallUpdatesOnExit = false,
                InstallChoice = UpdateInstallChoice.None,
                InstallChoiceVersion = null,
            },
        };
        var json = JsonSerializer.Serialize(backup, SettingsJsonContext.Default.SettingsBackup);
        return SafeFileWriter.WriteAsync(path, temp => File.WriteAllTextAsync(temp, json, ct),
            temp => { _ = Read(temp); }, ct);
    }

    public static SettingsBackup Read(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > 2 * 1024 * 1024)
        {
            throw new InvalidDataException("Settings backup is too large.");
        }

        var json = File.ReadAllText(path);
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("settings", out var settings)
            || settings.ValueKind != JsonValueKind.Object
            || !settings.TryGetProperty("schemaVersion", out var schema)
            || !schema.TryGetInt32(out var version)
            || version != AppSettings.CurrentSchemaVersion
            || !settings.TryGetProperty("scanProfiles", out var profiles)
            || profiles.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Not a supported settings snapshot.");
        }

        var backup = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.SettingsBackup);
        if (backup is null || backup.Format != FormatId || backup.Version != 1 || backup.Settings is null)
        {
            throw new InvalidDataException("Not a supported settings backup.");
        }

        return backup;
    }

    public AppSettings RestoreOnto(AppSettings current, PlatformKind platform, ScanSettings currentScan)
    {
        var imported = Settings.Normalize(platform);
        var profiles = new ScanProfileList(imported.ScanProfiles.Select(p => p with
        {
            Autosave = p.Autosave with { Enabled = false },
        }));
        // Preserve local device choice, recent folders and update decisions. Imported profiles do not arm autosave.
        return imported with
        {
            LastScanSettings = imported.LastScanSettings! with { Driver = currentScan.Driver, DeviceId = currentScan.DeviceId },
            ScanProfiles = profiles,
            LastScanProfileId = null,
            LastSaveFolder = current.LastSaveFolder,
            LastImportFolder = current.LastImportFolder,
            HasCompletedOnboarding = current.HasCompletedOnboarding,
            AutoCheckForUpdates = current.AutoCheckForUpdates,
            UpdateChannel = current.UpdateChannel,
            InstallUpdatesOnExit = current.InstallUpdatesOnExit,
            InstallChoice = current.InstallChoice,
            InstallChoiceVersion = current.InstallChoiceVersion,
        };
    }
}
