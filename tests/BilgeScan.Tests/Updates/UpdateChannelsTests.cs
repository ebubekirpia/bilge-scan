using BilgeScan.Core.Updates;
using BilgeScan.Infrastructure;
using BilgeScan.Infrastructure.Settings;

namespace BilgeScan.Tests.Updates;

/// <summary>P008A: PİA dağıtım standardı (kanal/adres), adres politikası, taşınabilir veri konumu, durum dosyası.</summary>
public sealed class UpdateChannelsTests
{
    [Fact]
    public void Channel_names_and_layout_follow_the_pia_standard()
    {
        Assert.Equal("win-x64-beta", UpdateChannels.VelopackChannel("win", "x64", "beta"));
        Assert.Equal("beta", UpdateChannels.FromVelopackChannel("win-x64-beta"));
        Assert.Equal("stable", UpdateChannels.FromVelopackChannel("osx-arm64-stable"));
        Assert.Null(UpdateChannels.FromVelopackChannel("win"));
        Assert.Equal("https://update.piateknoloji.net/v1/bilge-scan/win-x64/beta/",
            UpdateChannels.ChannelFolder(new Uri(UpdateChannels.ProductionBaseUrl), "bilge-scan", "win", "x64", "beta").AbsoluteUri);
        Assert.Equal("pia-manifest.win-x64-beta.json", UpdateChannels.ManifestFileName("win-x64-beta"));
        Assert.Equal("pia-manifest.win-x64-beta.json.sig", UpdateChannels.SignatureFileName("win-x64-beta"));
        Assert.Equal("releases.win-x64-beta.json", UpdateChannels.FeedFileName("win-x64-beta"));
    }

    [Theory]
    [InlineData(UpdateChannelPreference.Automatic, "beta", "beta")]
    [InlineData(UpdateChannelPreference.Automatic, null, "stable")]
    [InlineData(UpdateChannelPreference.Automatic, "nightly", "stable")]
    [InlineData(UpdateChannelPreference.Stable, "beta", "stable")]
    [InlineData(UpdateChannelPreference.Beta, "stable", "beta")]
    public void Effective_channel(UpdateChannelPreference pref, string? installed, string expected) =>
        Assert.Equal(expected, UpdateChannels.Resolve(pref, installed));

    [Theory]
    [InlineData("https://update.piateknoloji.net/v1/", false, true)]
    [InlineData("http://update.piateknoloji.net/v1/", false, false)]
    [InlineData("http://update.piateknoloji.net/v1/", true, false)]
    [InlineData("http://127.0.0.1:47811/", false, false)]
    [InlineData("http://127.0.0.1:47811/", true, true)]
    [InlineData("http://localhost:47811/", true, true)]
    [InlineData("https://user:pass@update.piateknoloji.net/", false, false)]
    [InlineData("ftp://update.piateknoloji.net/", true, false)]
    [InlineData("file:///C:/updates/", true, false)]
    public void Only_https_is_allowed_and_plain_http_only_for_loopback_in_test_builds(string url, bool allowLoopback, bool expected) =>
        Assert.Equal(expected, UpdateChannels.IsAllowedUri(new Uri(url), allowLoopback));

    [Fact]
    public void Velopack_portable_layout_keeps_data_next_to_current_so_updates_never_touch_it()
    {
        var root = Directory.CreateTempSubdirectory("bs-portable-").FullName;
        try
        {
            var current = Directory.CreateDirectory(Path.Combine(root, "current")).FullName;
            var user = Path.Combine(root, "user");
            Assert.False(AppPaths.Detect(current, user).IsPortable); // işaret yok: kurulu
            File.WriteAllText(Path.Combine(root, AppPaths.VelopackPortableMarkerFileName), "");
            var paths = AppPaths.Detect(current + Path.DirectorySeparatorChar, user);
            Assert.True(paths.IsPortable);
            Assert.Equal(Path.Combine(root, "Data"), paths.DataDirectory);
            Assert.Equal(Path.Combine(root, "Data", "guncelleme-durumu.json"), paths.UpdateStateFile);

            // eski portable.txt düzeni aynen çalışır / legacy layout unchanged
            File.WriteAllText(Path.Combine(current, AppPaths.PortableMarkerFileName), "");
            Assert.Equal(Path.Combine(current, "Data"), AppPaths.Detect(current, user).DataDirectory);

            // başka adlı klasörde .portable dikkate alınmaz
            var other = Directory.CreateDirectory(Path.Combine(root, "app-1.0")).FullName;
            Assert.False(AppPaths.Detect(other, user).IsPortable);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void State_store_round_trips_and_treats_corrupt_files_as_empty()
    {
        var dir = Directory.CreateTempSubdirectory("bs-state-").FullName;
        try
        {
            var path = Path.Combine(dir, "Data", "guncelleme-durumu.json");
            var store = new UpdateStateStore(path);
            Assert.Equal(0, store.Load().LastSequence("win-x64-beta"));
            store.Save(store.Load().WithSequence("win-x64-beta", 9));
            Assert.Equal(9, new UpdateStateStore(path).Load().LastSequence("win-x64-beta"));
            File.WriteAllText(path, "{bozuk");
            Assert.Equal(0, store.Load().LastSequence("win-x64-beta"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Disk_policy_reserves_room_for_download_extract_and_backup() =>
        Assert.Equal((100L * 3) + (64L * 1024 * 1024), UpdateDiskPolicy.RequiredBytes(100));
}

public sealed class UpdateDeltaPlanTests
{
    [Theory]
    [InlineData(true, 1, 10L, 100L, 10, 1)]   // normal delta
    [InlineData(true, 1, 10L, 100L, -1, 0)]   // --delta-yok: Velopack tam paket indirir
    [InlineData(false, 1, 10L, 100L, 10, 0)]  // taban paket yok
    [InlineData(true, 11, 10L, 100L, 10, 0)]  // sınır aşıldı
    [InlineData(true, 2, 150L, 100L, 10, 0)]  // deltalar tam paketten büyük
    [InlineData(true, 0, 0L, 100L, 10, 0)]
    public void Planned_delta_count_mirrors_velopack_fallback(bool hasBase, int count, long size, long full, int max, int expected) =>
        Assert.Equal(expected, BilgeScan.App.Updates.UpdateService.PlannedDeltaCount(hasBase, count, size, full, max));
}
