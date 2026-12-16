using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using BilgeScan.App.Services;

namespace BilgeScan.App.Views;

/// <summary>
/// İşletim sisteminin standart kaydetme/açma pencereleri (Avalonia StorageProvider). Var olan dosyaya kayıtta Windows'un
/// üzerine yazma onayı gösterilir. Standard OS save/open dialogs; Windows asks before overwriting an existing file.
/// </summary>
public sealed class AvaloniaFileDialogService(Func<TopLevel?> topLevel) : IFileDialogService
{
    public async Task<string?> PickSaveFileAsync(string title, string suggestedName, string? startFolder,
        IReadOnlyList<FileTypeChoice> types)
    {
        ArgumentNullException.ThrowIfNull(types);
        if (topLevel() is not { } top)
        {
            return null;
        }

        var options = new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            ShowOverwritePrompt = true,
            DefaultExtension = types.Count > 0 ? types[0].Patterns[0].TrimStart('*', '.') : null,
            FileTypeChoices = types.Select(t => new FilePickerFileType(t.Name) { Patterns = t.Patterns.ToList() }).ToList(),
            SuggestedStartLocation = await FolderAsync(top, startFolder).ConfigureAwait(true),
        };
        var file = await top.StorageProvider.SaveFilePickerAsync(options).ConfigureAwait(true);
        return file?.TryGetLocalPath();
    }

    public async Task<IReadOnlyList<string>> PickOpenFilesAsync(string title, string? startFolder, FileTypeChoice types)
    {
        ArgumentNullException.ThrowIfNull(types);
        if (topLevel() is not { } top)
        {
            return [];
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType(types.Name) { Patterns = types.Patterns.ToList() }],
            SuggestedStartLocation = await FolderAsync(top, startFolder).ConfigureAwait(true),
        }).ConfigureAwait(true);
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public async Task<string?> PickFolderAsync(string title, string? startFolder)
    {
        if (topLevel() is not { } top)
        {
            return null;
        }

        var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = await FolderAsync(top, startFolder).ConfigureAwait(true),
        }).ConfigureAwait(true);
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    public void OpenFile(string path)
    {
        if (topLevel() is { } top)
        {
            _ = top.Launcher.LaunchFileInfoAsync(new FileInfo(path));
        }
    }

    public void ShowInFolder(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // Gezginde dosya seçili açılır. Tam yol kullanılır (çalışma klasöründeki sahte explorer.exe çalışmaz); Gezgin
            // başlatılamazsa uygulama çökmez, işlem sessizce atlanır.
            // Explorer opens with the file selected; full path (no lookup in the working directory), failures never crash the app.
            try
            {
                var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                using var process = Process.Start(new ProcessStartInfo(explorer, $"/select,\"{path}\"")
                {
                    UseShellExecute = false,
                });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // Dosya yine de kaydedildi; yalnızca klasör gösterilemedi / the file is saved; only the folder view failed
            }

            return;
        }

        if (topLevel() is { } top && Path.GetDirectoryName(path) is { } folder)
        {
            _ = top.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
        }
    }

    private static async Task<IStorageFolder?> FolderAsync(TopLevel top, string? path) =>
        string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)
            ? null
            : await top.StorageProvider.TryGetFolderFromPathAsync(path).ConfigureAwait(true);
}
