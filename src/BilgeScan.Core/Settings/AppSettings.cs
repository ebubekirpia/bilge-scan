using BilgeScan.Core.Documents;
using BilgeScan.Core.Personalization;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Updates;

namespace BilgeScan.Core.Settings;

/// <summary>Açılış davranışı: karşılama ekranı veya doğrudan çalışma alanı (OI-16) / startup behaviour.</summary>
public enum StartupMode
{
    Welcome,
    Workspace,
}

/// <summary>
/// İndirilen bir güncelleme için kullanıcının bu SÜRÜME özgü kurulum seçimi (P009D). Eski <c>InstallUpdatesOnExit=true</c>
/// alanı tek başına onay sayılmaz: her indirilen sürüm için ayrı, açık bir seçim gerekir; varsayılan hiçbir örtük kurulum
/// yapılmaz. The user's install choice for THIS specific downloaded version. The legacy InstallUpdatesOnExit flag alone is
/// never treated as consent: each downloaded version needs its own explicit choice; the default implies no install.
/// </summary>
public enum UpdateInstallChoice
{
    /// <summary>Seçim yapılmadı veya daha sonra; yalnızca kullanıcı isteyince kurulur / no choice yet, or "later".</summary>
    None,
    /// <summary>Normal kapanışta sessizce kurulur / install silently on the next normal exit.</summary>
    OnExit,
}

/// <summary>Tema tercihi / theme preference.</summary>
public enum ThemePreference
{
    System,
    Light,
    Dark,
}

/// <summary>Arayüz dili tercihi / UI language preference.</summary>
public enum LanguagePreference
{
    System,
    Turkish,
    English,
}

/// <summary>
/// Kalıcı uygulama ayarları. Belge içeriği veya dosya yolu içermez. Tek kişisel değer, kullanıcının isteğe
/// bağlı olarak verdiği hitap adıdır (<see cref="DisplayName"/>); yalnızca bu yerel dosyada saklanır.
/// Persistent application settings. Never holds document content or file paths. The only personal value is the
/// optional display name the user chose to give (<see cref="DisplayName"/>); it lives only in this local file.
/// </summary>
public sealed record AppSettings
{
    // Not: Özellikler "init" değil "set" kullanır. System.Text.Json kaynak üreticisi init-only özellikleri nesne
    // başlatıcısıyla atar ve dosyada OLMAYAN alanlara varsayılan (false/0) yazar; "set" ile yalnızca dosyadaki alanlar
    // atanır ve aşağıdaki varsayılanlar korunur. Uygulama kodu ayarları yine "with" ile kopyalayarak değiştirir.
    // Note: properties use "set", not "init": the System.Text.Json source generator assigns init-only properties through
    // an object initializer and writes default (false/0) for fields MISSING from the file. With "set" only fields present
    // in the file are assigned and the defaults below survive. App code still changes settings via "with" copies.

    public const int CurrentSchemaVersion = 1;

    public const double MinPanelWidth = 240;
    public const double MaxPanelWidth = 480;
    /// <summary>Belge rafının varsayılan genişliği / default document-shelf width.</summary>
    public const double DefaultThumbnailPanelWidth = 300;
    public const double DefaultScanPanelWidth = 290;

    /// <summary>Belge rafının çalışma alanındaki varsayılan payı: %60 raf, %40 önizleme (P007B).</summary>
    public const double DefaultShelfRatio = 0.6;

    public const double MinShelfRatio = 0.25;

    public const double MaxShelfRatio = 0.8;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public ThemePreference Theme { get; set; } = ThemePreference.System;

    public LanguagePreference Language { get; set; } = LanguagePreference.System;

    /// <summary>Belge rafı açık mı (F7)? / is the document shelf open?</summary>
    public bool IsThumbnailPanelVisible { get; set; } = true;

    /// <summary>P001 düzeninden kalma; Stüdyo Çalışma Alanı kullanmaz (eski ayar dosyalarıyla uyum için korunur).
    /// Legacy P001 layout value; unused by the Studio workspace, kept for settings-file compatibility.</summary>
    public bool IsScanPanelVisible { get; set; } = true;

    /// <summary>Belge rafı genişliği / document-shelf width.</summary>
    public double ThumbnailPanelWidth { get; set; } = DefaultThumbnailPanelWidth;

    /// <summary>Belge rafının payı (0.25–0.8); sürüklenen son oran hatırlanır / shelf share of the workspace, last dragged ratio.</summary>
    public double ThumbnailPanelRatio { get; set; } = DefaultShelfRatio;

    /// <summary>Raftaki küçük resim boyutu / shelf thumbnail size.</summary>
    public ShelfThumbnailSize ThumbnailSize { get; set; } = ShelfThumbnailSize.Medium;

    public double ScanPanelWidth { get; set; } = DefaultScanPanelWidth;

    public ScanSettings? LastScanSettings { get; set; }

    /// <summary>
    /// İsteğe bağlı hitap adı (yalnızca ad; soyadı veya başka bilgi istenmez). Null: ad verilmedi.
    /// Optional display name (first name only). Null: no name given.
    /// </summary>
    public string? DisplayName { get; set; }

    /// <summary>"Tanışalım mı?" ekranı tamamlandı veya atlandı mı? / Was the first-run greeting completed or skipped?</summary>
    public bool HasCompletedOnboarding { get; set; }

    /// <summary>Son kayıt klasörü (yalnızca bu bilgisayarda, ayar dosyasında) / last save folder (local only).</summary>
    public string? LastSaveFolder { get; set; }

    /// <summary>Son kullanılan PDF kalite profili (varsayılan Dengeli) / last used PDF quality profile.</summary>
    public PdfQualityProfile PdfProfile { get; set; } = PdfProfiles.Default;

    /// <summary>Son seçilen resim kaydetme biçimi (P007B): jpeg (yüksek kalite, varsayılan), jpeg-small, png, tiff.</summary>
    public string ImageSaveKind { get; set; } = DefaultImageSaveKind;

    public const string DefaultImageSaveKind = "jpeg";

    public static readonly IReadOnlyList<string> ImageSaveKinds = ["jpeg", "jpeg-small", "png", "tiff"];

    /// <summary>Kaydederken aranabilir PDF (OCR) üret; varsayılan kapalı / make searchable PDFs when saving (default off).</summary>
    public bool PdfOcr { get; set; }

    /// <summary>OCR dili (varsayılan Türkçe + İngilizce) / OCR language.</summary>
    public OcrLanguage PdfOcrLanguage { get; set; } = OcrLanguage.TurkishEnglish;

    /// <summary>Açılışta ne gösterilir (OI-16); varsayılan karşılama ekranı / what to show at startup (default welcome).</summary>
    public StartupMode StartupMode { get; set; } = StartupMode.Welcome;

    /// <summary>Kaydedilmiş tarama profilleri (OI-28) / saved scan profiles.</summary>
    public ScanProfileList ScanProfiles { get; set; } = [];

    /// <summary>Son kullanılan kayıtlı profil / last used saved profile.</summary>
    public Guid? LastScanProfileId { get; set; }

    /// <summary>Son içe aktarma klasörü / last import folder.</summary>
    public string? LastImportFolder { get; set; }

    /// <summary>
    /// Kullanıcının değiştirdiği kısayollar (OI-17): eylem adı → "Ctrl+Shift+K" gibi metin. Yalnızca varsayılandan farklı
    /// olanlar saklanır; null: tümü varsayılan. Geçersiz kayıtlar yüklenirken atlanır.
    /// User-changed shortcuts: action name → gesture text; only differences from the defaults; null means all default.
    /// </summary>
    public Dictionary<string, string>? Shortcuts { get; set; }

    /// <summary>
    /// Güncellemeleri otomatik denetle (P008A). Denetim açılışı geciktirmez, kimlik/telemetri göndermez; internet yoksa
    /// sessizce atlanır. Automatic update checks: off the startup path, no identifiers or telemetry, silent when offline.
    /// </summary>
    public bool AutoCheckForUpdates { get; set; } = true;

    // Installed Windows copies expose Quick Actions by default; an explicit off choice persists.
    public bool WindowsQuickActionsEnabled { get; set; } = true;

    /// <summary>Güncelleme kanalı tercihi (otomatik: kurulu paketin kanalı) / update channel preference.</summary>
    public UpdateChannelPreference UpdateChannel { get; set; } = UpdateChannelPreference.Automatic;

    /// <summary>
    /// ESKİ alan (P008A); artık kurulum kararı için KULLANILMAZ, yalnızca eski ayar dosyalarıyla uyum için saklanır
    /// (bkz. <see cref="InstallChoice"/>). LEGACY field; no longer used for the install decision, kept only so old
    /// settings files still deserialize. See InstallChoice for the current per-version consent.
    /// </summary>
    public bool InstallUpdatesOnExit { get; set; } = true;

    /// <summary>İndirilen <see cref="InstallChoiceVersion"/> sürümü için kullanıcının seçimi (P009D) / the user's per-version choice.</summary>
    public UpdateInstallChoice InstallChoice { get; set; } = UpdateInstallChoice.None;

    /// <summary><see cref="InstallChoice"/>'ın bağlı olduğu tam sürüm; farklı bir sürüm hazır olursa seçim geçersizdir.
    /// The exact version InstallChoice is bound to; it's void once a different version is ready.</summary>
    public string? InstallChoiceVersion { get; set; }

    public static AppSettings Default { get; } = new();

    /// <summary>Okunan ayarları güvenli aralıklara çeker. / Clamps loaded values to safe ranges.</summary>
    public AppSettings Normalize(PlatformKind platform) => this with
    {
        SchemaVersion = CurrentSchemaVersion,
        Theme = Enum.IsDefined(Theme) ? Theme : ThemePreference.System,
        Language = Enum.IsDefined(Language) ? Language : LanguagePreference.System,
        ThumbnailPanelWidth = ClampWidth(ThumbnailPanelWidth, DefaultThumbnailPanelWidth),
        ScanPanelWidth = ClampWidth(ScanPanelWidth, DefaultScanPanelWidth),
        ThumbnailPanelRatio = double.IsFinite(ThumbnailPanelRatio) ? Math.Clamp(ThumbnailPanelRatio, MinShelfRatio, MaxShelfRatio) : DefaultShelfRatio,
        LastScanSettings = (LastScanSettings ?? ScanSettings.DefaultFor(platform)).Normalize(platform),
        DisplayName = DisplayNamePolicy.Normalize(DisplayName),
        PdfProfile = PdfProfiles.Normalize(PdfProfile),
        ImageSaveKind = ImageSaveKinds.Contains(ImageSaveKind) ? ImageSaveKind : DefaultImageSaveKind,
        StartupMode = Enum.IsDefined(StartupMode) ? StartupMode : StartupMode.Welcome,
        ScanProfiles = BilgeScan.Core.Scanning.ScanProfiles.Normalize(ScanProfiles, platform),
        PdfOcrLanguage = Enum.IsDefined(PdfOcrLanguage) ? PdfOcrLanguage : OcrLanguage.TurkishEnglish,
        ThumbnailSize = Enum.IsDefined(ThumbnailSize) ? ThumbnailSize : ShelfThumbnailSize.Medium,
        Shortcuts = Shortcuts is { Count: > 0 } ? Shortcuts : null,
        UpdateChannel = Enum.IsDefined(UpdateChannel) ? UpdateChannel : UpdateChannelPreference.Automatic,
        InstallChoice = Enum.IsDefined(InstallChoice) ? InstallChoice : UpdateInstallChoice.None,
    };

    private static double ClampWidth(double value, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, MinPanelWidth, MaxPanelWidth) : fallback;
}

/// <summary>
/// Güncelleme tercihleri yan dosyası (P008A, <c>guncelleme-tercihleri.json</c>). Ayar dosyası eski bir sürüm tarafından yeniden
/// yazılırsa (bilinmeyen alanlar düşer) kullanıcının "otomatik denetimi kapat" tercihi sessizce geri açılmasın diye ayrıca tutulur;
/// eski sürümler bu dosyaya dokunmaz. Update preferences sidecar: survives an older version rewriting settings.json.
/// </summary>
public sealed record UpdatePreferences(
    bool AutoCheckForUpdates,
    UpdateChannelPreference UpdateChannel,
    bool InstallUpdatesOnExit,
    UpdateInstallChoice InstallChoice = UpdateInstallChoice.None,
    string? InstallChoiceVersion = null)
{
    public static UpdatePreferences From(AppSettings s) =>
        new(s.AutoCheckForUpdates, s.UpdateChannel, s.InstallUpdatesOnExit, s.InstallChoice, s.InstallChoiceVersion);

    public AppSettings ApplyTo(AppSettings s) => s with
    {
        AutoCheckForUpdates = AutoCheckForUpdates,
        UpdateChannel = Enum.IsDefined(UpdateChannel) ? UpdateChannel : UpdateChannelPreference.Automatic,
        InstallUpdatesOnExit = InstallUpdatesOnExit,
        InstallChoice = Enum.IsDefined(InstallChoice) ? InstallChoice : UpdateInstallChoice.None,
        InstallChoiceVersion = InstallChoiceVersion,
    };
}

