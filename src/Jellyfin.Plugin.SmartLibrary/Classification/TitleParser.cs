using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.SmartLibrary.Classification;

/// <summary>Turns release names into a title and a year.</summary>
public static partial class TitleParser
{
    private static readonly char[] _edges = [' ', '.', '_', '-', '(', ')', '[', ']', '{', '}', ','];

    public static (string Title, int? Year) Parse(string raw, int maxYear)
    {
        var text = LeadingGroup().Replace(raw, string.Empty);
        var token = ReleaseToken().Match(text);
        var head = token.Success && Clean(text[..token.Index]).Length > 0 ? text[..token.Index] : text;

        // The last plausible year wins, so "Blade.Runner.2049.2017" keeps its number in the title.
        foreach (var match in YearToken().Matches(head).Reverse())
        {
            var year = match.Groups["year"];
            var title = Clean(head[..year.Index]);
            var value = ToInt(year.Value);
            if (value <= maxYear && title.Length > 0)
            {
                return (title, value);
            }
        }

        return (Clean(head), null);
    }

    public static string Clean(string value)
    {
        // Same rule the server uses: "The.Show" loses its dots, "S.H.O.W" keeps them.
        var spaced = WordSeparator().Replace(value.Normalize(NormalizationForm.FormC), " ");
        return Spaces().Replace(spaced, " ").Trim(_edges);
    }

    /// <summary>Gets a comparison key, so "Mr. Show", "mr show" and "MR.SHOW" are the same title.</summary>
    public static string Key(string title)
    {
        var builder = new StringBuilder(title.Length);
        foreach (var c in title.Normalize(NormalizationForm.FormC))
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.Length > 0 ? builder.ToString() : title;
    }

    internal static int ToInt(string digits) => int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);

    internal static bool LooksLikeYear(int value, int maxYear) => value >= 1900 && value <= maxYear;

    [GeneratedRegex(@"^\s*\[[^\]]+\][ ._\-]*(?=\S)")]
    private static partial Regex LeadingGroup();

    [GeneratedRegex(@"(?:^|[ ._\-(\[])(?<year>(?:19|20)[0-9]{2})(?=$|[ ._\-)\]])")]
    private static partial Regex YearToken();

    [GeneratedRegex(@"[ ._\-(\[](?:2160p|1080[pi]|720p|576p|480p|4k|uhd|blu-?ray|bdrip|brrip|web-?dl|web-?rip|hdtv|dvdrip|remux|[xh]\.?26[45]|hevc)(?=$|[^a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseToken();

    [GeneratedRegex(@"(?<=[^\s._]{2})[._]+|[._]+(?=[^\s._]{2})")]
    private static partial Regex WordSeparator();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
