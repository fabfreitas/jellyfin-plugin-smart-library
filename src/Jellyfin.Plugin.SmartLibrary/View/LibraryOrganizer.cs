using Jellyfin.Plugin.SmartLibrary.Classification;

namespace Jellyfin.Plugin.SmartLibrary.View;

public enum OrganizeStatus
{
    Completed,
    SourceUnavailable,
    SourceSuddenlyEmpty
}

/// <summary>Outcome of one run.</summary>
public sealed record OrganizeReport(OrganizeStatus Status)
{
    public SyncResult? Sync { get; init; }

    public IReadOnlyList<ClassifiedFile> Files { get; init; } = [];

    /// <summary>Gets the planned links, below the view.</summary>
    public IReadOnlyCollection<string> Links { get; init; } = [];

    /// <summary>Gets how many videos are still being written and were left for later.</summary>
    public int Waiting { get; init; }

    /// <summary>Gets the paused downloads left out, below the media folder.</summary>
    public IReadOnlyList<string> Incomplete { get; init; } = [];

    /// <summary>Gets the absolute paths of existing links whose video changed since it was linked.</summary>
    public IReadOnlyList<string> Updated { get; init; } = [];
}

/// <summary>Reads the media folder and brings the view up to date.</summary>
public sealed class LibraryOrganizer(string sourcePath, string viewPath, string manifestPath, Classifier classifier, SettleTracker? tracker = null)
{
    public OrganizeReport Run()
    {
        IReadOnlyList<SourceFile> files;
        try
        {
            files = SourceScanner.Scan(sourcePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new OrganizeReport(OrganizeStatus.SourceUnavailable);
        }

        var classified = classifier.Classify(files);
        var manifest = new LinkManifest(manifestPath);
        var linked = manifest.Load();

        // A video already in the library stays there while it changes; only new ones wait.
        var known = linked.Values.ToHashSet(StringComparer.Ordinal);
        SettleResult settle;
        try
        {
            settle = tracker?.Observe(classified.Where(file => file.Kind != MediaKind.Ignored).Select(file => file.File.FullPath), known) ?? SettleResult.Nothing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new OrganizeReport(OrganizeStatus.SourceUnavailable);
        }

        var waiting = settle.Writing.Where(path => !known.Contains(path)).ToHashSet(StringComparer.Ordinal);
        var incomplete = classified.Where(file => settle.Incomplete.Contains(file.File.FullPath) && !known.Contains(file.File.FullPath)).ToList();
        var plan = ViewPlanner.Plan(classified.Except(incomplete).Where(file => !waiting.Contains(file.File.FullPath)).ToList(), classified);
        if (plan.Count == 0 && linked.Count > 0)
        {
            // Far more likely a drive problem than every video being deleted at once.
            return new OrganizeReport(OrganizeStatus.SourceSuddenlyEmpty) { Files = classified };
        }

        return new OrganizeReport(OrganizeStatus.Completed)
        {
            Files = classified,
            Links = plan.Keys.ToList(),
            Waiting = waiting.Count,
            Incomplete = incomplete.Select(file => file.File.RelativePath).ToList(),
            Updated = plan.Where(link => settle.Updated.Contains(link.Value)).Select(link => Path.Combine(viewPath, link.Key)).ToList(),
            Sync = new ViewSynchronizer(viewPath, manifest).Apply(plan)
        };
    }
}
