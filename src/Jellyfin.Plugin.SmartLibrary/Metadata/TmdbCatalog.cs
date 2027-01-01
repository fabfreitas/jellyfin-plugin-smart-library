using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Model.Entities;
using Microsoft.CSharp.RuntimeBinder;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SmartLibrary.Metadata;

/// <summary>
/// Asks TMDb through the client the server already has, with its key and cache. That client is not part of the
/// interface offered to plugins, so it is found by name and everything that depends on it is kept here.
/// </summary>
public sealed class TmdbCatalog(IServiceProvider services, ILogger<TmdbCatalog> logger)
{
    private const string ClientName = "MediaBrowser.Providers.Plugins.Tmdb.TmdbClientManager";

    private static readonly string[] _methods = ["SearchMovieAsync", "GetMovieAsync", "GetSeriesAsync", "GetSeasonAsync", "GetEpisodeAsync"];

    private object? _client;
    private bool _failed;

    /// <summary>Gets a value indicating whether the client of this server version can be used.</summary>
    public bool IsAvailable => GetClient() is not null;

    public Task<IReadOnlyList<MovieCandidate>?> SearchMovieAsync(string name, int year, string? language, string? country, CancellationToken cancellationToken)
        => AskAsync<IReadOnlyList<MovieCandidate>>(async client =>
        {
            var found = await client.SearchMovieAsync(name, year, language, country, cancellationToken);
            var candidates = new List<MovieCandidate>();
            if (found is not null)
            {
                foreach (var movie in found)
                {
                    DateTime? released = movie.ReleaseDate;
                    candidates.Add(new MovieCandidate((int)movie.Id, (string?)movie.Title, (string?)movie.OriginalTitle, released?.ToUniversalTime().Year));
                }
            }

            return candidates;
        });

    public async Task<TimeSpan?> GetDurationAsync(int movieId, CancellationToken cancellationToken)
    {
        var minutes = await AskAsync<object>(async client =>
        {
            var movie = await GetMovieAsync(client, movieId, null, cancellationToken);
            int? runtime = movie?.Runtime;
            return runtime;
        }).ConfigureAwait(false);
        return minutes is int value and > 0 ? TimeSpan.FromMinutes(value) : null;
    }

    /// <summary>Gets the synopsis in the original language.</summary>
    public Task<string?> GetOriginalSynopsisAsync(BaseItem item, CancellationToken cancellationToken)
    {
        var owner = item switch
        {
            Episode episode => episode.Series,
            Season season => season.Series,
            _ => item
        };
        if (owner is null || !int.TryParse(owner.GetProviderId(MetadataProvider.Tmdb), out var id))
        {
            return Task.FromResult<string?>(null);
        }

        return AskAsync<string>(async client =>
        {
            var countries = new List<string>();
            string? original = null;
            if (item is Movie)
            {
                var movie = await GetMovieAsync(client, id, null, cancellationToken);
                original = movie?.OriginalLanguage;
                if (movie?.ProductionCountries is not null)
                {
                    foreach (var country in movie.ProductionCountries)
                    {
                        countries.Add((string)country.Iso_3166_1);
                    }
                }
            }
            else
            {
                var series = await GetSeriesAsync(client, id, null, cancellationToken);
                original = series?.OriginalLanguage;
                if (series?.OriginCountry is not null)
                {
                    foreach (var country in series.OriginCountry)
                    {
                        countries.Add((string)country);
                    }
                }
            }

            foreach (var language in OriginalLanguage.GetSearchOrder(original, countries, item.GetPreferredMetadataLanguage()))
            {
                string? text = item switch
                {
                    Movie => (await GetMovieAsync(client, id, language, cancellationToken))?.Overview,
                    Series => (await GetSeriesAsync(client, id, language, cancellationToken))?.Overview,
                    Season { IndexNumber: { } season } => (await client.GetSeasonAsync(id, season, language, (string?)null, (string?)null, cancellationToken))?.Overview,
                    Episode { ParentIndexNumber: { } season, IndexNumber: { } number } =>
                        (await client.GetEpisodeAsync(id, season, (long)number, ((Series)owner).DisplayOrder, language, (string?)null, (string?)null, cancellationToken))?.Overview,
                    _ => null
                };
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }

            return null;
        });
    }

    // Without a language these are the calls the server itself makes, so they share its cache.
    private static async Task<dynamic?> GetMovieAsync(dynamic client, int id, string? language, CancellationToken cancellationToken)
        => await client.GetMovieAsync(id, language, (string?)null, (string?)null, cancellationToken);

    private static async Task<dynamic?> GetSeriesAsync(dynamic client, int id, string? language, CancellationToken cancellationToken)
        => await client.GetSeriesAsync(id, language, (string?)null, (string?)null, cancellationToken);

    private async Task<T?> AskAsync<T>(Func<dynamic, Task<T?>> question)
        where T : class
    {
        if (GetClient() is not { } client)
        {
            return null;
        }

        try
        {
            return await question(client).ConfigureAwait(false);
        }
        catch (RuntimeBinderException ex)
        {
            Fail(ex);
            return null;
        }
    }

    private object? GetClient()
    {
        if (_client is null && !_failed)
        {
            var type = AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType(ClientName)).FirstOrDefault(found => found is not null);
            _client = type is null ? null : services.GetService(type);
            if (_client is null || !_methods.All(name => type!.GetMethods().Any(method => method.Name == name)))
            {
                Fail(null);
            }
        }

        return _failed ? null : _client;
    }

    private void Fail(Exception? exception)
    {
        _failed = true;
        logger.LogWarning(exception, "Smart Library cannot use the TMDb client of this server version");
    }
}
