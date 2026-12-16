namespace BilgeScan.Core.Updates;

/// <summary>Kullanıcının kanal tercihi / user channel preference.</summary>
public enum UpdateChannelPreference
{
    /// <summary>Kurulu paketin kanalı (Beta paketi → beta) / the installed package's channel.</summary>
    Automatic,
    Stable,
    Beta,
}

/// <summary>
/// PİA dağıtım standardı: kanal ve adres düzeni (ürün / platform / mimari / kanal). Velopack kanalı <c>{os}-{arch}-{kanal}</c>,
/// güncelleme klasörü <c>{taban}/v1/{ürün}/{os}-{arch}/{kanal}/</c>. Gelecekteki PİA ürünleri aynı düzeni kullanır.
/// PİA distribution standard for channel names and URL layout (product / platform / arch / channel).
/// </summary>
public static class UpdateChannels
{
    public const string Stable = "stable";
    public const string Beta = "beta";

    /// <summary>Üretim güncelleme sunucusu / production update host.</summary>
    public const string ProductionBaseUrl = "https://update.piateknoloji.net";

    public const string ManifestPrefix = "pia-manifest.";

    public static string VelopackChannel(string os, string arch, string channel) => $"{os}-{arch}-{channel}";

    public static bool IsKnown(string channel) => channel is Stable or Beta;

    /// <summary>Velopack kanal adından yayın kanalını çıkarır (ör. <c>win-x64-beta</c> → <c>beta</c>) / channel from a Velopack channel.</summary>
    public static string? FromVelopackChannel(string? velopackChannel)
    {
        if (string.IsNullOrEmpty(velopackChannel))
        {
            return null;
        }

        var last = velopackChannel[(velopackChannel.LastIndexOf('-') + 1)..];
        return IsKnown(last) ? last : null;
    }

    /// <summary>Tercih ve kurulu kanaldan etkin kanal / effective channel from preference and installed channel.</summary>
    public static string Resolve(UpdateChannelPreference preference, string? installedChannel) => preference switch
    {
        UpdateChannelPreference.Stable => Stable,
        UpdateChannelPreference.Beta => Beta,
        _ => installedChannel is { } c && IsKnown(c) ? c : Stable,
    };

    /// <summary>Kanal klasörünün adresi (sonunda <c>/</c>) / channel folder URL (trailing slash).</summary>
    public static Uri ChannelFolder(Uri baseUri, string product, string os, string arch, string channel)
    {
        var root = baseUri.AbsoluteUri.TrimEnd('/');
        return new Uri($"{root}/v1/{product}/{os}-{arch}/{channel}/");
    }

    public static string ManifestFileName(string velopackChannel) => $"{ManifestPrefix}{velopackChannel}.json";

    public static string SignatureFileName(string velopackChannel) => ManifestFileName(velopackChannel) + ".sig";

    public static string FeedFileName(string velopackChannel) => $"releases.{velopackChannel}.json";

    /// <summary>
    /// Adres politikası: üretimde yalnızca HTTPS. Yalnızca test derlemesinde, yalnızca geri döngü (127.0.0.1/localhost) için
    /// düz HTTP'ye izin verilir. URL policy: HTTPS only; plain HTTP to loopback only when explicitly allowed (test builds).
    /// </summary>
    public static bool IsAllowedUri(Uri uri, bool allowLoopbackHttp)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            return true;
        }

        return allowLoopbackHttp && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
    }
}
