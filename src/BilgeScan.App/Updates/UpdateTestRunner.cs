#if BILGESCAN_UPDATE_TEST
using System.Text.Json;
using BilgeScan.Core.Updates;
using BilgeScan.Infrastructure;
using BilgeScan.Infrastructure.Settings;

namespace BilgeScan.App.Updates;

/// <summary>
/// YALNIZCA güncelleme test derlemesi (P008A): arayüz açmadan güncelleme akışını çalıştırır ve sonucu JSON yazar. Uçtan uca
/// Windows testleri (kurulu/taşınabilir, tam/delta, kesinti, bozuk paket, disk, kanal) bunu kullanır. Üretim ikilisinde yoktur.
/// Test-build only: runs the update flow headless and writes a JSON result for the isolated end-to-end tests.
///   --guncelleme-testi sonuc.json [--kanal stable|beta] [--uygula] [--delta-yok] [--bos-alan BAYT]
///   --surum-yaz sonuc.json
/// </summary>
internal static class UpdateTestRunner
{
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        var output = Value(args, "--guncelleme-testi");
        var versionOut = Value(args, "--surum-yaz");
        if (output is null && versionOut is null)
        {
            return false;
        }

        var paths = AppPaths.Detect();
        var service = new UpdateService(new UpdateServiceOptions
        {
            BaseUri = UpdateTrustStore.BaseUri,
            Keys = UpdateTrustStore.Keys,
            StateStore = new UpdateStateStore(paths.UpdateStateFile),
            AllowLoopbackHttp = UpdateTrustStore.AllowLoopbackHttp,
            DisableDeltas = args.Contains("--delta-yok"),
            FreeSpace = long.TryParse(Value(args, "--bos-alan"), out var free) ? _ => free : null,
        });

        if (versionOut is not null)
        {
            Write(versionOut, new Dictionary<string, object?>
            {
                ["surum"] = service.CurrentVersion,
                ["kurulu"] = service.IsInstalled,
                ["tasinabilir"] = service.IsPortable,
                ["kanal"] = service.InstalledChannel,
                ["veriKlasoru"] = paths.DataDirectory,
                ["uygulamaKlasoru"] = AppContext.BaseDirectory,
            });
            return true;
        }

        var preference = Value(args, "--kanal") switch
        {
            "stable" => UpdateChannelPreference.Stable,
            "beta" => UpdateChannelPreference.Beta,
            _ => UpdateChannelPreference.Automatic,
        };
        var phase = service.CheckForUpdatesAsync(preference).GetAwaiter().GetResult();
        // P009D: indirme yalnızca açık komutla — bu test aracı da kullanıcının "indir" dediği anı taklit eder, otomatik değil.
        if (phase == UpdatePhase.Available && args.Contains("--indir") && service.Offer is { } offer)
        {
            var consent = new UpdateDownloadConsent(offer.Version, offer.Channel, offer.ManifestSequence,
                AuthorizeFullFallback: args.Contains("--tam-paket-onayla"), ManifestFingerprint: offer.ManifestFingerprint);
            phase = service.DownloadAsync(consent).GetAwaiter().GetResult();
        }

        // Test-only: simulate declining, then explicitly approving the full fallback within the same session.
        var fallbackPhase = phase;
        if (phase == UpdatePhase.FullFallbackBlocked && args.Contains("--sonra-tam-onayla") && service.Offer is { } fallback)
        {
            phase = service.DownloadAsync(new UpdateDownloadConsent(fallback.Version, fallback.Channel,
                fallback.ManifestSequence, true, fallback.ManifestFingerprint)).GetAwaiter().GetResult();
        }
        var applied = args.Contains("--uygula") && service.ApplyOnExitIfReady(service.AvailableVersion);
        Write(output!, new Dictionary<string, object?>
        {
            ["durum"] = phase.ToString(),
            ["ilkDurum"] = fallbackPhase.ToString(),
            ["surum"] = service.CurrentVersion,
            ["yeniSurum"] = service.AvailableVersion,
            ["kanal"] = service.ActiveChannel,
            ["kurulu"] = service.IsInstalled,
            ["tasinabilir"] = service.IsPortable,
            ["guvenlikGuncellemesi"] = service.IsSecurityUpdate,
            ["ayrinti"] = service.LastDetail,
            ["kapanincaKuruluyor"] = applied,
            ["deltaSayisi"] = service.DeltaCount,
            ["sonSira"] = new UpdateStateStore(paths.UpdateStateFile).Load().Sequences,
            ["veriKlasoru"] = paths.DataDirectory,
        });
        exitCode = phase is UpdatePhase.Ready or UpdatePhase.UpToDate or UpdatePhase.Available ? 0 : 2;
        return true;
    }

    private static string? Value(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>
    /// Kaynak üretimli bağlam nesne içindeki int vb. türleri tanımadığı için (ilk Windows e2e'de çıkış 0xE0434352) değerler
    /// Utf8JsonWriter ile türüne göre elle yazılır. Written by hand: the source-gen context rejected boxed ints.
    /// </summary>
    internal static void Write(string path, Dictionary<string, object?> data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        using var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        w.WriteStartObject();
        foreach (var (key, value) in data)
        {
            w.WritePropertyName(key);
            WriteValue(w, value);
        }

        w.WriteEndObject();
    }

    private static void WriteValue(Utf8JsonWriter w, object? value)
    {
        switch (value)
        {
            case null:
                w.WriteNullValue();
                break;
            case bool b:
                w.WriteBooleanValue(b);
                break;
            case int i:
                w.WriteNumberValue(i);
                break;
            case long l:
                w.WriteNumberValue(l);
                break;
            case System.Collections.IDictionary map:
                w.WriteStartObject();
                foreach (System.Collections.DictionaryEntry e in map)
                {
                    w.WritePropertyName(e.Key.ToString() ?? string.Empty);
                    WriteValue(w, e.Value);
                }

                w.WriteEndObject();
                break;
            default:
                w.WriteStringValue(value.ToString());
                break;
        }
    }
}
#endif
