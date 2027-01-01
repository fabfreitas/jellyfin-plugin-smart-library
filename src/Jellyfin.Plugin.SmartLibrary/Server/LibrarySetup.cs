using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using Jellyfin.Plugin.SmartLibrary.Configuration;
using Jellyfin.Plugin.SmartLibrary.View;

namespace Jellyfin.Plugin.SmartLibrary.Server;

/// <summary>Creates the two libraries that read the view. Never changes or removes an existing library.</summary>
public sealed class LibrarySetup(ILibraryManager libraries)
{
    public async Task EnsureAsync(PluginConfiguration configuration, string view)
    {
        await EnsureAsync(configuration.MoviesLibraryName, "Filmes", CollectionTypeOptions.movies, Path.Combine(view, ViewPlanner.MoviesFolder), configuration.Language).ConfigureAwait(false);
        await EnsureAsync(configuration.ShowsLibraryName, "Séries", CollectionTypeOptions.tvshows, Path.Combine(view, ViewPlanner.ShowsFolder), configuration.Language).ConfigureAwait(false);
    }

    private async Task EnsureAsync(string name, string defaultName, CollectionTypeOptions type, string path, string language)
    {
        var exists = libraries.GetVirtualFolders()
            .SelectMany(library => library.Locations)
            .Any(location => Path.TrimEndingDirectorySeparator(location) == path);
        if (exists)
        {
            return;
        }

        var options = new LibraryOptions
        {
            PathInfos = [new MediaPathInfo(path)],
            PreferredMetadataLanguage = language,
            MetadataCountryCode = language.Contains('-', StringComparison.Ordinal) ? language[(language.IndexOf('-', StringComparison.Ordinal) + 1)..] : "US",

            // The plugin reports every change itself.
            EnableRealtimeMonitor = false,

            // The view holds links only, so the server keeps what it downloads in its own folder.
            SaveLocalMetadata = false,
            SaveSubtitlesWithMedia = false,
            MetadataSavers = []
        };
        await libraries.AddVirtualFolder(string.IsNullOrWhiteSpace(name) ? defaultName : name, type, options, false).ConfigureAwait(false);
    }
}
