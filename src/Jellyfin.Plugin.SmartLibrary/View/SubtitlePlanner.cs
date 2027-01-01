using System.Text.RegularExpressions;
using Jellyfin.Plugin.SmartLibrary.Classification;

namespace Jellyfin.Plugin.SmartLibrary.View;

/// <summary>Finds the video each subtitle belongs to and names its link the way the server reads it.</summary>
internal sealed partial class SubtitlePlanner
{
    private const int MaxLabelLength = 40;

    private static readonly HashSet<string> _extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".srt", ".ass", ".ssa", ".sub", ".idx", ".vtt", ".sup", ".smi"
    };

    private static readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase)
    {
        "sub", "subs", "subtitle", "subtitles", "legenda", "legendas"
    };

    // The server only knows the English names of the languages.
    private static readonly Dictionary<string, string> _languages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["português"] = "por", ["portugues"] = "por", ["inglês"] = "eng", ["ingles"] = "eng", ["espanhol"] = "spa"
    };

    private readonly Dictionary<string, List<Video>> _videos = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _videoCounts;

    // Link without extension -> original without extension. An .idx and its .sub share both.
    private readonly Dictionary<string, string> _taken = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="all">Every file of the media folder, including videos that are left out for now.</param>
    public SubtitlePlanner(IEnumerable<ClassifiedFile> all)
        => _videoCounts = all
            .Where(file => file.Kind != MediaKind.Ignored)
            .GroupBy(file => Split(file.File.RelativePath).Folder, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

    public void AddVideo(ClassifiedFile file, string link)
    {
        var (folder, name) = Split(file.File.RelativePath);
        if (!_videos.TryGetValue(folder, out var siblings))
        {
            _videos[folder] = siblings = [];
        }

        siblings.Add(new Video(Path.GetFileNameWithoutExtension(name), link, file));
    }

    public void AddLinks(IEnumerable<ClassifiedFile> files, IDictionary<string, string> links)
    {
        var subtitles = files.Where(file => _extensions.Contains(Path.GetExtension(file.File.RelativePath))).ToList();

        // The ones beside the video come first, so a copy in a subfolder never takes their name.
        var others = new List<ClassifiedFile>();
        foreach (var subtitle in subtitles)
        {
            var (folder, name) = Split(subtitle.File.RelativePath);
            if (_videos.TryGetValue(folder, out var siblings) && FindByName(siblings, name) is { } owner)
            {
                Add(links, subtitle, owner.Link, string.Empty, name[owner.Stem.Length..]);
            }
            else
            {
                others.Add(subtitle);
            }
        }

        foreach (var subtitle in others)
        {
            AddFromSubfolder(links, subtitle);
        }
    }

    private static (string Folder, string Name) Split(string relativePath)
    {
        var slash = relativePath.LastIndexOf('/');
        return slash < 0 ? (string.Empty, relativePath) : (relativePath[..slash], relativePath[(slash + 1)..]);
    }

    // The longest match wins, so "Film.2.srt" belongs to "Film.2.mkv" and not to "Film.mkv".
    private static Video? FindByName(List<Video> videos, string name)
        => videos
            .Where(video => name.StartsWith(video.Stem + ".", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(video => video.Stem.Length)
            .FirstOrDefault();

    private static string Label(string name)
    {
        var text = name.Replace('_', '.');
        if (text.Length > MaxLabelLength)
        {
            // A release name: only the language at its end matters.
            text = TrailingLanguage().Match(text).Groups[1].Value;
        }

        var withoutNumber = LeadingNumber().Replace(text, string.Empty);
        var parts = (withoutNumber.Length > 0 ? withoutNumber : text).Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join('.', parts.Select(part => _languages.GetValueOrDefault(part, part)));
    }

    private void AddFromSubfolder(IDictionary<string, string> links, ClassifiedFile subtitle)
    {
        var parts = subtitle.File.RelativePath.Split('/');
        var index = Array.FindLastIndex(parts, parts.Length - 2, _folders.Contains);
        if (index < 0 || !_videos.TryGetValue(string.Join('/', parts[..index]), out var videos))
        {
            return;
        }

        var inner = parts[(index + 1)..^1];
        var name = parts[^1];
        var owner = FindByName(videos, name);
        string ending;
        if (owner is not null)
        {
            ending = name[owner.Stem.Length..];
        }
        else
        {
            owner = videos.FirstOrDefault(video => inner.Contains(video.Stem, StringComparer.OrdinalIgnoreCase))
                ?? FindByNumberOrAlone(videos, string.Join('/', parts[..index]), string.Join('/', parts[(index + 1)..]));
            if (owner is null)
            {
                return;
            }

            var label = Label(Path.GetFileNameWithoutExtension(name));
            ending = (label.Length > 0 ? "." + label : string.Empty) + Path.GetExtension(name);
        }

        var labels = inner
            .Where(part => !part.Equals(owner.Stem, StringComparison.OrdinalIgnoreCase) && !EpisodeNumber().IsMatch(part))
            .Select(Label)
            .Where(label => label.Length > 0);
        Add(links, subtitle, owner.Link, parts[index], string.Concat(labels.Select(label => "." + label)) + ending);
    }

    private Video? FindByNumberOrAlone(List<Video> videos, string folder, string path)
    {
        var number = EpisodeNumber().Match(path);
        if (number.Success)
        {
            var season = TitleParser.ToInt(number.Groups["season"].Value);
            var episode = TitleParser.ToInt(number.Groups["episode"].Value);
            return videos.FirstOrDefault(video => video.File.Kind == MediaKind.Episode
                && video.File.Season == season
                && video.File.Episode <= episode
                && (video.File.EndingEpisode ?? video.File.Episode) >= episode);
        }

        // Counts the videos still being downloaded too: the subtitle may belong to one of them.
        return videos.Count == 1 && _videoCounts.GetValueOrDefault(folder) == 1 ? videos[0] : null;
    }

    private void Add(IDictionary<string, string> links, ClassifiedFile subtitle, string video, string folder, string ending)
    {
        var extension = Path.GetExtension(ending);
        var source = Path.ChangeExtension(subtitle.File.RelativePath, null);
        var suffix = ending[..^extension.Length];
        var name = video + suffix;

        // The server reads the language from the end, so whatever tells two files apart goes before it.
        for (var copy = 1; _taken.TryGetValue(name, out var owner) && owner != source; copy++)
        {
            name = video + (folder.Length > 0 ? "." + folder : string.Empty) + (copy > 1 ? FormattableString.Invariant($".{copy}") : string.Empty) + suffix;
        }

        _taken[name] = source;
        links[name + extension] = subtitle.File.FullPath;
    }

    [GeneratedRegex(@"(?<![a-z0-9])s(?<season>[0-9]{1,2})[ ._\-]?e(?<episode>[0-9]{1,3})(?![0-9])|(?<![0-9.])(?<season>[0-9]{1,2})x(?<episode>[0-9]{2,3})(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EpisodeNumber();

    [GeneratedRegex(@"^[0-9]+[ ._\-]+(?=\S)")]
    private static partial Regex LeadingNumber();

    [GeneratedRegex(@"[._\- ]([a-z]{2,3}(?:-[a-z]{2,4})?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailingLanguage();

    private sealed record Video(string Stem, string Link, ClassifiedFile File);
}
