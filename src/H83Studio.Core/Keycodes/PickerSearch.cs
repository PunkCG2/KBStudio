using System.Globalization;
using System.Text;

namespace H83Studio.Core.Keycodes;

/// <summary>
/// Text matching for the key pickers' search box: case- and accent-insensitive, every word of the query must appear
/// somewhere in the key's text (Spanish and English labels, code name, explanation, category).
/// The text of each key is normalized once when the picker is built, so filtering while typing is only substring checks.
/// </summary>
public static class PickerSearch
{
    /// <summary>Lower case, no accents (á→a, ñ→n), line breaks as spaces.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsWhiteSpace(ch) ? ' ' : char.ToLowerInvariant(ch));
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Joins and normalizes the texts a key can be found by (nulls are skipped).</summary>
    public static string Index(params string?[] texts) =>
        Normalize(string.Join(" ", texts.Where(t => !string.IsNullOrEmpty(t))));

    /// <summary>The query split into normalized words; empty when there is nothing to filter by.</summary>
    public static string[] Terms(string? query) =>
        Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>True when every term appears in the indexed text (always true with no terms).</summary>
    public static bool Matches(string indexed, IReadOnlyList<string> terms)
    {
        foreach (var t in terms)
            if (!indexed.Contains(t, StringComparison.Ordinal)) return false;
        return true;
    }

    /// <summary>
    /// Searchable text of every picker keycode, by category id and code, in Spanish and in English
    /// (code name, cap label, explanation and category name).
    /// </summary>
    public static IReadOnlyDictionary<(string Category, string Code), string> KeycodeIndex()
    {
        var parts = new Dictionary<(string, string), List<string?>>();
        foreach (var catalog in new[] { KeycodeCatalog.For(false), KeycodeCatalog.For(true) })
            foreach (var cat in catalog.Categories)
                foreach (var e in cat.Keycodes)
                {
                    if (!parts.TryGetValue((cat.Id, e.Code), out var list)) parts[(cat.Id, e.Code)] = list = [e.Code];
                    list.Add(e.Label);
                    list.Add(e.Title);
                    list.Add(cat.Label);
                }
        return parts.ToDictionary(p => p.Key, p => Index([.. p.Value]));
    }
}
