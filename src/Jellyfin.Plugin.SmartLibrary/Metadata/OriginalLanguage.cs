namespace Jellyfin.Plugin.SmartLibrary.Metadata;

/// <summary>Works out in which languages to look for a missing synopsis.</summary>
public static class OriginalLanguage
{
    // TMDb answers in the European or mainland variant of these unless the country is given.
    private static readonly string[] _regional = ["pt-BR", "es-MX", "es-AR", "fr-CA", "zh-TW", "zh-HK"];

    /// <returns>The languages in order, or none if the original is the language already searched.</returns>
    public static IReadOnlyList<string> GetSearchOrder(string? original, IEnumerable<string> countries, string? preferred)
    {
        if (string.IsNullOrWhiteSpace(original) || string.Equals(original, preferred, StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        // Many titles have no country, so the other variants come last instead of being left out.
        var regional = countries.Select(country => original + "-" + country).Where(_regional.Contains);
        var others = _regional.Where(language => language.StartsWith(original + "-", StringComparison.Ordinal));
        return [.. regional.Append(original).Concat(others).Where(language => !string.Equals(language, preferred, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.Ordinal)];
    }
}
