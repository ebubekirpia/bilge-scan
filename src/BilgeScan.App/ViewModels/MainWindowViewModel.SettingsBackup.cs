using System.Text.Json;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.Core.Documents;
using BilgeScan.Core.Settings;
using BilgeScan.Infrastructure.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BilgeScan.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private static readonly FileTypeChoice _backupType = new("BILGE Scan JSON", ["*.json"]);
    private SettingsBackup? _pendingSettingsBackup;
    private bool _restoringSettings;

    [ObservableProperty]
    private bool _isBackupRestorePending;

    [ObservableProperty]
    private string? _settingsBackupMessage;

    private bool CanUseSettingsBackup => IsSettingsOpen && !IsBusy && !IsScanInProgress && _documents?.Dialogs is not null;

    [RelayCommand(CanExecute = nameof(CanUseSettingsBackup))]
    private async Task ExportSettingsBackup()
    {
        if (!CanUseSettingsBackup)
        {
            return;
        }

        var loc = Localizer.Instance;
        var target = await _documents!.Dialogs!.PickSaveFileAsync(loc["Backup_Export"], "BilgeScan-backup.json",
            Settings.LastSaveFolder, [_backupType]).ConfigureAwait(true);
        if (target is null || !CanUseSettingsBackup)
        {
            return;
        }

        try
        {
            var full = Path.GetFullPath(target);
            var live = Path.GetFullPath(Info.SettingsFilePath);
            if (string.Equals(full, live, StringComparison.OrdinalIgnoreCase)
                || string.Equals(full, Path.Combine(Path.GetDirectoryName(live)!, JsonSettingsStore.UpdatePreferencesFileName),
                    StringComparison.OrdinalIgnoreCase))
            {
                SettingsBackupMessage = loc["Backup_Failed"];
                return;
            }

            await SettingsBackup.ExportAsync(target, Settings, CancellationToken.None).ConfigureAwait(true);
            SettingsBackupMessage = loc["Backup_Exported"];
        }
        catch (Exception ex) when (ex is ExportFailedException or IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        {
            SettingsBackupMessage = loc["Backup_Failed"];
        }
    }

    [RelayCommand(CanExecute = nameof(CanUseSettingsBackup))]
    private async Task OpenSettingsBackup()
    {
        if (!CanUseSettingsBackup)
        {
            return;
        }

        CancelSettingsBackupRestore();
        var loc = Localizer.Instance;
        var paths = await _documents!.Dialogs!.PickOpenFilesAsync(loc["Backup_Import"], Settings.LastSaveFolder, _backupType)
            .ConfigureAwait(true);
        if (paths.Count != 1 || !CanUseSettingsBackup)
        {
            return;
        }

        try
        {
            _pendingSettingsBackup = await Task.Run(() => SettingsBackup.Read(paths[0])).ConfigureAwait(true);
            if (!CanUseSettingsBackup)
            {
                CancelSettingsBackupRestore();
                return;
            }

            var normalized = _pendingSettingsBackup.Settings.Normalize(Platform);
            SettingsBackupMessage = loc.Format("Backup_Confirm_Format", SavedProfiles.Count, normalized.ScanProfiles.Count);
            IsBackupRestorePending = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or InvalidDataException)
        {
            CancelSettingsBackupRestore();
            SettingsBackupMessage = loc["Backup_Invalid"];
        }
    }

    [RelayCommand]
    private void CancelSettingsBackupRestore()
    {
        _pendingSettingsBackup = null;
        IsBackupRestorePending = false;
        SettingsBackupMessage = null;
    }

    [RelayCommand]
    private void RestoreSettingsBackup()
    {
        if (!CanUseSettingsBackup || !IsBackupRestorePending || _pendingSettingsBackup is not { } backup)
        {
            return;
        }

        var loc = Localizer.Instance;
        var restored = backup.RestoreOnto(Settings, Platform, ScanPanel.CurrentSettings);
        // Validate shortcut overrides through the existing map rather than inventing a new format.
        var map = new ShortcutMap();
        map.Load(restored.Shortcuts);
        map.PruneProfiles(restored.ScanProfiles.Select(p => p.Id));
        restored = restored with { Shortcuts = map.Export() };

        if (_saveRestoredSettings is not null)
        {
            if (!_saveRestoredSettings(restored))
            {
                SettingsBackupMessage = loc["Backup_Failed"];
                return;
            }
        }
        else
        {
            _saveSettings(restored);
        }

        _restoringSettings = true;
        _applyingProfile = true;
        try
        {
            InvalidateAutosaveIntent();
            CancelShortcutCapture();
            _settings = restored;
            SelectedSavedProfile = null;
            SavedProfiles.Clear();
            foreach (var profile in restored.ScanProfiles)
            {
                SavedProfiles.Add(profile);
            }

            IsProfileNameEditing = false;
            IsProfileDeleteArmed = false;
            AppShortcuts.Live.Load(restored.Shortcuts);
            RebuildProfileRows();
            OnPropertyChanged(nameof(HasSavedProfiles));
            OnPropertyChanged(nameof(CanAddProfile));
            NewProfileCommand.NotifyCanExecuteChanged();
            QuickAddProfileCommand.NotifyCanExecuteChanged();
            ScanPanel.Apply(restored.LastScanSettings!);
            Welcome.SyncScanSettings(ScanPanel.CurrentSettings);
            Welcome.DisplayName = restored.DisplayName;
            EditableDisplayName = restored.DisplayName;
            SelectedThemeOption = ThemeOptions.First(o => Equals(o.Value, restored.Theme));
            SelectedLanguageOption = LanguageOptions.First(o => Equals(o.Value, restored.Language));
            SelectedStartupOption = StartupOptions.First(o => Equals(o.Value, restored.StartupMode));
            IsThumbnailPanelVisible = restored.IsThumbnailPanelVisible;
            ThumbnailSize = restored.ThumbnailSize;
            OnPropertyChanged(nameof(ThumbnailPanelRatio));
            OnPropertyChanged(nameof(ThumbnailPanelWidth));
            OnPropertyChanged(nameof(PdfProfileText));
            OnPropertyChanged(nameof(IsProfileSmall));
            OnPropertyChanged(nameof(IsProfileBalanced));
            OnPropertyChanged(nameof(IsProfileHigh));
            NotifyOcrChanged();
            NotifyImageKind();
            NotifyQuickState();
            RefreshCommandStates();
        }
        finally
        {
            _applyingProfile = false;
            _restoringSettings = false;
        }

        CancelSettingsBackupRestore();
        SettingsBackupMessage = Localizer.Instance["Backup_Restored"];
    }
}
