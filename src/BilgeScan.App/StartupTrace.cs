using System.Diagnostics;
using System.Globalization;

namespace BilgeScan.App;

/// <summary>
/// Açılış aşamalarını ölçmek için tanı aracı (P007B-R2). Yalnızca BILGESCAN_TRACE_STARTUP ortam değişkeni bir dosya yoluna ayarlıysa
/// çalışır; ayarlı değilse hiçbir iş yapmaz (sıfır maliyet, davranış değişmez). İçerik yazmaz: yalnızca aşama adı ve süreç başlangıcından ms.
/// Startup-phase diagnostic, active only when the env var names a file; otherwise a no-op. Writes stage names and milliseconds only.
/// </summary>
internal static class StartupTrace
{
    private static readonly string? Path = Environment.GetEnvironmentVariable("BILGESCAN_TRACE_STARTUP");
    private static readonly object Gate = new();
    private static DateTime? _start;

    public static void Mark(string stage)
    {
        if (string.IsNullOrEmpty(Path))
        {
            return;
        }

        lock (Gate)
        {
            try
            {
                _start ??= Process.GetCurrentProcess().StartTime;
                var ms = (DateTime.Now - _start.Value).TotalMilliseconds;
                File.AppendAllText(Path, stage + "=" + ms.ToString("F0", CultureInfo.InvariantCulture) + Environment.NewLine);
                // aşama başına bellek (ayrı dosya): çalışma kümesi ve özel bellek, MB / working set and private memory per stage
                using var self = Process.GetCurrentProcess();
                File.AppendAllText(Path + ".bellek", stage + "=ws" + (self.WorkingSet64 >> 20).ToString(CultureInfo.InvariantCulture)
                    + " ozel" + (self.PrivateMemorySize64 >> 20).ToString(CultureInfo.InvariantCulture) + Environment.NewLine);
            }
            catch (IOException)
            {
                // tanı aracı uygulamayı asla etkilemez / the trace never affects the app
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
