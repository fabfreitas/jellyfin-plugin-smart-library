using Jellyfin.Plugin.SmartLibrary.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.SmartLibrary;

/// <summary>Plugin entry point.</summary>
public sealed class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "Smart Library";

    public override Guid Id => new("6f0c2a52-58c1-4c1e-9f0b-7d6a4f3f2b19");

    public override string Description => "Separates movies and shows from a single mixed folder.";

    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new PluginPageInfo
        {
            Name = Name,
            EmbeddedResourcePath = typeof(PluginConfiguration).Namespace + ".configPage.html"
        }
    ];
}
