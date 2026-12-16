using System.Globalization;
using System.Text.RegularExpressions;
using BilgeScan.App.Localization;
using BilgeScan.Core.Settings;

namespace BilgeScan.Tests.Localization;

public partial class LocalizationTests
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr");

    [Fact]
    public void Turkish_and_English_have_exactly_the_same_keys()
    {
        var english = Localizer.NeutralKeys().Order(StringComparer.Ordinal).ToList();
        var turkish = Localizer.KeysFor(Turkish).Order(StringComparer.Ordinal).ToList();

        Assert.NotEmpty(english);
        Assert.Equal(english, turkish);
    }

    [Fact]
    public void Format_placeholders_match_between_languages()
    {
        foreach (var key in Localizer.NeutralKeys())
        {
            var neutral = Resource(key, CultureInfo.InvariantCulture);
            var tr = Resource(key, Turkish);
            Assert.Equal(Placeholders(neutral), Placeholders(tr));
        }
    }

    [Fact]
    public void No_translation_is_empty()
    {
        foreach (var key in Localizer.NeutralKeys())
        {
            Assert.False(string.IsNullOrWhiteSpace(Resource(key, CultureInfo.InvariantCulture)), key);
            Assert.False(string.IsNullOrWhiteSpace(Resource(key, Turkish)), key);
        }
    }

    [Theory]
    [InlineData(LanguagePreference.Turkish, "en-US", "tr-TR")]
    [InlineData(LanguagePreference.English, "tr-TR", "en-US")]
    [InlineData(LanguagePreference.System, "tr-TR", "tr-TR")]
    [InlineData(LanguagePreference.System, "de-DE", "en-US")]
    [InlineData(LanguagePreference.System, "en-GB", "en-US")]
    public void Resolve_picks_expected_culture(LanguagePreference preference, string system, string expected)
    {
        var culture = Localizer.Resolve(preference, CultureInfo.GetCultureInfo(system));
        Assert.Equal(expected, culture.Name);
    }

    [Fact]
    public void Support_message_matches_the_product_brief_verbatim()
    {
        Assert.Equal(
            "Bilge Scan tamamen ücretsiz, reklamsız ve açık kaynaklı bir yazılımdır. Uygulamamızı faydalı bulduysanız gönüllü desteğinizle gelişimine katkıda bulunabilirsiniz.",
            Resource("Support_Body", Turkish));
    }

    private static string Resource(string key, CultureInfo culture)
    {
        var rm = new System.Resources.ResourceManager("BilgeScan.App.Localization.Strings", typeof(Localizer).Assembly);
        return rm.GetString(key, culture) ?? string.Empty;
    }

    private static List<string> Placeholders(string text) =>
        PlaceholderRegex().Matches(text).Select(m => m.Value).Order(StringComparer.Ordinal).ToList();

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderRegex();
}
