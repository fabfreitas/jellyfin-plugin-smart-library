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
}

/// <summary>Reads the media folder and brings the view up to date.</summary>
public sealed class LibraryOrganizer(string sourcePath, string viewPath, string manifestPath, Classifier classifier)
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
        var plan = ViewPlanner.Plan(classified);
        var manifest = new LinkManifest(manifestPath);
        if (plan.Count == 0 && manifest.Load().Count > 0)
        {
            // Far more likely a drive problem than every video being deleted at once.
            return new OrganizeReport(OrganizeStatus.SourceSuddenlyEmpty) { Files = classified };
        }

        return new OrganizeReport(OrganizeStatus.Completed)
        {
            Files = classified,
            Sync = new ViewSynchronizer(viewPath, manifest).Apply(plan)
        };
    }
}
