using BilgeScan.App.ViewModels;

namespace BilgeScan.App.Services;

/// <summary>
/// P017A (madde 112): Windows "Birlikte aç" (Open with) hazırlığı. Bu sınıf yalnızca kayıt defterine YAZILACAK
/// komut dizesini saf dize mantığıyla üretir; hiçbir kayıt defteri erişimi yapmaz (gerçek kayıt bu görevde
/// uygulanmadı — bkz. görev notu). Gerçek kayıt eklendiğinde bu üretici aynen kullanılabilir.
///
/// This class only builds the command string that a real per-user registration would write to
/// <c>HKCU\Software\Classes\Applications\BilgeScan.exe\shell\open\command</c>; it performs no registry access at
/// all (actual registration was not implemented in this task — see the delivery note). When real registration is
/// added, this builder can be reused unchanged.
/// </summary>
internal static class WindowsFileAssociation
{
    /// <summary>
    /// Kayıt defteri kaydı tamamlanırsa ilişkilendirilecek uzantılar; MainWindowViewModel.IsSupportedImportPath
    /// ile aynı liste (D-065: gerçek belge içeriği bu listede taşınmaz, yalnızca yol dizesi karşılaştırılır).
    /// Extensions a real registration would associate; kept identical to the existing import filter.
    /// </summary>
    public static readonly IReadOnlyList<string> SupportedExtensions = [".pdf", ".jpg", ".jpeg", ".jfif", ".png", ".tif", ".tiff", ".webp", ".heic", ".heif"];

    /// <summary>
    /// "%1" yer tutuculu, doğru tırnaklanmış kabuk komutu üretir (Unicode ve boşluklu yollar için güvenli).
    /// Windows kabuk kuralı: gömülü çift tırnak olmaz (dosya yollarında geçersizdir), bu yüzden yalnızca
    /// dış tırnaklama yeterlidir; yine de savunma amaçlı iç tırnaklar kaçışlanır.
    /// Builds the "%1"-placeholder shell command, correctly quoted for Unicode and space-containing paths.
    /// Windows path strings cannot legally contain a double quote, so wrapping is sufficient; any embedded
    /// quote is still escaped defensively.
    /// </summary>
    public static string BuildOpenCommand(string exePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exePath);
        return $"{QuoteArgument(exePath)} {QuoteArgument("%1")}";
    }

    /// <summary>Tek bir bağımsız değişkeni kabuk için tırnaklar (gömülü tırnak kaçışlanır).
    /// Quotes a single argument for the shell (escapes any embedded quote).</summary>
    public static string QuoteArgument(string argument)
    {
        ArgumentNullException.ThrowIfNull(argument);
        return "\"" + argument.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    /// <summary>
    /// "Birlikte aç" ile gelen komut satırı bağımsız değişkenlerini var olan, desteklenen dosyalara indirger
    /// (kayıt defteri kaydı olmadan "Başka bir uygulama seç" ile de çalışır). Var olmayan veya desteklenmeyen
    /// yollar sessizce yok sayılır; birden çok dosya aynı anda döner (güvenli çoklu dosya dağıtımı).
    /// Reduces the "Open with" command-line arguments to existing, supported files (also works without a
    /// registry association, via "Choose another app"). Missing or unsupported paths are silently dropped;
    /// multiple files are returned together for a single, safe dispatch.
    /// </summary>
    public static IReadOnlyList<string> FilterOpenWithArgs(IReadOnlyList<string>? args)
    {
        if (args is null || args.Count == 0)
        {
            return [];
        }

        return args.Where(a => !string.IsNullOrWhiteSpace(a) && File.Exists(a)
            && MainWindowViewModel.IsSupportedImportPath(a)).ToList();
    }
}
