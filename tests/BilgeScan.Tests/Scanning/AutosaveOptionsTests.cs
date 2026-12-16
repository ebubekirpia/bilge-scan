using BilgeScan.Core.Scanning;
using BilgeScan.Core.Settings;
using BilgeScan.Infrastructure.Settings;
using Xunit;

namespace BilgeScan.Tests.Scanning;

/// <summary>
/// P018B çekirdek kuralları: otomatik kaydetme ayarları ve dosya adı şablonu. Dosya sistemine dokunmaz (Core).
/// Core rules for autosave options and filename templating; no filesystem access here.
/// </summary>
public sealed class AutosaveOptionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bilgescan-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Autosave_settings_round_trip_through_the_settings_file_and_an_old_file_without_the_field_stays_off()
    {
        var path = Path.Combine(_dir, "settings.json");
        var store = new JsonSettingsStore(path, PlatformKind.Windows);
        var profile = new ScanProfile
        {
            Name = "Fatura",
            Autosave = new AutosaveOptions
            {
                Enabled = true,
                Folder = @"C:\Users\test\Belgeler\Taramalar",
                Format = AutosaveFormat.Jpeg,
                FileNameTemplate = "Fatura-{tarih}-{sayac}",
            },
        };
        store.Save(AppSettings.Default with { ScanProfiles = [profile] });

        var loaded = store.Load();
        var back = Assert.Single(loaded.ScanProfiles);
        Assert.Equal(profile.Autosave, back.Autosave);

        // "autosave" alanı hiç olmayan eski bir dosya: profil yüklenir, otomatik kaydetme kapalı kalır.
        File.WriteAllText(path, """{ "scanProfiles": [ { "name": "Eski" } ] }""");
        var legacy = store.Load();
        var legacyProfile = Assert.Single(legacy.ScanProfiles);
        Assert.False(legacyProfile.Autosave.Enabled);
        Assert.Null(legacyProfile.Autosave.Folder);
    }


    [Fact]
    public void New_profiles_and_legacy_profiles_without_the_field_default_to_autosave_off()
    {
        var fresh = new ScanProfile { Name = "Yeni" };
        Assert.False(fresh.Autosave.Enabled);
        Assert.Null(fresh.Autosave.Folder);

        // Eski ayar dosyasından gelen (Autosave alanı hiç yok) profil de normalize sonrası kapalı kalır.
        var legacy = ScanProfiles.Normalize([new ScanProfile { Name = "Eski", Autosave = null! }], PlatformKind.Windows);
        Assert.False(Assert.Single(legacy).Autosave.Enabled);
    }

    [Fact]
    public void Enabled_without_a_folder_is_forced_off_by_normalize()
    {
        var options = new AutosaveOptions { Enabled = true, Folder = null };
        Assert.False(options.Normalize().Enabled);

        var blank = new AutosaveOptions { Enabled = true, Folder = "   " };
        Assert.False(blank.Normalize().Enabled);
        Assert.Null(blank.Normalize().Folder);
    }

    [Fact]
    public void Enabled_with_a_folder_survives_normalize_and_the_folder_is_trimmed()
    {
        var options = new AutosaveOptions { Enabled = true, Folder = "  C:\\Tarama  " };
        var normalized = options.Normalize();
        Assert.True(normalized.Enabled);
        Assert.Equal("C:\\Tarama", normalized.Folder);
    }

    [Fact]
    public void An_unknown_format_value_falls_back_to_pdf()
    {
        var options = new AutosaveOptions { Format = (AutosaveFormat)99 };
        Assert.Equal(AutosaveFormat.Pdf, options.Normalize().Format);
    }

    [Theory]
    [InlineData(null, AutosaveNaming.DefaultTemplate)]
    [InlineData("   ", AutosaveNaming.DefaultTemplate)]
    [InlineData("Fatura-{tarih}", "Fatura-{tarih}")]
    public void Blank_templates_fall_back_to_the_default(string? template, string expected) =>
        Assert.Equal(expected, AutosaveNaming.NormalizeTemplate(template));

    [Fact]
    public void Path_separators_and_control_characters_are_stripped_from_the_template()
    {
        var normalized = AutosaveNaming.NormalizeTemplate("..\\..\\{tarih}/etc\u0007");
        Assert.DoesNotContain('\\', normalized);
        Assert.DoesNotContain('/', normalized);
        Assert.DoesNotContain('\u0007', normalized);
    }

    [Fact]
    public void Build_stem_fills_date_time_and_counter_tokens()
    {
        var now = new DateTimeOffset(2026, 12, 13, 9, 5, 7, TimeSpan.Zero);
        var stem = AutosaveNaming.BuildStem("Tarama-{tarih}-{saat}-{sayac}", now, 3);
        Assert.Equal("Tarama-2026-12-13-090507-3", stem);
    }

    [Fact]
    public void Without_a_counter_token_the_first_attempt_has_no_suffix_and_later_ones_do()
    {
        var now = DateTimeOffset.UtcNow;
        var first = AutosaveNaming.BuildStem("Sabit-ad", now, 1);
        var second = AutosaveNaming.BuildStem("Sabit-ad", now, 2);
        Assert.Equal("Sabit-ad", first);
        Assert.Equal("Sabit-ad-2", second);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("con")]
    [InlineData("PRN")]
    [InlineData("COM1")]
    [InlineData("LPT9")]
    [InlineData("NUL")]
    [InlineData("COM1.txt")]
    [InlineData("COM¹")] // Windows'un COM1 olarak kabul ettiği üstsimge yazımı / the superscript spelling Windows also treats as COM1
    [InlineData("LPT²")]
    public void Windows_reserved_device_names_are_never_produced_as_a_leaf_name(string reserved)
    {
        var sanitized = AutosaveNaming.SanitizeLeaf(reserved);
        Assert.NotEqual(reserved, sanitized, StringComparer.OrdinalIgnoreCase);
        Assert.StartsWith("_", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public void A_stem_already_at_the_max_length_still_fits_within_the_bound_after_a_collision_suffix()
    {
        var now = DateTimeOffset.UtcNow;
        var longTemplate = new string('a', 200);
        var stem = AutosaveNaming.BuildStem(longTemplate, now, 2);
        Assert.True(stem.Length <= 120);
        Assert.EndsWith("-2", stem, StringComparison.Ordinal);
    }

    [Fact]
    public void Invalid_file_name_characters_become_underscores_and_trailing_dots_are_trimmed()
    {
        var sanitized = AutosaveNaming.SanitizeLeaf("Belge:*?\"<>|../.");
        Assert.DoesNotContain(':', sanitized);
        Assert.DoesNotContain('*', sanitized);
        Assert.DoesNotContain('/', sanitized);
        Assert.False(sanitized.EndsWith('.'));
        Assert.False(sanitized.EndsWith(' '));
    }

    [Fact]
    public void An_empty_leaf_name_falls_back_to_a_safe_default()
    {
        Assert.Equal("Tarama", AutosaveNaming.SanitizeLeaf("      "));
    }
}
