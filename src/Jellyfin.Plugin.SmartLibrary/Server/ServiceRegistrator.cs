using Jellyfin.Plugin.SmartLibrary.Metadata;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.SmartLibrary.Server;

/// <summary>Adds the plugin's service to the server.</summary>
public sealed class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<TmdbCatalog>();
        serviceCollection.AddSingleton<MetadataAssistant>();
        serviceCollection.AddSingleton<SmartLibraryService>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<SmartLibraryService>());
    }
}
