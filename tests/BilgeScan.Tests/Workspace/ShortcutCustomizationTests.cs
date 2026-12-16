using Avalonia.Headless.XUnit;
using Avalonia.Input;
using BilgeScan.App.Localization;
using BilgeScan.App.Services;
using BilgeScan.App.ViewModels;
using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Tests.Support;

namespace BilgeScan.Tests.Workspace;

/// <summary>OI-17: özelleştirilebilir klavye kısayolları / customizable keyboard shortcuts.</summary>
public sealed class ShortcutCustomizationTests
{
    private static KeyGesture G(Key key, KeyModifiers m = KeyModifiers.None) => new(key, m);

    [Fact]
    public void Defaults_are_unchanged_and_unique()
    {
        var map = new ShortcutMap();
        Assert.False(map.HasCustom);
        Assert.Null(map.Export());
        Assert.Equal("F2", map.Text(ShortcutAction.Scan));
        Assert.Equal("F8 / Ctrl+S", map.TextAll(ShortcutAction.SavePdf));
        Assert.Equal("F3 / Ctrl+O", map.TextAll(ShortcutAction.ImportFiles));
        Assert.Equal(map.Gestures.Count, map.Gestures.Values.Select(g => g.ToString()).Distinct().Count());
    }

    [Fact]
    public void A_valid_assignment_is_applied_exported_and_reloaded()
    {
        var map = new ShortcutMap();
        var raised = 0;
        map.Changed += (_, _) => raised++;
        var result = map.TryAssign(ShortcutAction.Scan, G(Key.K, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(ShortcutOutcome.Ok, result.Outcome);
        Assert.Equal(1, raised);
        Assert.Equal("Ctrl+Shift+K", map.Text(ShortcutAction.Scan));
        var stored = map.Export();
        Assert.NotNull(stored);

        var reloaded = new ShortcutMap();
        reloaded.Load(stored);
        Assert.Equal("Ctrl+Shift+K", reloaded.Text(ShortcutAction.Scan));
        Assert.True(reloaded.IsCustom(ShortcutAction.Scan));
        Assert.Equal("F3", reloaded.Text(ShortcutAction.ImportFiles));
    }

    [Fact]
    public void Single_keys_and_alt_combinations_are_allowed()
    {
        var map = new ShortcutMap();
        Assert.Equal(ShortcutOutcome.Ok, map.TryAssign(ShortcutAction.Shelf, G(Key.F10)).Outcome);
        Assert.Equal(ShortcutOutcome.Ok, map.TryAssign(ShortcutAction.Home, G(Key.H, KeyModifiers.Alt)).Outcome);
        Assert.Equal("F10", map.Text(ShortcutAction.Shelf));
        Assert.Equal("Alt+H", map.Text(ShortcutAction.Home));
    }

    [Fact]
    public void Conflicts_inside_the_app_are_detected_and_nothing_changes()
    {
        var map = new ShortcutMap();
        var clash = map.TryAssign(ShortcutAction.Scan, G(Key.F3));
        Assert.Equal(ShortcutOutcome.Conflict, clash.Outcome);
        Assert.Equal(ShortcutAction.ImportFiles, clash.ConflictsWith);
        Assert.Equal("F2", map.Text(ShortcutAction.Scan));

        // Ek kısayol (Ctrl+S → PDF kaydet) başka eyleme atanamaz
        var alt = map.TryAssign(ShortcutAction.Scan, G(Key.S, KeyModifiers.Control));
        Assert.Equal(ShortcutOutcome.Conflict, alt.Outcome);
        Assert.Equal(ShortcutAction.SavePdf, alt.ConflictsWith);
        Assert.False(map.HasCustom);
    }

    [Theory]
    [InlineData(Key.OemPlus, KeyModifiers.Control)]
    [InlineData(Key.D0, KeyModifiers.Control)]
    [InlineData(Key.OemComma, KeyModifiers.Control)]
    [InlineData(Key.F1, KeyModifiers.None)]
    [InlineData(Key.C, KeyModifiers.Control)]
    [InlineData(Key.F4, KeyModifiers.Alt)]
    public void Reserved_shortcuts_are_refused(Key key, KeyModifiers modifiers)
    {
        var map = new ShortcutMap();
        Assert.Equal(ShortcutOutcome.Reserved, map.TryAssign(ShortcutAction.Scan, G(key, modifiers)).Outcome);
        Assert.False(map.HasCustom);
    }

    [Theory]
    [InlineData(Key.LeftCtrl, KeyModifiers.Control, ShortcutOutcome.ModifierOnly)]
    [InlineData(Key.Enter, KeyModifiers.None, ShortcutOutcome.KeyNotAllowed)]
    [InlineData(Key.Space, KeyModifiers.Control, ShortcutOutcome.KeyNotAllowed)]
    [InlineData(Key.Left, KeyModifiers.None, ShortcutOutcome.KeyNotAllowed)]
    [InlineData(Key.Escape, KeyModifiers.None, ShortcutOutcome.KeyNotAllowed)]
    [InlineData(Key.K, KeyModifiers.None, ShortcutOutcome.NeedsModifier)]
    [InlineData(Key.D5, KeyModifiers.Shift, ShortcutOutcome.NeedsModifier)]
    public void Typing_navigation_and_modifier_only_keys_are_refused(Key key, KeyModifiers modifiers, ShortcutOutcome expected)
    {
        var map = new ShortcutMap();
        Assert.Equal(expected, map.TryAssign(ShortcutAction.Scan, G(key, modifiers)).Outcome);
        Assert.False(map.HasCustom);
    }

    [Fact]
    public void Escape_stays_fixed_and_cannot_be_reassigned()
    {
        var map = new ShortcutMap();
        Assert.Equal(ShortcutOutcome.Reserved, map.TryAssign(ShortcutAction.Cancel, G(Key.F10)).Outcome);
        Assert.Equal("Esc", map.Text(ShortcutAction.Cancel));
    }

    [Fact]
    public void Reset_one_and_reset_all_return_to_defaults()
    {
        var map = new ShortcutMap();
        map.TryAssign(ShortcutAction.Scan, G(Key.F10));
        map.TryAssign(ShortcutAction.Undo, G(Key.U, KeyModifiers.Control));
        map.Reset(ShortcutAction.Scan);
        Assert.Equal("F2", map.Text(ShortcutAction.Scan));
        Assert.True(map.IsCustom(ShortcutAction.Undo));
        map.ResetAll();
        Assert.Equal("Ctrl+Z", map.Text(ShortcutAction.Undo));
        Assert.Null(map.Export());
    }

    [Fact]
    public void Swapping_requires_a_free_slot_and_a_default_assignment_is_not_stored()
    {
        var map = new ShortcutMap();
        Assert.Equal(ShortcutOutcome.Ok, map.TryAssign(ShortcutAction.Scan, G(Key.F10)).Outcome);
        Assert.Equal(ShortcutOutcome.Ok, map.TryAssign(ShortcutAction.ImportFiles, G(Key.F2)).Outcome);
        Assert.Equal(ShortcutOutcome.Ok, map.TryAssign(ShortcutAction.Scan, G(Key.F3)).Outcome);
        Assert.Equal("F3", map.Text(ShortcutAction.Scan));
        Assert.Equal("F2", map.Text(ShortcutAction.ImportFiles));
        // Varsayılana geri atama saklanan değişiklikleri azaltır
        Assert.Equal(ShortcutOutcome.Ok, map.TryAssign(ShortcutAction.Scan, G(Key.F10)).Outcome);
        Assert.Equal(ShortcutOutcome.Ok, map.TryAssign(ShortcutAction.ImportFiles, G(Key.F3)).Outcome);
        Assert.False(map.IsCustom(ShortcutAction.ImportFiles));
    }

    [Fact]
    public void Corrupt_or_clashing_stored_values_fall_back_to_defaults()
    {
        var map = new ShortcutMap();
        map.Load(new Dictionary<string, string>
        {
            ["Scan"] = "Ctrl+Ctrl+Nonsense",
            ["ImportFiles"] = "Ctrl+S",      // ek kısayolla çakışır
            ["Shelf"] = "Ctrl+OemPlus",      // ayrılmış
            ["Home"] = "",
            ["Bogus"] = "F10",
            ["Undo"] = "F10",
            ["Redo"] = "F10",                // Undo ile çakışır → varsayılan kalır
        });
        Assert.Equal("F2", map.Text(ShortcutAction.Scan));
        Assert.Equal("F3", map.Text(ShortcutAction.ImportFiles));
        Assert.Equal("F7", map.Text(ShortcutAction.Shelf));
        Assert.Equal("F10", map.Text(ShortcutAction.Undo));
        Assert.Equal("Ctrl+Y", map.Text(ShortcutAction.Redo));
        Assert.Equal(map.Gestures.Count, map.Gestures.Values.Select(g => g.ToString()).Distinct().Count());
    }

    [Fact]
    public void Alternates_follow_the_primary_when_equal()
    {
        var map = new ShortcutMap();
        Assert.Contains(ShortcutAction.SavePdf, map.Alternates.Keys);
        Assert.Equal("F8 / Ctrl+S", map.TextAll(ShortcutAction.SavePdf));
        map.TryAssign(ShortcutAction.SavePdf, G(Key.F10));
        Assert.Equal("F10 / Ctrl+S", map.TextAll(ShortcutAction.SavePdf));
    }

    [Fact]
    public void Text_inputs_stay_protected_for_edit_shortcuts_whatever_the_key()
    {
        var map = new ShortcutMap();
        Assert.True(map.IsTextSensitive(ShortcutAction.Undo));
        Assert.True(map.IsTextSensitive(ShortcutAction.DeletePages));
        Assert.False(map.IsTextSensitive(ShortcutAction.Scan));
    }

    [Fact]
    public void Settings_round_trip_keeps_shortcuts_and_normalizes_empty_to_null()
    {
        var withShortcuts = new AppSettings { Shortcuts = new Dictionary<string, string> { ["Scan"] = "F10" } };
        Assert.Equal("F10", withShortcuts.Normalize(PlatformKind.Windows).Shortcuts!["Scan"]);
        var empty = new AppSettings { Shortcuts = [] };
        Assert.Null(empty.Normalize(PlatformKind.Windows).Shortcuts);
    }

    [AvaloniaFact]
    public void Tooltips_use_current_shortcuts_and_refresh_on_change()
    {
        var saved = new List<AppSettings>();
        TestHelpers.ResetGlobals();
        var vm = new MainWindowViewModel(AppSettings.Default, saved.Add, TestHelpers.FakeInfo, PlatformKind.Windows);
        try
        {
            Assert.Contains("(F2)", Localizer.Instance["Ws_ScanTip"], StringComparison.Ordinal);
            var row = vm.ShortcutRows.Single(r => r.Action == ShortcutAction.Scan);
            vm.BeginShortcutCaptureCommand.Execute(row);
            Assert.True(vm.IsCapturingShortcut);
            Assert.True(vm.HandleShortcutKey(Key.F10, KeyModifiers.None));
            Assert.False(vm.IsCapturingShortcut);
            Assert.Contains("(F10)", Localizer.Instance["Ws_ScanTip"], StringComparison.Ordinal);
            Assert.Equal("F10", row.Text);
            Assert.Equal("F10", saved.Last().Shortcuts!["Scan"]);

            vm.ResetAllShortcutsCommand.Execute(null);
            Assert.Contains("(F2)", Localizer.Instance["Ws_ScanTip"], StringComparison.Ordinal);
            Assert.Null(saved.Last().Shortcuts);
        }
        finally
        {
            AppShortcuts.Live.ResetAll();
            vm.Dispose();
        }
    }

    [AvaloniaFact]
    public void Capture_reports_conflicts_keeps_waiting_and_escape_cancels()
    {
        var saved = new List<AppSettings>();
        TestHelpers.ResetGlobals();
        var vm = new MainWindowViewModel(AppSettings.Default, saved.Add, TestHelpers.FakeInfo, PlatformKind.Windows);
        try
        {
            var row = vm.ShortcutRows.Single(r => r.Action == ShortcutAction.Scan);
            vm.BeginShortcutCaptureCommand.Execute(row);
            Assert.True(vm.HandleShortcutKey(Key.LeftCtrl, KeyModifiers.Control));
            Assert.True(vm.IsCapturingShortcut);
            Assert.True(vm.HandleShortcutKey(Key.F3, KeyModifiers.None));
            Assert.True(vm.IsCapturingShortcut);
            Assert.Contains("zaten", vm.ShortcutMessage, StringComparison.Ordinal);
            Assert.Empty(saved);
            Assert.True(vm.HandleShortcutKey(Key.Escape, KeyModifiers.None));
            Assert.False(vm.IsCapturingShortcut);
            Assert.Equal("F2", row.Text);
            Assert.False(vm.HandleShortcutKey(Key.F5, KeyModifiers.None));
        }
        finally
        {
            AppShortcuts.Live.ResetAll();
            vm.Dispose();
        }
    }

    [AvaloniaFact]
    public void Saved_shortcuts_are_loaded_at_start()
    {
        TestHelpers.ResetGlobals();
        var settings = new AppSettings { Shortcuts = new Dictionary<string, string> { ["Shelf"] = "Ctrl+Alt+B", ["Scan"] = "bozuk" } };
        var vm = new MainWindowViewModel(settings, _ => { }, TestHelpers.FakeInfo, PlatformKind.Windows);
        try
        {
            Assert.Equal("Ctrl+Alt+B", AppShortcuts.Text(ShortcutAction.Shelf));
            Assert.Equal("F2", AppShortcuts.Text(ShortcutAction.Scan));
        }
        finally
        {
            AppShortcuts.Live.ResetAll();
            vm.Dispose();
        }
    }
}
