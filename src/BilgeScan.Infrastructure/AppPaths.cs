namespace BilgeScan.Infrastructure;

/// <summary>
/// Uygulamanın veri klasörleri. Kurulumlu sürümde kullanıcı profilinde, portable sürümde
/// uygulamanın yanındaki "Data" klasöründe tutulur. Portable mod, exe'nin yanında
/// <see cref="PortableMarkerFileName"/> dosyası bulunmasıyla etkinleşir (P007'de paketlenecek).
/// App data folders. Installed: user profile. Portable: "Data" next to the executable,
/// enabled by a marker file next to the exe.
/// </summary>
public sealed class AppPaths
{
    public const string PortableMarkerFileName = "portable.txt";
    private const string AppFolderName = "BilgeScan";

    private AppPaths(string dataDirectory, bool isPortable)
    {
        DataDirectory = dataDirectory;
        IsPortable = isPortable;
    }

    public string DataDirectory { get; }

    public bool IsPortable { get; }

    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    /// <summary>
    /// Tarama oturumlarının geçici sayfa dosyaları (P002+). Kapanışta temizlenir, çökme sonrası
    /// oturum kurtarma (P006) için korunur.
    /// Session page files (P002+). Cleaned on normal exit, kept after a crash for recovery (P006).
    /// </summary>
    /// <summary>İçeriksiz çökme kayıtları (yalnızca yerel) / local content-free crash logs.</summary>
    public string DiagnosticsDirectory => Path.Combine(DataDirectory, "tanilama");

    public string SessionsDirectory => Path.Combine(DataDirectory, "sessions");

    /// <summary>Güncelleme durumu (kabul edilen son manifest sıra numaraları) / update state file (P008A).</summary>
    public string UpdateStateFile => Path.Combine(DataDirectory, "guncelleme-durumu.json");

    /// <summary>
    /// Yalnızca güncelleme test derlemesinin yalıtılmış testleri için veri klasörü (P008A; üretim derlemesi bunu atamaz).
    /// Data folder override used only by the isolated update tests of the test build.
    /// </summary>
    public static string? DataDirectoryOverride { get; set; }

    /// <summary>Velopack taşınabilir paketinin kök işaret dosyası / Velopack portable root marker.</summary>
    public const string VelopackPortableMarkerFileName = ".portable";

    public static AppPaths Detect()
    {
        if (!string.IsNullOrWhiteSpace(DataDirectoryOverride))
        {
            return new AppPaths(DataDirectoryOverride, isPortable: true);
        }

        return Detect(AppContext.BaseDirectory, DefaultUserDataRoot());
    }

    /// <summary>Test edilebilir sürüm / testable overload.</summary>
    public static AppPaths Detect(string applicationDirectory, string userDataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(userDataRoot);

        if (File.Exists(Path.Combine(applicationDirectory, PortableMarkerFileName)))
        {
            return new AppPaths(Path.Combine(applicationDirectory, "Data"), isPortable: true);
        }

        // P008A: Velopack taşınabilir düzeni: kök\.portable, kök\Update.exe, uygulama kök\current\ içinde. Güncellemede
        // current\ tamamen değiştiğinden veri kökteki Data\ klasöründe tutulur ve güncellemelerde korunur.
        // Velopack portable layout: data lives in root\Data so that replacing current\ on update never touches it.
        var dir = new DirectoryInfo(Path.TrimEndingDirectorySeparator(applicationDirectory));
        if (string.Equals(dir.Name, "current", StringComparison.OrdinalIgnoreCase) && dir.Parent is { } root
            && File.Exists(Path.Combine(root.FullName, VelopackPortableMarkerFileName)))
        {
            return new AppPaths(Path.Combine(root.FullName, "Data"), isPortable: true);
        }

        return new AppPaths(Path.Combine(userDataRoot, AppFolderName), isPortable: false);
    }

    private static string DefaultUserDataRoot()
    {
        // Windows: %LOCALAPPDATA%; macOS: ~/Library/Application Support; Linux: ~/.local/share
        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library",
                "Application Support");
        }

        return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    }
}
