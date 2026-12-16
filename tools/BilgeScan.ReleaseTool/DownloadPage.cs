using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Beta indirme sayfası üretici (P008A). Statik, çerezsiz, dış kaynaksız tek HTML sayfası ve SHA256SUMS.txt üretir; indirilecek
/// dosyaları sürüm adlı kopyalar olarak aynı klasöre koyar. Static download page generator: no cookies, trackers or external assets.
/// </summary>
internal static partial class DownloadPage
{
    public static int Build(string[] args, Func<string[], string, string> req, Func<string[], string, string?> opt)
    {
        var version = req(args, "--surum");
        if (!Regex.IsMatch(version, @"^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$"))
        {
            throw new ArgumentException("geçersiz sürüm: " + version);
        }

        var outDir = req(args, "--cikti");
        if (Directory.Exists(outDir) && Directory.EnumerateFileSystemEntries(outDir).Any())
        {
            throw new InvalidOperationException("çıktı klasörü boş değil; üzerine yazılmaz: " + outDir);
        }

        Directory.CreateDirectory(outDir);
        var signing = req(args, "--imza-durumu");
        string Md(string name) => ToHtml(File.ReadAllText(req(args, name)).Replace("{{SURUM}}", version, StringComparison.Ordinal)
            .Replace("{{IMZA_DURUMU}}", signing, StringComparison.Ordinal));

        var setupName = $"BilgeScan-{version}-Kurulum.exe";
        var portableName = $"BilgeScan-{version}-Tasinabilir.zip";
        File.Copy(req(args, "--kurulum"), Path.Combine(outDir, setupName));
        File.Copy(req(args, "--tasinabilir"), Path.Combine(outDir, portableName));
        File.Copy(req(args, "--lisans"), Path.Combine(outDir, "LICENSE.txt"));
        File.Copy(req(args, "--bildirimler"), Path.Combine(outDir, "THIRD-PARTY-NOTICES.md"));
        // LGPL 2.1 §6: NAPS2.Sdk'nin karşılık gelen kaynak kodu ikiliyle aynı yerden sunulur / corresponding source next to the binaries.
        var lgpl = req(args, "--lgpl-kaynak");
        var lgplName = Path.GetFileName(lgpl);
        File.Copy(lgpl, Path.Combine(outDir, lgplName));

        var sums = new StringBuilder();
        string Sha(string name)
        {
            using var fs = File.OpenRead(Path.Combine(outDir, name));
            var hex = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
            sums.Append(hex).Append("  ").Append(name).Append('\n');
            return hex;
        }

        string Mb(string name) => (new FileInfo(Path.Combine(outDir, name)).Length / 1024d / 1024d)
            .ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));

        var setupSha = Sha(setupName);
        var portableSha = Sha(portableName);
        Sha(lgplName);
        var feedback = req(args, "--geri-bildirim");
        if (!Regex.IsMatch(feedback, @"^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}$"))
        {
            throw new ArgumentException("geçersiz geri bildirim adresi");
        }

        var html = File.ReadAllText(req(args, "--sablon"));
        var map = new Dictionary<string, string>
        {
            ["{{SURUM}}"] = Enc(version),
            ["{{KURULUM_DOSYA}}"] = Enc(setupName),
            ["{{KURULUM_MB}}"] = Enc(Mb(setupName)),
            ["{{KURULUM_SHA}}"] = setupSha,
            ["{{TASINABILIR_DOSYA}}"] = Enc(portableName),
            ["{{TASINABILIR_MB}}"] = Enc(Mb(portableName)),
            ["{{TASINABILIR_SHA}}"] = portableSha,
            ["{{IMZA_NOTU}}"] = Enc(req(args, "--imza-notu")),
            ["{{GERI_BILDIRIM}}"] = Enc(feedback),
            ["{{LGPL_KAYNAK}}"] = Enc(lgplName),
            ["{{KAYNAK_SATIRI}}"] = SourceLine(opt(args, "--kaynak-adresi")),
            ["{{SURUM_NOTLARI}}"] = Md("--notlar"),
            ["{{BILINEN_SORUNLAR}}"] = Md("--sorunlar"),
            ["{{GIZLILIK}}"] = Md("--gizlilik"),
        };
        foreach (var (k, v) in map)
        {
            html = html.Replace(k, v, StringComparison.Ordinal);
        }

        if (html.Contains("{{", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("şablonda doldurulmamış alan kaldı");
        }

        File.WriteAllText(Path.Combine(outDir, "index.html"), html, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outDir, "SHA256SUMS.txt"), sums.ToString(), new UTF8Encoding(false));
        Console.Write(sums);
        Console.WriteLine("SONUC: TAMAM " + outDir);
        return 0;
    }

    private static string Enc(string s) => WebUtility.HtmlEncode(s);

    /// <summary>Kaynak deposu herkese açıksa bağlantı; değilse dürüst ifade / source link only when the repository is public.</summary>
    private static string SourceLine(string? url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return "Kaynak kodu genel yayına hazırlanmaktadır.";
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("kaynak adresi https olmalı");
        }

        return $"Kaynak kodu: <a href=\"{Enc(u.AbsoluteUri)}\">{Enc(u.Host + u.AbsolutePath)}</a>.";
    }

    /// <summary>Sınırlı Markdown → HTML: ## başlık, - madde, paragraf, **kalın**, `kod`. İlk düzey (#) başlık atlanır.</summary>
    internal static string ToHtml(string md)
    {
        var sb = new StringBuilder();
        var inList = false;
        void Close()
        {
            if (inList)
            {
                sb.Append("</ul>\n");
                inList = false;
            }
        }

        foreach (var raw in md.Replace("\r", "", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0 || line.StartsWith("# ", StringComparison.Ordinal))
            {
                Close();
                continue;
            }

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                Close();
                sb.Append("<h3>").Append(Inline(line[3..])).Append("</h3>\n");
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                if (!inList)
                {
                    sb.Append("<ul>\n");
                    inList = true;
                }

                sb.Append("<li>").Append(Inline(line[2..])).Append("</li>\n");
            }
            else
            {
                Close();
                sb.Append("<p>").Append(Inline(line)).Append("</p>\n");
            }
        }

        Close();
        return sb.ToString();
    }

    private static string Inline(string s)
    {
        var e = Enc(s);
        e = Bold().Replace(e, "<strong>$1</strong>");
        return Code().Replace(e, "<code>$1</code>");
    }

    [GeneratedRegex(@"\*\*(.+?)\*\*")]
    private static partial Regex Bold();

    [GeneratedRegex(@"`(.+?)`")]
    private static partial Regex Code();
}
