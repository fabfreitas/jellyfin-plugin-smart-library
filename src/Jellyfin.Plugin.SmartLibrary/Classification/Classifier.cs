using System.Text;
using System.Text.RegularExpressions;
using Emby.Naming.Common;
using Emby.Naming.TV;

namespace Jellyfin.Plugin.SmartLibrary.Classification;

/// <summary>Decides whether each file is a movie, an episode or something to ignore. Never touches the disk.</summary>
public sealed partial class Classifier
{
    private const int MaxEpisodesPerFile = 30;

    private static readonly HashSet<string> _discImages = new(StringComparer.OrdinalIgnoreCase) { ".iso", ".img" };
    private static readonly HashSet<string> _discFolders = new(StringComparer.OrdinalIgnoreCase) { "VIDEO_TS", "BDMV" };

    private readonly NamingOptions _naming = new();
    private readonly HashSet<string> _videoExtensions;
    private readonly IReadOnlyList<CustomFormat> _formats;
    private readonly int _maxYear;

    public Classifier(IReadOnlyList<CustomFormat>? formats = null, int? currentYear = null)
    {
        _formats = formats ?? [];
        _maxYear = (currentYear ?? DateTime.UtcNow.Year) + 1;
        _videoExtensions = new HashSet<string>(_naming.VideoFileExtensions, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<ClassifiedFile> Classify(IReadOnlyList<SourceFile> files)
    {
        var entries = files.Select(Read).ToList();
        var videos = entries.Where(entry => entry.Reason == IgnoreReason.None).ToList();
        var sequences = FindNumberedSequences(videos);
        var videosPerFolder = videos.CountBy(entry => entry.Folder).ToDictionary();
        return entries.Select(entry => Classify(entry, sequences, videosPerFolder)).ToList();
    }

    private Entry Read(SourceFile file)
    {
        // macOS may store "é" as two characters, so names are compared in the composed form.
        var segments = file.RelativePath.Normalize(NormalizationForm.FormC).Split('/');
        var folders = segments[..^1];
        var name = Path.GetFileNameWithoutExtension(segments[^1]);
        return new Entry(file, folders, string.Join('/', folders), name, GetIgnoreReason(folders, name, Path.GetExtension(segments[^1])));
    }

    private ClassifiedFile Classify(Entry entry, HashSet<(string Folder, string Key)> sequences, Dictionary<string, int> videosPerFolder)
    {
        if (entry.Reason != IgnoreReason.None)
        {
            return new ClassifiedFile(entry.File, MediaKind.Ignored) { Reason = entry.Reason };
        }

        return FromEpisodeMarker(entry.File, entry.Folders, entry.Name)
            ?? FromSeasonFolder(entry.File, entry.Folders, entry.Name)
            ?? FromSequence(entry.File, entry.Folders, entry.Name, sequences)
            ?? FromCustomFormat(entry.File, entry.Folders, entry.Name)
            ?? AsMovie(entry, videosPerFolder[entry.Folder] == 1);
    }

    private IgnoreReason GetIgnoreReason(string[] folders, string name, string extension)
    {
        if (folders.Any(_discFolders.Contains))
        {
            return IgnoreReason.DiscFolder;
        }

        if (_discImages.Contains(extension))
        {
            return IgnoreReason.DiscImage;
        }

        if (!_videoExtensions.Contains(extension))
        {
            return IgnoreReason.NotVideo;
        }

        if (SampleName().IsMatch(name) || folders.Skip(1).Any(folder => SampleFolder().IsMatch(folder)))
        {
            return IgnoreReason.Sample;
        }

        // A top-level folder called "Shorts" or "Other" is the user's own organization, not extras of a title.
        var isExtra = folders.Skip(1).Any(_naming.AllExtrasTypesFolderNames.ContainsKey) || TrailerName().IsMatch(name);
        return isExtra ? IgnoreReason.Extra : IgnoreReason.None;
    }

    // "Show.S01E04", "Show 1x04", "Show S01E01-E02"
    private ClassifiedFile? FromEpisodeMarker(SourceFile file, string[] folders, string name)
    {
        var match = EpisodeMarker().Match(name);
        if (!match.Success)
        {
            return null;
        }

        var (title, year) = TitleParser.Parse(match.Groups["name"].Value, _maxYear);
        var episode = TitleParser.ToInt(match.Groups["episode"].Value);
        int? ending = match.Groups["ending"].Success ? TitleParser.ToInt(match.Groups["ending"].Value) : null;
        if (ending <= episode || ending > episode + MaxEpisodesPerFile)
        {
            ending = null;
        }

        return AsEpisode(file, folders, title, year, TitleParser.ToInt(match.Groups["season"].Value), episode, ending);
    }

    // "Show/Season 01/05 - Name"
    private ClassifiedFile? FromSeasonFolder(SourceFile file, string[] folders, string name)
    {
        if (GetSeason(folders) is not { } season)
        {
            return null;
        }

        var match = EpisodeNumber().Match(name);
        if (!match.Success)
        {
            return null;
        }

        var episode = TitleParser.ToInt(match.Groups["episode"].Value);
        return TitleParser.LooksLikeYear(episode, _maxYear)
            ? null
            : AsEpisode(file, folders, string.Empty, null, season, episode, null);
    }

    // "Show - 05", only when the same folder holds another number of the same name
    private ClassifiedFile? FromSequence(SourceFile file, string[] folders, string name, HashSet<(string Folder, string Key)> sequences)
    {
        return ParseNumbered(name) is { } numbered && sequences.Contains((string.Join('/', folders), TitleParser.Key(numbered.Title)))
            ? AsEpisode(file, folders, numbered.Title, null, 1, numbered.Episode, null)
            : null;
    }

    private ClassifiedFile? FromCustomFormat(SourceFile file, string[] folders, string name)
    {
        foreach (var format in _formats)
        {
            if (format.Match(name, _maxYear) is not { } match)
            {
                continue;
            }

            var (title, year) = TitleParser.Parse(match.Series, _maxYear);
            var season = match.Season ?? GetSeason(folders) ?? 1;
            if (AsEpisode(file, folders, title, match.Year ?? year, season, match.Episode, null) is { } episode)
            {
                return episode;
            }
        }

        return null;
    }

    private ClassifiedFile AsMovie(Entry entry, bool isAloneInFolder)
    {
        var (title, year) = TitleParser.Parse(entry.Name, _maxYear);
        if (year is null && isAloneInFolder && entry.Folders.Length > 0)
        {
            // "Quiet.River.1984/qr-1080p.mkv": the folder names the movie. A folder with several videos is a collection.
            var folder = TitleParser.Parse(entry.Folders[^1], _maxYear);
            if (folder.Year is not null)
            {
                (title, year) = folder;
            }
        }

        return new ClassifiedFile(entry.File, MediaKind.Movie) { Title = title.Length > 0 ? title : entry.Name, Year = year };
    }

    private ClassifiedFile? AsEpisode(SourceFile file, string[] folders, string title, int? year, int season, int episode, int? ending)
    {
        if (title.Length == 0)
        {
            (title, year) = GetTitleFromFolders(folders);
        }

        // "Show (2024)/Season 01/Show.S01E01.mkv": the year is only in the folder.
        year ??= folders.Reverse()
            .Select(ParseShowFolder)
            .FirstOrDefault(folder => folder.Year is not null && TitleParser.Key(folder.Title) == TitleParser.Key(title))
            .Year;

        return title.Length == 0
            ? null
            : new ClassifiedFile(file, MediaKind.Episode)
            {
                Title = title,
                Year = year,
                Season = season,
                Episode = episode,
                EndingEpisode = ending
            };
    }

    private (string Title, int? Year) GetTitleFromFolders(string[] folders)
    {
        foreach (var folder in folders.Reverse())
        {
            var show = ParseShowFolder(folder);
            if (show.Title.Length > 0)
            {
                return show;
            }
        }

        return (string.Empty, null);
    }

    private (string Title, int? Year) ParseShowFolder(string folder)
    {
        var season = SeasonMarker().Match(folder);
        return TitleParser.Parse(season.Success ? folder[..season.Index] : folder, _maxYear);
    }

    private static int? GetSeason(string[] folders)
    {
        if (folders.Length == 0)
        {
            return null;
        }

        var folder = folders[^1];
        if (SpecialsName().IsMatch(folder))
        {
            return 0;
        }

        // The server strips the parent's name from the folder's, which fails for names made only of separators.
        var parent = folders.Length > 1 && folders[^2].Any(char.IsLetterOrDigit) ? "/" + folders[^2] : null;
        return SeasonPathParser.Parse("/" + folder, parent, false, false).SeasonNumber;
    }

    private HashSet<(string Folder, string Key)> FindNumberedSequences(List<Entry> videos)
    {
        return videos
            .Select(entry => (entry.Folder, Numbered: ParseNumbered(entry.Name)))
            .Where(item => item.Numbered is not null)
            .GroupBy(item => (item.Folder, TitleParser.Key(item.Numbered!.Value.Title)), item => item.Numbered!.Value.Episode)
            .Where(group => group.Distinct().Skip(1).Any())
            .Select(group => group.Key)
            .ToHashSet();
    }

    private (string Title, int Episode)? ParseNumbered(string name)
    {
        var match = NumberedName().Match(name);
        if (!match.Success || TitleParser.Parse(name, _maxYear).Year is not null)
        {
            return null;
        }

        var title = TitleParser.Parse(match.Groups["name"].Value, _maxYear).Title;
        return title.Length > 0 ? (title, TitleParser.ToInt(match.Groups["episode"].Value)) : null;
    }

    private sealed record Entry(SourceFile File, string[] Folders, string Folder, string Name, IgnoreReason Reason);

    [GeneratedRegex(@"^(?<name>.*?)[ ._\-\[(]*(?<![a-z0-9])(?:s(?<season>[0-9]{1,4})[ ._\-]*e(?<episode>[0-9]{1,4})(?:(?:[ ._]*-?[ ._]*e|-)(?<ending>[0-9]{1,4})(?![a-z0-9]))*|(?<season>[0-9]{1,2})x(?!26[45](?![0-9]))(?<episode>[0-9]{2,3})(?:-(?:[0-9]{1,2}x)?(?<ending>[0-9]{2,3})(?![a-z0-9]))?)(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EpisodeMarker();

    [GeneratedRegex(@"(?:^|[ ._\-\[(])(?:episode|epis[oó]dio|ep|e|cap[ií]tulo|cap)[ ._\-]*(?<episode>[0-9]{1,4})(?![0-9])|^(?<episode>[0-9]{1,3})(?![0-9a-z])|[ _]-[ _]+(?<episode>[0-9]{1,3})(?![0-9a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EpisodeNumber();

    [GeneratedRegex(@"^(?<name>.+?)[ _]+-[ _]+(?<episode>[0-9]{1,4})(?:v[0-9])?(?=$|[ ._\[(])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumberedName();

    [GeneratedRegex(@"(?:^|[ ._\-\[(]+)(?:s[0-9]{1,4}|(?:season|temporada|temp|staffel|saison|stagione)[ ._\-]*[0-9]+|[0-9]+(?:st|nd|rd|th|ª|º|a)?[ ._\-]*(?:season|temporada|staffel|saison|stagione)|specials|especiais)(?![a-z0-9]).*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeasonMarker();

    [GeneratedRegex(@"^(?:specials|especiais)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SpecialsName();

    [GeneratedRegex(@"^sample(?:$|[ ._\-])|[ ._\-]sample$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SampleName();

    [GeneratedRegex(@"^samples?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SampleFolder();

    [GeneratedRegex(@"(?:^|[ ._\-])trailer$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailerName();
}
