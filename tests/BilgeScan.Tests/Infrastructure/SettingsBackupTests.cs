using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Infrastructure.Settings;

namespace BilgeScan.Tests.Infrastructure;

public class SettingsBackupTests
{
    [Fact]
    public async Task Roundtrip_preserves_profiles_and_preferences_but_not_local_update_intent()
    {
        var folder = Path.Combine(Path.GetTempPath(), "bilge-backup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var target = Path.Combine(folder, "backup.json");
            var id = Guid.NewGuid();
            var original = AppSettings.Default with
            {
                DisplayName = "Çağlar",
                Theme = ThemePreference.Dark,
                LastSaveFolder = "private-path",
                LastImportFolder = "private-import",
                ScanProfiles = [new ScanProfile
                {
                    Id = id, Name = "Kimlik", Favorite = true,
                    Scan = new ScanSettings { Dpi = 600 },
                    Autosave = new AutosaveOptions { Enabled = true, Folder = folder },
                }],
                LastScanSettings = new ScanSettings { Dpi = 600 },
                Shortcuts = new Dictionary<string, string> { ["Scan"] = "Ctrl+Shift+S" },
                InstallChoice = UpdateInstallChoice.OnExit,
                InstallChoiceVersion = "old",
            };
            await SettingsBackup.ExportAsync(target, original, TestContext.Current.CancellationToken);
            var backup = SettingsBackup.Read(target);
            Assert.Null(backup.Settings.LastSaveFolder);
            Assert.Null(backup.Settings.LastImportFolder);
            var current = AppSettings.Default with { AutoCheckForUpdates = false, LastSaveFolder = "local" };
            var restored = backup.RestoreOnto(current, PlatformKind.Windows, new ScanSettings { DeviceId = "local-device" });
            Assert.Equal("Çağlar", restored.DisplayName);
            Assert.Equal(ThemePreference.Dark, restored.Theme);
            var profile = Assert.Single(restored.ScanProfiles);
            Assert.Equal(id, profile.Id);
            Assert.True(profile.Favorite);
            Assert.Equal(600, profile.Scan.Dpi);
            Assert.False(profile.Autosave.Enabled);
            Assert.Equal(folder, profile.Autosave.Folder);
            Assert.Equal("local-device", restored.LastScanSettings!.DeviceId);
            Assert.Equal(600, restored.LastScanSettings.Dpi);
            Assert.Equal("local", restored.LastSaveFolder);
            Assert.False(restored.AutoCheckForUpdates);
            Assert.Equal(UpdateInstallChoice.None, restored.InstallChoice);
            Assert.Null(restored.LastScanProfileId);
            Assert.Equal("Ctrl+Shift+S", restored.Shortcuts!["Scan"]);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"format\":\"bilgescan-settings-backup\",\"version\":1,\"settings\":{}}")]
    [InlineData("{\"format\":\"bilgescan-settings-backup\",\"version\":2,\"settings\":{\"schemaVersion\":1,\"scanProfiles\":[]}}")]
    public void Invalid_or_future_backup_is_rejected(string json)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            Assert.Throws<InvalidDataException>(() => SettingsBackup.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
