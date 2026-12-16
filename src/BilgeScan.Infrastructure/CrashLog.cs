using System.Globalization;
using System.Text;

namespace BilgeScan.Infrastructure;

/// <summary>
/// İçeriksiz çökme kaydı (P006). Yalnızca zaman, sürüm, işletim sistemi, hata TÜRÜ ve yöntem adları yazılır; hata iletisi
/// yazılmaz (dosya adı, yol, belge içeriği veya OCR metni taşıyabilir). Kayıt yerel kalır, hiçbir yere gönderilmez.
/// Content-free crash log: type and method names only, never the exception message. Stays local.
/// </summary>
public static class CrashLog
{
    private const int MaxFiles = 10;

    public static string Format(Exception exception, string appVersion, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"zaman: {now:O}");
        text.AppendLine(CultureInfo.InvariantCulture, $"surum: {appVersion}");
        text.AppendLine(CultureInfo.InvariantCulture, $"sistem: {Environment.OSVersion.Platform} {Environment.OSVersion.Version}");
        for (var ex = exception; ex is not null; ex = ex.InnerException)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"hata: {ex.GetType().FullName}");
            foreach (var frame in new System.Diagnostics.StackTrace(ex, fNeedFileInfo: false).GetFrames())
            {
                var method = frame.GetMethod();
                text.AppendLine(CultureInfo.InvariantCulture, $"  {method?.DeclaringType?.FullName}.{method?.Name}");
            }
        }

        return text.ToString();
    }

    /// <summary>Kaydı yazar (en çok son 10 dosya kalır). Hata atmaz: çökme sırasında ikinci bir hata üretmemelidir.</summary>
    public static void TryWrite(string directory, Exception exception, string appVersion, DateTimeOffset? now = null)
    {
        try
        {
            var time = now ?? DateTimeOffset.Now;
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, $"cokme-{time:yyyyMMdd-HHmmss}.txt"), Format(exception, appVersion, time));
            foreach (var old in Directory.EnumerateFiles(directory, "cokme-*.txt").OrderDescending().Skip(MaxFiles))
            {
                File.Delete(old);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kayıt yazılamıyorsa sessizce vazgeçilir
        }
    }
}
