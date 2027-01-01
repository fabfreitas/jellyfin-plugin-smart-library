namespace Jellyfin.Plugin.SmartLibrary.Classification;

public enum MediaKind
{
    Ignored,
    Movie,
    Episode
}

public enum IgnoreReason
{
    None,
    NotVideo,
    DiscImage,
    DiscFolder,
    Sample,
    Extra
}

/// <summary>A file found in the media folder.</summary>
/// <param name="FullPath">Absolute path.</param>
/// <param name="RelativePath">Path below the media folder, always separated by '/'.</param>
public sealed record SourceFile(string FullPath, string RelativePath);

/// <summary>What a file was recognized as.</summary>
public sealed record ClassifiedFile(SourceFile File, MediaKind Kind)
{
    public IgnoreReason Reason { get; init; }

    public string Title { get; init; } = string.Empty;

    public int? Year { get; init; }

    public int Season { get; init; }

    public int Episode { get; init; }

    public int? EndingEpisode { get; init; }
}
