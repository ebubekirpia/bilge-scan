using System.Reflection;
using BilgeScan.Core.Updates;

namespace BilgeScan.App.Updates;

/// <summary>
/// Güvenilen güncelleme yayıncı anahtarları ve sunucu. Üretim anahtarı PİA Teknoloji'nin anahtar töreninde üretilir; özel anahtar
/// yalnızca yayın bilgisayarında (parola korumalı, depo dışında) tutulur, burada YALNIZCA açık anahtar bulunur. Uygulamada hiçbir
/// gizli bilgi (Cloudflare erişim anahtarı vb.) yoktur. Anahtar değişimi: yeni anahtar listeye eklenir, eskisi bir sürüm sonra çıkarılır.
/// Trusted publisher keys (public only) and the update host. No secrets ship in the app. Rotation: add new key, drop old later.
/// </summary>
internal static class UpdateTrustStore
{
    /// <summary>Ürün ve paket kimlikleri (PİA dağıtım standardı) / product and pack ids.</summary>
    public const string Product = "bilge-scan";

    public const string ProductionPackId = "PiaTeknoloji.BilgeScan";

    /// <summary>Velopack paket kimliği; test derlemesi yalıtılmış ayrı kimlik kullanabilir / pack id (test builds may isolate).</summary>
    public static string PackId
    {
        get
        {
#if BILGESCAN_UPDATE_TEST
            var test = typeof(UpdateTrustStore).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "BilgeScanUpdateTestPackId")?.Value;
            if (!string.IsNullOrEmpty(test))
            {
                return test;
            }
#endif
            return ProductionPackId;
        }
    }

    /// <summary>
    /// Üretim açık anahtarları (keyId → SubjectPublicKeyInfo Base64). Boşsa otomatik güncelleme devre dışıdır (yayın öncesi
    /// anahtar töreni yapılmadı). Production public keys; empty means updates are disabled until the key ceremony.
    /// </summary>
    /// <remarks>
    /// pia-bilgescan-2026-1: anahtar töreni 2026-12-10 (proje sahibi; özel anahtar yalnızca yayın bilgisayarında, parolalı).
    /// SPKI SHA-256 = 3E47406846E33561546B017B5CC4152D736D3277478729774FA1759AEA04A3CC (testle sabitlenir).
    /// </remarks>
    private static readonly (string KeyId, string Spki)[] ProductionKeys =
    [
        ("pia-bilgescan-2026-1",
            "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEYyKnGg9W2Lyc00QEfhCdjJdsPu/CLe4kEStP4xlEnPZxE//PRFoFHysWRFmEKMyyB2lMl5mMvgXb2/7eUg9c4Q=="),
    ];

    public static IReadOnlyList<UpdateTrustKey> Keys
    {
        get
        {
#if BILGESCAN_UPDATE_TEST
            var test = typeof(UpdateTrustStore).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "BilgeScanUpdateTestPublicKey")?.Value;
            if (!string.IsNullOrEmpty(test))
            {
                return [UpdateTrustKey.FromBase64("pia-test", test)];
            }
#endif
            return ProductionKeys.Select(k => UpdateTrustKey.FromBase64(k.KeyId, k.Spki)).ToArray();
        }
    }

    /// <summary>Güncelleme sunucusu; test derlemesinde yalnızca geri döngü adresine yönlendirilebilir / update host.</summary>
    public static Uri BaseUri
    {
        get
        {
#if BILGESCAN_UPDATE_TEST
            var over = Environment.GetEnvironmentVariable("BILGESCAN_UPDATE_URL");
            if (Uri.TryCreate(over, UriKind.Absolute, out var u) && UpdateChannels.IsAllowedUri(u, allowLoopbackHttp: true))
            {
                return u;
            }
#endif
            return new Uri(UpdateChannels.ProductionBaseUrl);
        }
    }

    public static bool AllowLoopbackHttp =>
#if BILGESCAN_UPDATE_TEST
        true;
#else
        false;
#endif

    public static bool IsTestBuild =>
#if BILGESCAN_UPDATE_TEST
        true;
#else
        false;
#endif
}
