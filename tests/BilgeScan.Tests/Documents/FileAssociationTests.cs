using BilgeScan.App.Services;

namespace BilgeScan.Tests.Documents;

/// <summary>
/// P017A (madde 112): Windows "Birlikte aç" hazırlığı — saf dize mantığı (tırnaklama) ve komut satırı
/// bağımsız değişkeni süzme testleri. Gerçek kayıt defteri kaydı bu görevde uygulanmadı (bkz. teslim notu);
/// burada test edilen her şey kayıt defterine dokunmaz.
/// Open-with preparation: pure quoting logic and CLI argument filtering. Real registration was not
/// implemented in this task; nothing exercised here touches the registry.
/// </summary>
public class FileAssociationTests
{
    [Fact]
    public void QuoteArgument_wraps_spaced_and_unicode_paths()
    {
        Assert.Equal("\"C:\\Program Files\\Bilge Scan\\BilgeScan.exe\"",
            WindowsFileAssociation.QuoteArgument(@"C:\Program Files\Bilge Scan\BilgeScan.exe"));
        Assert.Equal("\"C:\\Belgeler\\Taramalarım\\fiş İşlem.pdf\"",
            WindowsFileAssociation.QuoteArgument(@"C:\Belgeler\Taramalarım\fiş İşlem.pdf"));
    }

    [Fact]
    public void QuoteArgument_escapes_embedded_quotes_defensively()
    {
        Assert.Equal("\"a\\\"b\"", WindowsFileAssociation.QuoteArgument("a\"b"));
    }

    [Fact]
    public void BuildOpenCommand_quotes_exe_path_and_keeps_percent1_placeholder()
    {
        var command = WindowsFileAssociation.BuildOpenCommand(@"C:\Program Files\Bilge Scan\BilgeScan.exe");
        Assert.Equal("\"C:\\Program Files\\Bilge Scan\\BilgeScan.exe\" \"%1\"", command);
    }

    [Fact]
    public void FilterOpenWithArgs_keeps_only_existing_supported_files()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-p017a-openwith", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var pdf = Path.Combine(dir, "tarama.pdf");
            File.WriteAllBytes(pdf, "%PDF-1.4\n"u8.ToArray());
            var missingPng = Path.Combine(dir, "yok.png");
            var txt = Path.Combine(dir, "notlar.txt");
            File.WriteAllText(txt, "not bir belge görüntüsü");

            var result = WindowsFileAssociation.FilterOpenWithArgs([pdf, missingPng, txt, "", "   "]);

            Assert.Equal([pdf], result);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void FilterOpenWithArgs_returns_empty_for_null_or_empty_input()
    {
        Assert.Empty(WindowsFileAssociation.FilterOpenWithArgs(null));
        Assert.Empty(WindowsFileAssociation.FilterOpenWithArgs([]));
    }

    [Fact]
    public void FilterOpenWithArgs_dispatches_multiple_supported_files_together()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bilgescan-p017a-openwith", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var first = Path.Combine(dir, "sayfa1.png");
            var second = Path.Combine(dir, "sayfa2.jpg");
            File.WriteAllBytes(first, [0x89, 0x50, 0x4E, 0x47]);
            File.WriteAllBytes(second, [0xFF, 0xD8, 0xFF]);

            var result = WindowsFileAssociation.FilterOpenWithArgs([first, second]);

            Assert.Equal([first, second], result);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
