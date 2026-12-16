using Avalonia.Headless.XUnit;
using Avalonia.Input;
using BilgeScan.App.Services;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Scanning;

/// <summary>P007B: profil yönetimi ve profile özel kısayollar (SİMÜLASYON; gerçek cihaz yok).</summary>
public sealed class ProfileManagementTests
{
    private static readonly ScanDeviceInfo _a = new(ScanDriverKind.Wia, "wia-a", "Tarayıcı A");
    private static readonly ScanDeviceInfo _b = new(ScanDriverKind.Wia, "wia-b", "Tarayıcı B");

    private static KeyGesture G(Key key, KeyModifiers m = KeyModifiers.None) => new(key, m);

    private static ScanProfile Profile(string name, ScanDeviceInfo? device, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        Name = name,
        Scan = new ScanSettings { Driver = device?.Driver ?? ScanDriverKind.Wia, DeviceId = device?.Id, Dpi = 300, ColorMode = ColorModeKind.Color },
    };

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
            TestHelpers.Pump();
        }

        Assert.True(condition(), "condition not met in time");
    }

    // ------------------------------------------------------------ ShortcutMap

    [Fact]
    public void Profile_shortcuts_use_the_same_conflict_rules_and_round_trip()
    {
        var map = new ShortcutMap();
        var p1 = Guid.NewGuid();
        var p2 = Guid.NewGuid();
        Assert.Equal(ShortcutOutcome.Ok, map.TryAssignProfile(p1, G(Key.D1, KeyModifiers.Alt)).Outcome);
        Assert.Equal("Alt+D1", map.ProfileText(p1));

        var clashProfile = map.TryAssignProfile(p2, G(Key.D1, KeyModifiers.Alt));
        Assert.Equal(ShortcutOutcome.Conflict, clashProfile.Outcome);
        Assert.Equal(p1, clashProfile.ConflictsWithProfile);

        var clashAction = map.TryAssignProfile(p2, G(Key.F3));
        Assert.Equal(ShortcutOutcome.Conflict, clashAction.Outcome);
        Assert.Equal(ShortcutAction.ImportFiles, clashAction.ConflictsWith);

        Assert.Equal(ShortcutOutcome.Conflict, map.TryAssign(ShortcutAction.Shelf, G(Key.D1, KeyModifiers.Alt)).Outcome); // eylem profilin tuşunu alamaz
        Assert.Equal(ShortcutOutcome.NeedsModifier, map.TryAssignProfile(p2, G(Key.G)).Outcome);
        Assert.Equal(ShortcutOutcome.Reserved, map.TryAssignProfile(p2, G(Key.C, KeyModifiers.Control)).Outcome);
        Assert.Equal(ShortcutOutcome.Unchanged, map.CheckProfile(p1, G(Key.D1, KeyModifiers.Alt)).Outcome);

        var reloaded = new ShortcutMap();
        reloaded.Load(map.Export());
        Assert.Equal("Alt+D1", reloaded.ProfileText(p1));
        Assert.Equal("F8", reloaded.Text(ShortcutAction.SavePdf));

        reloaded.ClearProfile(p1);
        Assert.Null(reloaded.ProfileText(p1));
        Assert.Null(reloaded.Export());
    }

    [Fact]
    public void Orphaned_and_clashing_stored_profile_shortcuts_are_dropped_on_load()
    {
        var keep = Guid.NewGuid();
        var orphan = Guid.NewGuid();
        var map = new ShortcutMap();
        map.Load(new Dictionary<string, string>
        {
            ["profile:" + keep.ToString("D")] = "Alt+D2",
            ["profile:" + orphan.ToString("D")] = "Alt+D3",
            ["profile:" + Guid.NewGuid().ToString("D")] = "F2",      // eylemle çakışır
            ["profile:bozuk"] = "Alt+D4",
        });
        Assert.Equal(2, map.ProfileGestures.Count);
        map.PruneProfiles([keep]);
        Assert.Equal([keep], map.ProfileGestures.Keys);
    }

    // ------------------------------------------------------------ Görünüm modeli

    [AvaloniaFact]
    public void Duplicate_favorite_and_delete_work_without_a_scanner_and_delete_clears_the_shortcut()
    {
        TestHelpers.ResetGlobals();
        var source = Profile("Fatura", _a) with { AutoDeskew = true, AutoCrop = true, AutoBlankDetect = true };
        var settings = new AppSettings { HasCompletedOnboarding = true, ScanProfiles = new ScanProfileList([source]) };
        var (vm, saved) = TestHelpers.CreateViewModel(settings);
        try
        {
            var row = Assert.Single(vm.ProfileRows);
            vm.BeginProfileShortcutCaptureCommand.Execute(row);
            Assert.True(vm.HandleShortcutKey(Key.D1, KeyModifiers.Alt));
            Assert.Equal("Alt+D1", row.ShortcutText);
            Assert.Equal("Alt+D1", saved.Last().Shortcuts!["profile:" + source.Id.ToString("D")]);

            vm.ToggleProfileFavoriteCommand.Execute(row);
            Assert.True(vm.ProfileRows.Single().IsFavorite);
            Assert.True(saved.Last().ScanProfiles.Single().Favorite);

            vm.DuplicateProfileCommand.Execute(vm.ProfileRows.Single());
            Assert.Equal(2, vm.ProfileRows.Count);
            var copy = vm.SavedProfiles.Single(p => p.Id != source.Id);
            Assert.Equal("Fatura (kopya)", copy.Name);
            Assert.Equal(source.Scan, copy.Scan);   // kendi tarayıcısını ve ayarlarını taşır
            Assert.False(copy.Favorite);
            Assert.Null(AppShortcuts.Live.ProfileText(copy.Id)); // kısayol kopyalanmaz

            // P018A: akıllı tarama anahtarları da (favori gibi tarayıcı/ayar değil) çoğaltmada taşınır
            Assert.True(copy.AutoDeskew);
            Assert.True(copy.AutoCrop);
            Assert.True(copy.AutoBlankDetect);

            // Ayarlar'daki anahtarlar yalnızca bu profili değiştirir, diğerini değil
            vm.ToggleProfileAutoDeskewCommand.Execute(vm.ProfileRows.Single(r => r.Id == copy.Id));
            Assert.False(vm.SavedProfiles.Single(p => p.Id == copy.Id).AutoDeskew);
            Assert.True(vm.SavedProfiles.Single(p => p.Id == source.Id).AutoDeskew);

            var original = vm.ProfileRows.Single(r => r.Id == source.Id);
            vm.ArmProfileDeleteCommand.Execute(original);
            Assert.True(original.IsDeleteArmed);
            vm.ConfirmProfileDeleteCommand.Execute(original);
            Assert.Single(vm.ProfileRows);
            Assert.Null(AppShortcuts.Live.ProfileText(source.Id));
            Assert.DoesNotContain(saved.Last().Shortcuts ?? [], kv => kv.Key.Contains(source.Id.ToString("D"), StringComparison.Ordinal));
        }
        finally
        {
            vm.Dispose();
        }
    }

    [AvaloniaFact]
    public void A_profile_shortcut_that_clashes_with_another_profile_is_refused()
    {
        TestHelpers.ResetGlobals();
        var p1 = Profile("Bir", _a);
        var p2 = Profile("İki", _b);
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true, ScanProfiles = new ScanProfileList([p1, p2]) });
        try
        {
            vm.BeginProfileShortcutCaptureCommand.Execute(vm.ProfileRows[0]);
            Assert.True(vm.HandleShortcutKey(Key.D1, KeyModifiers.Alt));
            vm.BeginProfileShortcutCaptureCommand.Execute(vm.ProfileRows[1]);
            Assert.True(vm.HandleShortcutKey(Key.D1, KeyModifiers.Alt));
            Assert.Contains("Bir", vm.ShortcutMessage, StringComparison.Ordinal);
            Assert.True(vm.IsCapturingShortcut);
            Assert.Null(AppShortcuts.Live.ProfileText(vm.ProfileRows[1].Id));
        }
        finally
        {
            vm.Dispose();
        }
    }

    // ------------------------------------------------------------ Doğrudan tarama

    [AvaloniaFact]
    public async Task Profile_shortcut_starts_the_scan_directly_with_the_profiles_own_scanner()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeScannerService(_a, _b) { Capabilities = new ScanDeviceCapabilities([PaperSourceKind.Flatbed], [150, 300], [ColorModeKind.Color, ColorModeKind.Grayscale], [PaperSizeKind.A4]) };
        var p = Profile("B ile", _b);
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true, ScanProfiles = new ScanProfileList([p]) }, scanner: fake);
        try
        {
            await vm.RefreshDevicesAsync();
            Assert.Equal(_a, vm.ScanPanel.SelectedDevice); // ilk cihaz seçili
            await vm.ScanWithProfileAsync(p.Id);
            await WaitUntil(() => fake.ScanCalls == 1 && vm.Pages.Count > 0);
            Assert.Equal(_b, vm.ScanPanel.SelectedDevice);
            Assert.False(vm.IsWelcomeVisible);
        }
        finally
        {
            vm.Dispose();
        }
    }

    [AvaloniaFact]
    public async Task Missing_device_warns_and_never_scans_with_another_device()
    {
        TestHelpers.ResetGlobals();
        var fake = new FakeScannerService(_a);
        var p = Profile("B ile", _b); // B bağlı değil
        var (vm, _) = TestHelpers.CreateViewModel(new AppSettings { HasCompletedOnboarding = true, ScanProfiles = new ScanProfileList([p]) }, scanner: fake);
        try
        {
            await vm.RefreshDevicesAsync();
            await vm.ScanWithProfileAsync(p.Id);
            await Task.Delay(100);
            TestHelpers.Pump();
            Assert.Equal(0, fake.ScanCalls);
            Assert.Equal(_a, vm.ScanPanel.SelectedDevice);
            Assert.Empty(vm.Pages);
            Assert.True(vm.HasScanMessage);
            Assert.Contains("B ile", vm.ScanMessageTitle, StringComparison.Ordinal);
            Assert.Contains("başka bir cihaz kullanılmadı", vm.ScanMessageBody, StringComparison.Ordinal);

            var noDevice = Profile("Cihazsız", null);
            vm.SavedProfiles.Add(noDevice);
            await vm.ScanWithProfileAsync(noDevice.Id);
            Assert.Equal(0, fake.ScanCalls);
        }
        finally
        {
            vm.Dispose();
        }
    }
}
