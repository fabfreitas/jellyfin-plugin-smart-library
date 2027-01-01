using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLibrary.Metadata;

/// <summary>Identifies a new film by its duration, after the video is analyzed and before the server searches for it.</summary>
public sealed class DurationProvider(MetadataAssistant assistant, ILogger<DurationProvider> logger)
    : ICustomMetadataProvider<Movie>, IPreRefreshProvider, IHasOrder
{
    public string Name => "Smart Library (duração)";

    // The server analyzes the video at 100.
    public int Order => 110;

    public async Task<ItemUpdateType> FetchAsync(Movie item, MetadataRefreshOptions options, CancellationToken cancellationToken)
    {
        if (options.SearchResult is not null
            || !MetadataAssistant.IsOurs(item)
            || item.HasProviderId(MetadataProvider.Tmdb)
            || item.HasProviderId(MetadataProvider.Imdb))
        {
            return ItemUpdateType.None;
        }

        try
        {
            var (_, better) = await assistant.IdentifyAsync(item, cancellationToken).ConfigureAwait(false);
            if (better is null)
            {
                return ItemUpdateType.None;
            }

            // Changed in place: the search that follows already holds this same dictionary.
            item.SetProviderId(MetadataProvider.Tmdb, FormattableString.Invariant($"{better.Id}"));
            logger.LogInformation("Smart Library: {Item} is {Title}, by its duration", item.Name, better.Title);
            return ItemUpdateType.MetadataImport;
        }
#pragma warning disable CA1031 // Without an answer the server goes on with its own search.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            logger.LogWarning(ex, "Smart Library could not compare the duration of {Item}", item.Name);
            return ItemUpdateType.None;
        }
    }
}
