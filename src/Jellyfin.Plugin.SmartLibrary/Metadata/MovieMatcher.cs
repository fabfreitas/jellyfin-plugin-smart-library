using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.SmartLibrary.Metadata;

/// <summary>A search result.</summary>
public sealed record MovieCandidate(int Id, string? Title, string? OriginalTitle, int? Year);

/// <summary>Chooses among search results. Never goes online by itself.</summary>
public static partial class MovieMatcher
{
    private const int MaxCandidates = 10;

    private static readonly TimeSpan _tolerance = TimeSpan.FromMinutes(3);

    /// <summary>Gets the result the server chooses: the best title, then the nearest year, then the first.</summary>
    public static MovieCandidate? ServerChoice(IReadOnlyList<MovieCandidate> candidates, string title, int year)
    {
        var name = Normalize(title);
        return candidates.MaxBy(candidate => name.Length == 0
            ? 0
            : Math.Max(Score(name, candidate.Title), Score(name, candidate.OriginalTitle)) + (IsNear(candidate, year) ? 2 : 0));
    }

    /// <summary>
    /// Gets the only result as long as the video, when no title of that year is exact. A film with the exact title is
    /// trusted whatever its duration, because cuts differ by many minutes.
    /// </summary>
    /// <returns>The result, or <c>null</c> to leave the choice to the server.</returns>
    public static async Task<MovieCandidate?> ByDurationAsync(
        IReadOnlyList<MovieCandidate> candidates,
        string title,
        int year,
        TimeSpan duration,
        Func<int, Task<TimeSpan?>> getDuration)
    {
        var name = Normalize(title);
        if (name.Length == 0 || candidates.Any(candidate => IsExact(candidate, name) && IsNear(candidate, year)))
        {
            return null;
        }

        MovieCandidate? match = null;
        foreach (var candidate in candidates.Where((candidate, index) => IsExact(candidate, name) || (index < MaxCandidates && IsNear(candidate, year))))
        {
            if (await getDuration(candidate.Id).ConfigureAwait(false) is not { } length || (length - duration).Duration() > _tolerance)
            {
                continue;
            }

            if (match is not null)
            {
                return null;
            }

            match = candidate;
        }

        return match;
    }

    /// <summary>Gets the words to search for, as the server does.</summary>
    public static string ToSearchTerm(string title) => NotSearchable().Replace(title, " ").Trim();

    private static bool IsExact(MovieCandidate candidate, string name) => Normalize(candidate.Title) == name || Normalize(candidate.OriginalTitle) == name;

    private static bool IsNear(MovieCandidate candidate, int year) => candidate.Year is { } value && Math.Abs(value - year) <= 1;

    private static int Score(string name, string? title)
    {
        var other = Normalize(title);
        return other == name ? 8 : other.StartsWith(name + " ", StringComparison.Ordinal) ? 4 : 0;
    }

    private static string Normalize(string? title) => NotComparable().Replace(title ?? string.Empty, " ").Trim().ToLowerInvariant();

    [GeneratedRegex(@"[^\p{L}\p{N}\p{M}·]+")]
    private static partial Regex NotSearchable();

    [GeneratedRegex(@"[^\p{L}\p{N}\p{M}]+")]
    private static partial Regex NotComparable();
}
