using Jellyfin.Plugin.SmartLibrary.Classification;
using Jellyfin.Plugin.SmartLibrary.View;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.SmartLibrary.Server;

/// <summary>Settings to try before saving.</summary>
public sealed record PreviewRequest(string? SourcePath, string[]? CustomFormats);

/// <summary>A file the custom formats turn into an episode.</summary>
public sealed record PreviewChange(string File, string Show, int? Year, int Season, int Episode);

/// <summary>What the settings would do. Nothing is changed.</summary>
public sealed record PreviewResult(IReadOnlyList<string> Errors, int Total, IReadOnlyList<PreviewChange> Changes);

/// <summary>Endpoints used by the settings page. Administrators only.</summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("SmartLibrary")]
public sealed class SmartLibraryController(SmartLibraryService service) : ControllerBase
{
    private const int MaxChanges = 200;

    [HttpGet("Status")]
    public ActionResult<SyncStatus> GetStatus() => service.Status;

    [HttpPost("Preview")]
    public ActionResult<PreviewResult> Preview([FromBody] PreviewRequest request)
    {
        var formats = SmartLibraryService.ParseFormats(request.CustomFormats, out var errors);
        if (!ViewLocation.TryResolve(request.SourcePath, SmartLibraryService.GetMountPoints(), out _, out var pathError))
        {
            errors.Insert(0, pathError);
            return new PreviewResult(errors, 0, []);
        }

        IReadOnlyList<SourceFile> files;
        try
        {
            files = SourceScanner.Scan(request.SourcePath!.Trim());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors.Insert(0, "A pasta de mídia não existe ou o Jellyfin não tem permissão para lê-la.");
            return new PreviewResult(errors, 0, []);
        }

        // Custom formats only ever turn movies into episodes.
        var before = new Classifier().Classify(files);
        var after = new Classifier(formats).Classify(files);
        var changes = before.Zip(after)
            .Where(pair => pair.First.Kind != pair.Second.Kind)
            .Select(pair => pair.Second)
            .Select(file => new PreviewChange(file.File.RelativePath, file.Title, file.Year, file.Season, file.Episode))
            .ToList();
        return new PreviewResult(errors, changes.Count, changes.Take(MaxChanges).ToList());
    }
}
