using System.Globalization;
using System.Text;

namespace BilgeScan.Core.Personalization;

/// <summary>
/// Kullanıcının isteğe bağlı hitap adı için kurallar. Ad yalnızca yerel ayar dosyasında saklanır;
/// hiçbir sunucuya veya istatistik sistemine gönderilmez.
/// Rules for the optional display name. It is stored only in the local settings file and is never
/// sent to any server or statistics system.
/// </summary>
public static class DisplayNamePolicy
{
    /// <summary>En fazla karakter (grafem) sayısı / maximum length in text elements.</summary>
    public const int MaxLength = 40;

    /// <summary>
    /// Adı temizler: baştaki/sondaki boşluklar ve kontrol karakterleri atılır, iç boşluklar teke indirilir,
    /// uzunluk sınırlanır. Boş sonuç null döner (ad yok).
    /// Cleans the name: trims, drops control characters, collapses inner whitespace and caps the length.
    /// An empty result becomes null (no name).
    /// </summary>
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var builder = new StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            var category = char.GetUnicodeCategory(ch);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator)
            {
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(ch);
        }

        var cleaned = builder.ToString();
        if (cleaned.Length == 0)
        {
            return null;
        }

        var info = new StringInfo(cleaned);
        return info.LengthInTextElements <= MaxLength
            ? cleaned
            : info.SubstringByTextElements(0, MaxLength).TrimEnd();
    }
}
