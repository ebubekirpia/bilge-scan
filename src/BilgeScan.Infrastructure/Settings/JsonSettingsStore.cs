using System.Text.Json;
using System.Text.Json.Serialization;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;

namespace BilgeScan.Infrastructure.Settings;

/// <summary>
/// Ayarları JSON dosyasında saklar. Okuma hatasında uygulama çökmez; varsayılanlara döner ve
/// bozuk dosyayı ".corrupt" uzantısıyla kenara alır. Yazma atomiktir (geçici dosya + taşıma).
/// Stores settings as JSON. Never crashes on bad input: falls back to defaults and keeps the broken
/// file aside as ".corrupt". Writes are atomic (temp file + move).
/// </summary>
public sealed class JsonSettingsStore
{
    private readonly string _filePath;
    private readonly PlatformKind _platform;

    public JsonSettingsStore(string filePath, PlatformKind platform)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
        _platform = platform;
    }

    public string FilePath => _filePath;

    /// <summary>Güncelleme tercihleri yan dosyası / update preferences sidecar (see <see cref="UpdatePreferences"/>).</summary>
    public const string UpdatePreferencesFileName = "guncelleme-tercihleri.json";

    private string SidecarPath => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_filePath))!, UpdatePreferencesFileName);

    public AppSettings Load() => ApplySidecar(LoadMain());

    private AppSettings ApplySidecar(AppSettings settings)
    {
        try
        {
            if (!File.Exists(SidecarPath))
            {
                return settings;
            }

            var prefs = JsonSerializer.Deserialize(File.ReadAllText(SidecarPath), SettingsJsonContext.Default.UpdatePreferences);
            return prefs is null ? settings : prefs.ApplyTo(settings);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException or IOException
                                       or UnauthorizedAccessException)
        {
            return settings;
        }
    }

    private AppSettings LoadMain()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return AppSettings.Default.Normalize(_platform);
            }

            var json = File.ReadAllText(_filePath);
            var settings = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings);
            return (settings ?? AppSettings.Default).Normalize(_platform);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            QuarantineCorruptFile();
            return AppSettings.Default.Normalize(_platform);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return AppSettings.Default.Normalize(_platform);
        }
    }

    /// <summary>Ayarları kaydeder; başarısızlıkta false döner (uygulama çalışmaya devam eder).</summary>
    public bool Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var tempPath = _filePath + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var json = JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _filePath, overwrite: true);
            SaveSidecar(settings);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(tempPath);
            return false;
        }
    }

    private void SaveSidecar(AppSettings settings)
    {
        var tmp = SidecarPath + ".tmp";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(UpdatePreferences.From(settings), SettingsJsonContext.Default.UpdatePreferences));
            File.Move(tmp, SidecarPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(tmp); // ana ayar dosyası yazıldı; yan dosya bir sonraki kayıtta yenilenir / retried on next save
        }
    }

    private void QuarantineCorruptFile()
    {
        try
        {
            File.Move(_filePath, _filePath + ".corrupt", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kenara alınamazsa bir sonraki kayıtta üzerine yazılır. / Overwritten on next save.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Geçici dosya kalırsa zararsızdır. / A leftover temp file is harmless.
        }
    }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    UseStringEnumConverter = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(SettingsBackup))]
[JsonSerializable(typeof(UpdatePreferences))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
