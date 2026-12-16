using System.Text.Json;
using BilgeScan.Core.Updates;

namespace BilgeScan.Infrastructure.Settings;

/// <summary>
/// Kabul edilen son manifest sıra numaralarını yerel dosyada tutar (P008A geri dönüş koruması). Dosya bozuk/eksikse 0 kabul
/// edilir (yalnızca koruma zayıflar; uygulama çalışmaya devam eder). Atomik yazılır.
/// Persists the last accepted manifest sequences; a missing/corrupt file means 0. Written atomically.
/// </summary>
public sealed class UpdateStateStore(string path)
{
    public UpdateState Load()
    {
        try
        {
            if (!File.Exists(path))
            {
                return new UpdateState();
            }

            return JsonSerializer.Deserialize(File.ReadAllBytes(path), UpdateJsonContext.Default.UpdateState) ?? new UpdateState();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new UpdateState();
        }
    }

    public void Save(UpdateState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(state, UpdateJsonContext.Default.UpdateState));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Yazılamazsa koruma bir sonraki başarılı kayda kadar zayıflar / best effort
        }
    }
}
