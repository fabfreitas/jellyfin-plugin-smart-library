using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.SmartLibrary.Classification;

namespace Jellyfin.Plugin.SmartLibrary.View;

/// <summary>Works out which links the organized view must contain. Never touches the disk.</summary>
public static partial class ViewPlanner
{
    public const string MoviesFolder = "Filmes";
    public const string ShowsFolder = "Series";

    // File systems limit a name to 255 bytes; this leaves room for the year, the episode and the tag.
    private const int MaxTitleBytes = 160;

    /// <summary>Gets the links to create: path below the view (separated by '/') to the absolute path of the original.</summary>
    /// <param name="files">The files to include.</param>
    /// <param name="all">Every file of the media folder, when some of them are left out for now.</param>
    public static IReadOnlyDictionary<string, string> Plan(IReadOnlyList<ClassifiedFile> files, IReadOnlyList<ClassifiedFile>? all = null)
    {
        var ordered = files.OrderBy(file => file.File.RelativePath, StringComparer.Ordinal).ToList();
        var shows = new ShowNames(ordered.Where(file => file.Kind == MediaKind.Episode));
        var movies = new Dictionary<string, string>(StringComparer.Ordinal);
        var links = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var subtitles = new SubtitlePlanner(all ?? files);

        foreach (var file in ordered.Where(file => file.Kind != MediaKind.Ignored))
        {
            string link;
            if (file.Kind == MediaKind.Episode)
            {
                var show = shows.GetFolder(file);
                var ending = file.EndingEpisode is { } last ? FormattableString.Invariant($"-E{last:00}") : string.Empty;
                link = FormattableString.Invariant(
                    $"{ShowsFolder}/{show}/Season {file.Season:00}/{show} - S{file.Season:00}E{file.Episode:00}{ending} - {GetTag(file)}");
            }
            else
            {
                // Names differing only in case are one folder on macOS, so the first spelling is used for all.
                var name = WithYear(Shorten(file.Title), file.Year);
                var key = TitleParser.Key(file.Title) + "/" + file.Year?.ToString(CultureInfo.InvariantCulture);
                name = movies.TryAdd(key, name) ? name : movies[key];
                link = $"{MoviesFolder}/{name}/{name} - {GetTag(file)}";
            }

            links[link + Path.GetExtension(file.File.FullPath)] = file.File.FullPath;

            subtitles.AddVideo(file, link);
        }

        subtitles.AddLinks(ordered, links);
        return links;
    }

    private static string WithYear(string title, int? year)
        => year is { } value ? FormattableString.Invariant($"{title} ({value})") : title;

    // Depends only on the file itself, so a link keeps its name when other files come and go. The brackets keep
    // release names such as "-OTHER" or "-TRAILER" from reaching the server, which would hide them as extras.
    private static string GetTag(ClassifiedFile file)
    {
        var resolution = Resolution().Match(Path.GetFileName(file.File.RelativePath));
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(file.File.RelativePath)))[..8];
        return resolution.Success ? $"[{resolution.Groups[1].Value.ToLowerInvariant()} {hash}]" : $"[{hash}]";
    }

    private static string Shorten(string title)
    {
        if (Encoding.UTF8.GetByteCount(title) <= MaxTitleBytes)
        {
            return title;
        }

        var builder = new StringBuilder();
        var bytes = 0;
        foreach (var rune in title.EnumerateRunes())
        {
            bytes += rune.Utf8SequenceLength;
            if (bytes > MaxTitleBytes)
            {
                break;
            }

            builder.Append(rune.ToString());
        }

        return builder.ToString().TrimEnd();
    }

    [GeneratedRegex(@"(?<![a-z0-9])(2160p|1080p|720p|480p)(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Resolution();

    private sealed class ShowNames
    {
        private readonly Dictionary<string, string> _titles = new(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<int>> _years = new(StringComparer.Ordinal);

        public ShowNames(IEnumerable<ClassifiedFile> episodes)
        {
            foreach (var episode in episodes)
            {
                var key = TitleParser.Key(episode.Title);
                if (_titles.TryAdd(key, Shorten(episode.Title)))
                {
                    _years[key] = [];
                }

                if (episode.Year is { } year)
                {
                    _years[key].Add(year);
                }
            }
        }

        // An episode without a year joins the only show of that name. With two, it stays apart instead of guessing.
        public string GetFolder(ClassifiedFile episode)
        {
            var key = TitleParser.Key(episode.Title);
            var years = _years[key];
            return WithYear(_titles[key], episode.Year ?? (years.Count == 1 ? years.First() : null));
        }
    }
}
