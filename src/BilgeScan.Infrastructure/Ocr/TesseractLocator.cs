using System.Runtime.InteropServices;
using BilgeScan.Core.Documents;
using NAPS2.Images;

namespace BilgeScan.Infrastructure.Ocr;

/// <summary>
/// Tesseract çalıştırılabilir dosyasını ve dil verisini (tessdata) bulur. Windows'ta uygulamayla birlikte gelen
/// <c>_win64/tesseract.exe</c> ve <c>tessdata</c> klasörü; geliştirme/test ortamlarında sistemdeki kurulum.
/// Locates the Tesseract executable and tessdata.
/// </summary>
public static class TesseractLocator
{
    /// <summary>Ortam değişkeni ile veri klasörü geçersiz kılma (geliştirme ve test) / dev/test override.</summary>
    public const string DataEnvironmentVariable = "BILGESCAN_TESSDATA";

    public static TesseractRecognizer? TryCreate(ImageContext imageContext, string workRoot, string? baseDirectory = null, string? additionalDataDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(imageContext);
        var exe = FindExecutable(baseDirectory ?? AppContext.BaseDirectory);
        var data = FindTessdata(baseDirectory ?? AppContext.BaseDirectory);
        return exe is null || data is null ? null : new TesseractRecognizer(exe, data, imageContext, workRoot, additionalDataDirectory);
    }

    internal static string? FindExecutable(string baseDirectory)
    {
        var candidates = new List<string>();
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            var folder = RuntimeInformation.OSArchitecture switch
            {
                Architecture.Arm64 => "_winarm",
                Architecture.X86 => "_win32",
                _ => "_win64",
            };
            candidates.Add(Path.Combine(baseDirectory, folder, "tesseract.exe"));
            candidates.Add(Path.Combine(baseDirectory, "tesseract.exe"));
        }
        else
        {
            // NuGet paketindeki ikili dosya çalıştırma izni taşımaz; sistemdeki kurulum tercih edilir.
            candidates.AddRange(["/usr/local/bin/tesseract", "/usr/bin/tesseract", "/opt/homebrew/bin/tesseract"]);
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    internal static string? FindTessdata(string baseDirectory)
    {
        var candidates = new List<string?>
        {
            Environment.GetEnvironmentVariable(DataEnvironmentVariable),
            Path.Combine(baseDirectory, "tessdata"),
            Environment.GetEnvironmentVariable("TESSDATA_PREFIX"),
            "/usr/share/tesseract-ocr/5/tessdata",
            "/usr/share/tesseract-ocr/4.00/tessdata",
            "/usr/share/tessdata",
            "/opt/homebrew/share/tessdata",
        };
        return candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c) && Directory.Exists(c)
                                              && Directory.EnumerateFiles(c, "*.traineddata").Any());
    }
}
