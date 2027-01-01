using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLibrary.Metadata;

/// <summary>Runs after every other source, so the original language is only used when nothing else has a synopsis.</summary>
public sealed class SynopsisProvider(MetadataAssistant assistant, ILogger<SynopsisProvider> logger)
    : ICustomMetadataProvider<Movie>, ICustomMetadataProvider<Series>, ICustomMetadataProvider<Season>, ICustomMetadataProvider<Episode>, IHasOrder
{
    public string Name => "Smart Library (sinopse original)";

    public int Order => 110;

    public Task<ItemUpdateType> FetchAsync(Movie item, MetadataRefreshOptions options, CancellationToken cancellationToken) => FillAsync(item, cancellationToken);

    public Task<ItemUpdateType> FetchAsync(Series item, MetadataRefreshOptions options, CancellationToken cancellationToken) => FillAsync(item, cancellationToken);

    public Task<ItemUpdateType> FetchAsync(Season item, MetadataRefreshOptions options, CancellationToken cancellationToken) => FillAsync(item, cancellationToken);

    public Task<ItemUpdateType> FetchAsync(Episode item, MetadataRefreshOptions options, CancellationToken cancellationToken) => FillAsync(item, cancellationToken);

    private async Task<ItemUpdateType> FillAsync(BaseItem item, CancellationToken cancellationToken)
    {
        if (!MetadataAssistant.IsOurs(item))
        {
            return ItemUpdateType.None;
        }

        try
        {
            return await assistant.FillSynopsisAsync(item, cancellationToken).ConfigureAwait(false) ? ItemUpdateType.MetadataDownload : ItemUpdateType.None;
        }
#pragma warning disable CA1031 // A missing synopsis must not make the whole update fail.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            logger.LogWarning(ex, "Smart Library could not get the original synopsis of {Item}", item.Name);
            return ItemUpdateType.None;
        }
    }
}
