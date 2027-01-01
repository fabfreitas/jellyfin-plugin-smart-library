using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Providers;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.SmartLibrary.View;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLibrary.Metadata;

/// <summary>Improves what the server finds for the titles of this plugin's libraries, and only for those.</summary>
public sealed class MetadataAssistant(
    TmdbCatalog catalog,
    ILibraryManager libraries,
    IProviderManager providers,
    IFileSystem fileSystem,
    ILogger<MetadataAssistant> logger)
{
    private static readonly string _viewFolder = Path.DirectorySeparatorChar + ViewLocation.FolderName + Path.DirectorySeparatorChar;

    public static bool IsOurs(BaseItem item)
        => item.ExtraType is null && !item.IsLocked && item.Path?.Contains(_viewFolder, StringComparison.Ordinal) == true;

    /// <summary>Finds the film whose duration settles a doubtful search.</summary>
    /// <returns>What the server chooses by itself, and the film to use instead, if any.</returns>
    public async Task<(MovieCandidate? Server, MovieCandidate? Better)> IdentifyAsync(Movie movie, CancellationToken cancellationToken)
    {
        var lookup = movie.GetLookupInfo();
        var parsed = libraries.ParseName(lookup.Name);
        if ((lookup.Year ?? parsed.Year) is not { } year || movie.RunTimeTicks is not > 0)
        {
            return default;
        }

        // The library may already hold the year of a wrong film; the folder has the one of the file.
        year = parsed.Year ?? year;
        var candidates = await catalog.SearchMovieAsync(MovieMatcher.ToSearchTerm(parsed.Name), year, lookup.MetadataLanguage, lookup.MetadataCountryCode, cancellationToken).ConfigureAwait(false);
        if (candidates is not { Count: > 0 })
        {
            return default;
        }

        var server = MovieMatcher.ServerChoice(candidates, parsed.Name, year);
        var match = await MovieMatcher.ByDurationAsync(
            candidates,
            parsed.Name,
            year,
            TimeSpan.FromTicks(movie.RunTimeTicks.Value),
            id => catalog.GetDurationAsync(id, cancellationToken)).ConfigureAwait(false);
        return (server, match is not null && match.Id != server?.Id ? match : null);
    }

    /// <summary>Fills an empty synopsis with the one in the original language.</summary>
    public async Task<bool> FillSynopsisAsync(BaseItem item, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(item.Overview) || item.LockedFields?.Contains(MetadataField.Overview) == true)
        {
            return false;
        }

        var text = await catalog.GetOriginalSynopsisAsync(item, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        item.Overview = text;
        return true;
    }

    /// <summary>Applies both improvements to titles that entered the libraries before the plugin had them.</summary>
    /// <returns><c>false</c> if TMDb could not be reached and the review should be tried again.</returns>
    public async Task<bool> ReviewAsync(CancellationToken cancellationToken)
    {
        if (!catalog.IsAvailable)
        {
            return true;
        }

        var items = libraries.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Season, BaseItemKind.Episode],
            Recursive = true
        });
        foreach (var item in items.Where(IsOurs))
        {
            try
            {
                if (item is Movie movie && await CorrectAsync(movie, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                if (await FillSynopsisAsync(item, cancellationToken).ConfigureAwait(false))
                {
                    await item.UpdateToRepositoryAsync(ItemUpdateType.MetadataDownload, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is (HttpRequestException or OperationCanceledException))
            {
                logger.LogWarning(ex, "Smart Library could not reach TMDb; it will review the titles later");
                return false;
            }
#pragma warning disable CA1031 // One title that fails must not stop the others.
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                logger.LogWarning(ex, "Smart Library could not review {Item}", item.Name);
            }
        }

        return true;
    }

    private async Task<bool> CorrectAsync(Movie movie, CancellationToken cancellationToken)
    {
        var (server, better) = await IdentifyAsync(movie, cancellationToken).ConfigureAwait(false);

        // Any other identification was made by a person, or by a file that says what it is.
        if (better is null || server is null || movie.GetProviderId(MetadataProvider.Tmdb) != FormattableString.Invariant($"{server.Id}"))
        {
            return false;
        }

        logger.LogInformation("Smart Library: {Old} is now {New}, by its duration", movie.Name, better.Title);
        var result = new RemoteSearchResult { Name = better.Title, ProductionYear = better.Year, SearchProviderName = "TheMovieDb" };
        result.SetProviderId(MetadataProvider.Tmdb, FormattableString.Invariant($"{better.Id}"));

        // The same steps as choosing another result in the Identify window.
        movie.SetProviderIds(result.ProviderIds);
        await providers.RefreshFullItem(
            movie,
            new MetadataRefreshOptions(new DirectoryService(fileSystem))
            {
                MetadataRefreshMode = MetadataRefreshMode.FullRefresh,
                ImageRefreshMode = MetadataRefreshMode.FullRefresh,
                ReplaceAllMetadata = true,
                ReplaceAllImages = true,
                SearchResult = result,
                RemoveOldMetadata = true
            },
            cancellationToken).ConfigureAwait(false);
        return true;
    }
}
