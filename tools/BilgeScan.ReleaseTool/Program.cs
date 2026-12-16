using System.Security.Cryptography;
using System.Text.Json;
using BilgeScan.Core.Updates;

// Bilge Scan yayın aracı (P008A). Kullanım / usage:
//   anahtar-uret --ozel <dosya.pem> --acik <dosya.txt> [--test]
//       Parola BILGESCAN_IMZA_PAROLA ortam değişkeninden (en az 16 karakter). --test: parolasız test anahtarı (yalnızca yerel testler).
//   imzala --klasor <kanal klasörü> --kanal stable|beta --anahtar <ozel.pem> --kimlik <keyId> [--sira N|auto] [--gecerlilik-gun 180]
//          [--min-surum S] [--urun bilge-scan] [--paket PiaTeknoloji.BilgeScan] [--os win] [--arch x64] [--test]
//   dogrula --klasor <kanal klasörü> --kanal stable|beta --acik <acik.txt> --kimlik <keyId> [--urun ...] [--paket ...] [--os] [--arch]
//   sayfa --sablon <index.template.html> --surum S --kurulum <Setup.exe> --tasinabilir <Portable.zip> --notlar <md> --sorunlar <md>
//         --gizlilik <md> --imza-durumu <metin> --imza-notu <metin> --geri-bildirim <adres> --lisans <LICENSE> --bildirimler <md> --lgpl-kaynak <tar.gz> [--kaynak-adresi https://...]
//         --cikti <yeni klasör>   (Beta indirme sayfası; var olan dosyaların üzerine yazmaz)
// Çıkış kodu: 0 tamam, 1 hata, 2 kullanım.
return Run(args);

static int Run(string[] args)
{
    if (args.Length == 0)
    {
        Console.Error.WriteLine("kullanım: anahtar-uret | imzala | dogrula (ayrıntı: Program.cs başı)");
        return 2;
    }

    try
    {
        return args[0] switch
        {
            "anahtar-uret" => KeyGen(args),
            "imzala" => Sign(args),
            "dogrula" => Verify(args),
            "sayfa" => DownloadPage.Build(args, Req, Opt),
            _ => Usage(),
        };
    }
    catch (Exception ex) when (ex is IOException or CryptographicException or ArgumentException or InvalidOperationException or JsonException)
    {
        Console.Error.WriteLine("HATA: " + ex.Message);
        return 1;
    }
}

static int Usage()
{
    Console.Error.WriteLine("bilinmeyen komut");
    return 2;
}

static string? Opt(string[] args, string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

static string Req(string[] args, string name) => Opt(args, name) ?? throw new ArgumentException($"{name} gerekli");

static UpdateTarget TargetOf(string[] args)
{
    var channel = Req(args, "--kanal");
    if (!UpdateChannels.IsKnown(channel))
    {
        throw new ArgumentException("kanal stable veya beta olmalı");
    }

    return new UpdateTarget(Opt(args, "--urun") ?? "bilge-scan", Opt(args, "--paket") ?? "PiaTeknoloji.BilgeScan",
        Opt(args, "--os") ?? "win", Opt(args, "--arch") ?? "x64", channel);
}

static string Password(string[] args)
{
    if (args.Contains("--test"))
    {
        return "pia-yerel-test-anahtari-parolasi";
    }

    var pw = Environment.GetEnvironmentVariable("BILGESCAN_IMZA_PAROLA");
    if (string.IsNullOrEmpty(pw) || pw.Length < 16)
    {
        throw new InvalidOperationException("BILGESCAN_IMZA_PAROLA en az 16 karakter olmalı");
    }

    return pw;
}

static int KeyGen(string[] args)
{
    var priv = Req(args, "--ozel");
    var pub = Req(args, "--acik");
    if (File.Exists(priv))
    {
        throw new InvalidOperationException("özel anahtar dosyası zaten var; üzerine yazılmaz");
    }

    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var pbe = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000);
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(priv))!);
    File.WriteAllText(priv, key.ExportEncryptedPkcs8PrivateKeyPem(Password(args), pbe));
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(pub))!);
    var spki = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    File.WriteAllText(pub, spki);
    Console.WriteLine($"acik-anahtar={spki}");
    Console.WriteLine($"acik-anahtar-sha256={Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()))}");
    return 0;
}

static int Sign(string[] args)
{
    var folder = Req(args, "--klasor");
    var target = TargetOf(args);
    var keyId = Req(args, "--kimlik");
    using var key = ECDsa.Create();
    key.ImportFromEncryptedPem(File.ReadAllText(Req(args, "--anahtar")), Password(args));
    var manifestPath = Path.Combine(folder, UpdateChannels.ManifestFileName(target.VelopackChannel));
    long sequence;
    var seqArg = Opt(args, "--sira") ?? "auto";
    if (seqArg == "auto")
    {
        sequence = 1;
        if (File.Exists(manifestPath))
        {
            var old = JsonSerializer.Deserialize(File.ReadAllBytes(manifestPath), UpdateJsonContext.Default.UpdateManifest);
            sequence = (old?.Sequence ?? 0) + 1;
        }
    }
    else
    {
        sequence = long.Parse(seqArg, System.Globalization.CultureInfo.InvariantCulture);
    }

    var days = int.Parse(Opt(args, "--gecerlilik-gun") ?? "180", System.Globalization.CultureInfo.InvariantCulture);
    var manifest = UpdateManifestBuilder.Build(folder, target, sequence, DateTimeOffset.UtcNow, TimeSpan.FromDays(days), Opt(args, "--min-surum"));
    if (manifest.Packages.Count == 0)
    {
        throw new InvalidOperationException("kanal klasöründe paket yok");
    }

    var bytes = UpdateManifestBuilder.Serialize(manifest);
    var sig = UpdateManifestBuilder.Sign(bytes, key, keyId);
    // Önce kendi kendini doğrula, sonra yaz (yarım/yanlış manifest yayımlanmasın) / self-verify before writing
    var check = UpdateManifestVerifier.Verify(bytes, sig, [new UpdateTrustKey(keyId, key.ExportSubjectPublicKeyInfo())], target, 0,
        DateTimeOffset.UtcNow);
    if (!check.IsValid)
    {
        throw new InvalidOperationException("öz doğrulama başarısız: " + check.Detail);
    }

    var tmp = manifestPath + ".tmp";
    File.WriteAllBytes(tmp, bytes);
    File.WriteAllBytes(manifestPath + ".sig", sig);
    File.Move(tmp, manifestPath, overwrite: true);
    Console.WriteLine($"manifest={manifestPath} sira={sequence} paket={manifest.Packages.Count} kurulum={manifest.Installers.Count} bitis={manifest.ExpiresAt:O}");
    return 0;
}

static int Verify(string[] args)
{
    var folder = Req(args, "--klasor");
    var target = TargetOf(args);
    var keys = new[] { UpdateTrustKey.FromBase64(Req(args, "--kimlik"), File.ReadAllText(Req(args, "--acik")).Trim()) };
    var manifestPath = Path.Combine(folder, UpdateChannels.ManifestFileName(target.VelopackChannel));
    var bytes = File.ReadAllBytes(manifestPath);
    var check = UpdateManifestVerifier.Verify(bytes, File.ReadAllBytes(manifestPath + ".sig"), keys, target, 0, DateTimeOffset.UtcNow);
    Console.WriteLine($"imza={check.Verdict} {check.Detail}");
    if (!check.IsValid)
    {
        return 1;
    }

    var bad = 0;
    foreach (var f in check.Manifest!.Packages.Append(check.Manifest.Feed).Concat(check.Manifest.Installers))
    {
        var path = Path.Combine(folder, f.File);
        var ok = File.Exists(path) && new FileInfo(path).Length == f.Size
            && UpdateManifestVerifier.HashEquals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), f.Sha256);
        Console.WriteLine($"{(ok ? "TAMAM" : "HATA ")} {f.File}");
        bad += ok ? 0 : 1;
    }

    Console.WriteLine(bad == 0 ? "SONUC: TAMAM" : $"SONUC: HATA ({bad} dosya)");
    return bad == 0 ? 0 : 1;
}
