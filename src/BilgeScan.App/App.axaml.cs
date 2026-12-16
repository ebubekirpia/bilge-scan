using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.App.ViewModels;
using BilgeScan.App.Views;
using BilgeScan.Core.Scanning;
using BilgeScan.Infrastructure;
using BilgeScan.Infrastructure.Export;
using BilgeScan.Infrastructure.Naps2;
using BilgeScan.Infrastructure.Ocr;
using BilgeScan.Infrastructure.Settings;
using BilgeScan.Infrastructure.Storage;

namespace BilgeScan.App;

public sealed partial class App : Application
{
    public override void Initialize()
    {
        StartupTrace.Mark("02-avalonia-hazir-initialize");
        AvaloniaXamlLoader.Load(this);
        StartupTrace.Mark("03-app-xaml-yuklendi");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Bağımlılıklar elle bağlanır; DI konteyneri bu ölçekte gereksizdir.
            // Dependencies are wired by hand; a DI container is unnecessary at this size.
            StartupTrace.Mark("04-framework-basladi");
            var platform = ScanDriverCatalog.CurrentPlatform;
            var paths = AppPaths.Detect();
            var store = new JsonSettingsStore(paths.SettingsFile, platform);
            var settings = store.Load();
            StartupTrace.Mark("05-ayarlar-yuklendi");

            Localizer.Instance.Apply(settings.Language);
            ThemeManager.Apply(settings.Theme);
            StartupTrace.Mark("06-dil-tema-uygulandi");
            if (desktop.Args is { Length: 1 } shellArgs && (shellArgs[0] == "--kanat-shell-preview" || shellArgs[0] == "--kanat-feather-preview"))
            {
                desktop.MainWindow = new Views.Kanat.FreeformShellWindow(shellArgs[0] == "--kanat-feather-preview");
                base.OnFrameworkInitializationCompleted();
                return;
            }
            if (desktop.Args is { Length: > 0 } kanatArgs && kanatArgs[0] == "--kanat-quick-preview")
            {
                desktop.MainWindow = new Views.Kanat.FreeformShellWindow(files: kanatArgs.Skip(1));
                base.OnFrameworkInitializationCompleted();
                return;
            }
            if (desktop.Args is { Length: > 0 } args && args[0] == "--quick")
            {
                desktop.MainWindow = OperatingSystem.IsWindows()
                    ? new Views.Kanat.FreeformShellWindow(files: args.Skip(1))
                    : new QuickOperationsWindow(args.Skip(1));
                base.OnFrameworkInitializationCompleted();
                return;
            }

            // Tarama: platforma özgü görüntü bağlamı (Windows: GDI+, D-044) ve oturum sayfa klasörü.
            // Desteklenmeyen platformda tarayıcı hizmeti yoktur; arayüz bunu dürüstçe gösterir.
            var pageStore = new SessionPageStore(paths.SessionsDirectory);
            pageStore.CleanupOrphans();
            var imageContext = ImageContextFactory.CreateForCurrentPlatform();
            StartupTrace.Mark("07-gorsel-baglam-olustu");
            var scanner = imageContext is null ? null : new Naps2ScannerService(imageContext, pageStore, platform);
            StartupTrace.Mark("08-tarayici-hizmeti-olustu");

            // P004: PDF/resim dışa aktarma, içe aktarma ve Windows yazdırma (aynı görüntü bağlamı) / export, import, print
            MainWindow? window = null;
            // P019A: aranabilir PDF ve bağımsız metin tanıma/TXT AYNI yerel Tesseract örneğini paylaşır.
            // The searchable-PDF and the PDF-independent text/TXT recognition share the same local Tesseract instance.
            var recognizer = imageContext is null
                ? null
                : TesseractLocator.TryCreate(imageContext, Path.Combine(pageStore.TempDirectory, "ocr"), additionalDataDirectory: Path.Combine(paths.DataDirectory, "ocr-languages"));
            var documents = imageContext is null
                ? new DocumentServices(null, null, null, new AvaloniaFileDialogService(() => window))
                : new DocumentServices(
                    new Naps2DocumentExporter(imageContext, pageStore.TempDirectory, recognizer),
                    new Naps2DocumentImporter(imageContext, pageStore, WebpDecoder.ConvertToPng),
                    OperatingSystem.IsWindowsVersionAtLeast(7) ? new WindowsPrintService() : null,
                    new AvaloniaFileDialogService(() => window),
                    SessionPageStore.TryDelete,
                    new Naps2ImageEnhancer(imageContext, pageStore),
                    pageStore,
                    OperatingSystem.IsWindows() ? new WindowsMapiEmailComposer(Path.GetTempPath() + "BilgeScan") : null,
                    recognizer);
            StartupTrace.Mark("09-belge-hizmetleri-ocr-mapi-olustu");
            documents.Email?.CleanupStale();
            StartupTrace.Mark("10-eposta-temizlik-bitti");
            var viewModel = new MainWindowViewModel(settings, s => store.Save(s), CreateAppInfo(paths), platform,
                TimeProvider.System, uri => window?.Launcher.LaunchUriAsync(uri) ?? Task.FromResult(false),
                scanner, SessionPageStore.TryDelete, documents, store.Save);
            StartupTrace.Mark("11-gorunum-modeli-olustu");
            // P008A: otomatik güncelleme. Nesne yalnızca kurulum bilgisini okur (ağ yok); denetim ilk kareden 30 sn sonra.
            var updates = new Updates.UpdateService(new Updates.UpdateServiceOptions
            {
                BaseUri = Updates.UpdateTrustStore.BaseUri,
                Keys = Updates.UpdateTrustStore.Keys,
                StateStore = new UpdateStateStore(paths.UpdateStateFile),
                AllowLoopbackHttp = Updates.UpdateTrustStore.AllowLoopbackHttp,
            });
            viewModel.AttachUpdates(updates);
            window = new MainWindow { DataContext = viewModel };
            StartupTrace.Mark("12-ana-pencere-olustu");
#if DEBUG
            var review = Review.ReviewMode.TryParse(desktop.Args);
#else
            object? review = null;
#endif
            // P017A: Windows "Birlikte aç" / "Open with" — desteklenen dosyalar komut satırı bağımsız
            // değişkeni olarak gelir (kayıt defteri kaydı yoksa bile "Başka bir uygulama seç" ile çalışır).
            // Birden çok dosya aynı anda aktarılır; etkin oturum asla sessizce değiştirilmez
            // (ImportPathsAsync zaten kaydedilmemiş belge varsa önce sorar). Desteklenmeyen/var olmayan yollar yok sayılır.
            // Open with: supported files arrive as CLI arguments (works even without a registry association, via
            // "Open with -> Choose another app"). Multiple files import together; the active session is never
            // silently replaced (ImportPathsAsync already confirms first when there is an unsaved document).
            // Unsupported or missing paths are ignored.
            var openWithFiles = WindowsFileAssociation.FilterOpenWithArgs(desktop.Args);
            if (review is null)
            {
                // Gerçek cihazlar açılışta arka planda aranır (arayüz beklemez) / discover devices in the background
                // P007B-R2: ilk kare çizildikten SONRA, arka plan önceliğinde başlar; cihaz algılama ve oturum denetimi
                // pencerenin ilk görünmesini beklemez (yalnızca sıra değişti; iş azalmadı, arayüz iş parçacığından
                // ayrıldı: algılama Task.Run ile ayrı iş parçacığında başlar).
                window.Opened += (_, _) =>
                {
                    StartupTrace.Mark("13-pencere-acildi");
                    window.RequestAnimationFrame(frameTime =>
                    {
                        StartupTrace.Mark("14-ilk-kare");
                        Dispatcher.UIThread.Post(() =>
                        {
                            StartupTrace.Mark("15-ilk-kare-cizildi-arka-plan-basliyor");
                            viewModel.EnsureWindowsQuickRegistration();
                            _ = RefreshDevicesTracedAsync(viewModel);
                            viewModel.CheckRecovery();
                            StartupTrace.Mark("16-kurtarma-denetimi-bitti");
                            StartupShellImport.Queue(window, viewModel, openWithFiles);
                        }, DispatcherPriority.Background);
                        // P008A: güncelleme denetimi ilk kareden 30 sn sonra, arka planda (açılışı ve ilk etkileşimi etkilemez)
                        DispatcherTimer.RunOnce(() => _ = viewModel.RunScheduledUpdateCheckAsync(), TimeSpan.FromSeconds(30));
                        // Çalışma alanı görünümü ilk kareden sonra, boşta kurulur (ilk pencere beklemez; ilk tıklamada hazırdır).
                        Dispatcher.UIThread.Post(() =>
                        {
                            window.PrepareWorkspace();
                            StartupTrace.Mark("18-calisma-alani-kuruldu");
                        }, DispatcherPriority.ApplicationIdle);
                    });
                };
            }
#if DEBUG
            // Yalnızca Debug + açık argüman: odak almayan görsel doğrulama modu (bkz. Review/ReviewMode.cs)
            review?.PrepareWindow(window);
#endif
            desktop.MainWindow = window;
            // Normal çıkış: oturum klasörü silinir (çökmede P006 için kalır) / normal exit removes the session folder
            desktop.Exit += (_, _) =>
            {
                // P009D: eski InstallUpdatesOnExit bayrağı tek başına onay sayılmaz; kapanışta kurulum yalnızca kullanıcının
                // bu TAM indirilen sürüm için verdiği açık seçimle yapılır (bkz. ApplyUpdateOnExitIfConsented).
                // The legacy InstallUpdatesOnExit flag alone is never consent; install-on-exit needs the user's explicit
                // per-version choice, checked here before disposing the view model.
                viewModel.Dispose();
                scanner?.Dispose();
                pageStore.Dispose();
                // P008A: uygulamanın kendi kapanışı (kayıt soruları, oturum temizliği) BİTTİKTEN sonra; güncelleyici bu süreç
                // çıkınca sessizce kurar, uygulamayı yeniden başlatmaz. Never force-closes: runs after our own shutdown.
                viewModel.ApplyUpdateOnExitIfConsented();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task RefreshDevicesTracedAsync(MainWindowViewModel viewModel)
    {
        await viewModel.RefreshDevicesAsync().ConfigureAwait(true);
        StartupTrace.Mark("17-cihaz-algilama-bitti");
    }

    internal static AppInfo CreateAppInfo(AppPaths paths)
    {
        var version = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion ?? "0.0.0";
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            version = version[..plus];
        }

        var runtime = $"{RuntimeInformation.FrameworkDescription} · {RuntimeInformation.OSDescription} · {RuntimeInformation.ProcessArchitecture}";
        var notices = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md");

        return new AppInfo(
            version,
            runtime,
            Naps2SdkInfo.PackageVersion,
            Naps2SdkInfo.License,
            Naps2SdkInfo.SourceUrl,
            paths.SettingsFile,
            notices);
    }
}
