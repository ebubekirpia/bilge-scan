using Avalonia;
using Velopack;

namespace BilgeScan.App;

internal static class Program
{
    // Avalonia başlatılmadan önce Avalonia API'leri veya SynchronizationContext'e bağlı kod kullanılmamalı.
    // Don't use Avalonia APIs or SynchronizationContext-dependent code before AppMain is called.
    [STAThread]
    public static void Main(string[] args)
    {
        // P008A: Velopack kurulum/güncelleme/kaldırma kancaları. İlk satır olmalıdır (kancalarda süreç burada biter).
        // Bekleyen güncelleme açılışta KURULMAZ (açılış gecikmesin); güncelleme normal kapanıştan sonra kurulur.
        // Velopack hooks must run first; pending updates are not applied at startup (no startup delay).
        var velopack = VelopackApp.Build().SetAutoApplyOnStartup(false);
        if (OperatingSystem.IsWindows())
            velopack.OnBeforeUninstallFastCallback(_ => { if (OperatingSystem.IsWindows()) { Services.WindowsOpenWithRegistration.CleanupOnUninstall(); Services.WindowsQuickRegistration.CleanupOnUninstall(); } });
        velopack.Run();
        StartupTrace.Mark("01-main");
#if BILGESCAN_UPDATE_TEST
        // Yalnızca güncelleme test derlemesi: yalıtılmış veri klasörü ve arayüzsüz test komutları
        var testData = Environment.GetEnvironmentVariable("BILGESCAN_TEST_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(testData))
        {
            Infrastructure.AppPaths.DataDirectoryOverride = testData;
        }

        if (Updates.UpdateTestRunner.TryRun(args, out var testExit))
        {
            Environment.ExitCode = testExit;
            return;
        }
#endif
        // Beklenmeyen hata: içeriksiz kayıt yazılır; oturum kaydı zaten diskte olduğundan belge sonraki açılışta kurtarılır.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
            {
                var version = typeof(Program).Assembly.GetName().Version?.ToString() ?? "?";
                Infrastructure.CrashLog.TryWrite(Infrastructure.AppPaths.Detect().DiagnosticsDirectory, ex, version);
            }
        };
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Avalonia yapılandırması; görsel tasarımcı da kullanır. / Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
        // P007B-R2: Windows'ta yazılım çizimi varsayılandır (ölçüm: boşta özel bellek 191 -> 67 MB, çalışma kümesi 208 -> 161 MB,
        // sıcak açılış 1062 -> 807 ms, ayarlar girdi->piksel 250 -> 163 ms). Arayüz düz, GPU gerektiren animasyon/3B yok.
        // Eski davranışa dönüş: BILGESCAN_RENDER=gpu (veya default).
        if (OperatingSystem.IsWindows())
        {
            var mode = Environment.GetEnvironmentVariable("BILGESCAN_RENDER");
            var useGpu = string.Equals(mode, "gpu", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mode, "default", StringComparison.OrdinalIgnoreCase);
            if (!useGpu)
            {
                builder = builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] });
            }
        }

        return builder;
    }
}
