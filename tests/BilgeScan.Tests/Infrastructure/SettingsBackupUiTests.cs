using Avalonia.Headless.XUnit;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Infrastructure.Settings;
using BilgeScan.App.ViewModels;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Infrastructure;

public class SettingsBackupUiTests
{
    [AvaloniaFact]
    public async Task Backup_can_be_exported_and_restored_only_after_explicit_confirmation()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, saved) = TestHelpers.CreateViewModel(new AppSettings
        {
            HasCompletedOnboarding = true,
            ScanProfiles = [new ScanProfile { Name = "Existing" }],
        }, documents: fake.Services);
        var path = Path.Combine(Path.GetTempPath(), "bilge-backup-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            vm.OpenSettingsCommand.Execute(null);
            Assert.True(vm.ExportSettingsBackupCommand.CanExecute(null));
            fake.Dialogs.SaveAnswers.Enqueue(path);
            await vm.ExportSettingsBackupCommand.ExecuteAsync(null);
            Assert.Equal("Existing", Assert.Single(SettingsBackup.Read(path).Settings.ScanProfiles).Name);
            var incoming = new AppSettings
            {
                Theme = ThemePreference.Dark,
                ScanProfiles = [new ScanProfile
                {
                    Name = "Imported",
                    Autosave = new AutosaveOptions { Enabled = true, Folder = Path.GetTempPath() },
                }],
            };
            await SettingsBackup.ExportAsync(path, incoming, TestContext.Current.CancellationToken);
            fake.Dialogs.OpenAnswer = [path];
            await vm.OpenSettingsBackupCommand.ExecuteAsync(null);
            Assert.True(vm.IsBackupRestorePending);
            Assert.Equal("Existing", Assert.Single(vm.SavedProfiles).Name);
            vm.CancelSettingsBackupRestoreCommand.Execute(null);
            Assert.Equal("Existing", Assert.Single(vm.SavedProfiles).Name);
            await vm.OpenSettingsBackupCommand.ExecuteAsync(null);
            vm.RestoreSettingsBackupCommand.Execute(null);
            Assert.False(vm.IsBackupRestorePending);
            Assert.Equal("Imported", Assert.Single(vm.SavedProfiles).Name);
            Assert.False(vm.SavedProfiles[0].Autosave.Enabled);
            Assert.Equal(ThemePreference.Dark, vm.Settings.Theme);
            Assert.Equal("Imported", Assert.Single(saved[^1].ScanProfiles).Name);
        }
        finally
        {
            vm.Dispose();
            File.Delete(path);
            TestHelpers.ResetGlobals();
        }
    }

    [AvaloniaFact]
    public async Task Invalid_backup_is_reported_without_changing_current_profiles()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeDocumentServices();
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings
        {
            HasCompletedOnboarding = true,
            ScanProfiles = [new ScanProfile { Name = "Keep" }],
        }, documents: fake.Services);
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{}");
            fake.Dialogs.OpenAnswer = [path];
            vm.OpenSettingsCommand.Execute(null);
            await vm.OpenSettingsBackupCommand.ExecuteAsync(null);
            Assert.False(vm.IsBackupRestorePending);
            Assert.NotNull(vm.SettingsBackupMessage);
            Assert.Equal("Keep", Assert.Single(vm.SavedProfiles).Name);
            vm.RestoreSettingsBackupCommand.Execute(null);
            Assert.Equal("Keep", Assert.Single(vm.SavedProfiles).Name);
        }
        finally
        {
            vm.Dispose();
            File.Delete(path);
            TestHelpers.ResetGlobals();
        }
    }

    [AvaloniaFact]
    public void About_category_reuses_existing_detailed_about_dialog()
    {
        var (vm, _) = TestHelpers.CreateViewModel();
        try
        {
            vm.OpenSettingsCommand.Execute(null);
            vm.SelectedSettingsCategoryOption = vm.SettingsCategoryOptions.Single(o => Equals(o.Value, SettingsCategory.About));
            Assert.True(vm.IsAboutCategorySelected);
            Assert.False(vm.IsGeneralCategorySelected);
            vm.OpenAboutCommand.Execute(null);
            Assert.True(vm.IsAboutOpen);
            Assert.False(vm.IsSettingsOpen);
        }
        finally
        {
            vm.Dispose();
        }
    }
}
