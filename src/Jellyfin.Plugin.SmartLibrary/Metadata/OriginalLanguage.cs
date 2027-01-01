namespace Jellyfin.Plugin.SmartLibrary.Metadata;

/// <summary>Works out in which languages to look for a missing synopsis.</summary>
public static class OriginalLanguage
{
    // TMDb answers in the European or mainland variant of these unless the country is given.
    private static readonly HashSet<string> _regional = new(StringComparer.Ordinal) { "pt-BR", "es-MX", "es-AR", "fr-CA", "zh-TW", "zh-HK" };

    /// <returns>The languages in order, or none if the original is the language already searched.</returns>
    public static IReadOnlyList<string> GetSearchOrder(string? original, IEnumerable<string> countries, string? preferred)
    {
        if (string.IsNullOrWhiteSpace(original) || string.Equals(original, preferred, StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var regional = countries.Select(country => original + "-" + country).Where(_regional.Contains);
        return [.. regional.Append(original).Where(language => !string.Equals(language, preferred, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.Ordinal)];
    }
}
