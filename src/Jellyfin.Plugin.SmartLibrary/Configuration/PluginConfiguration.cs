using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.SmartLibrary.Configuration;

/// <summary>Settings stored by the server.</summary>
public sealed class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets the mixed media folder. It is only ever read.</summary>
    public string SourcePath { get; set; } = string.Empty;

    /// <summary>Gets or sets the extra episode name formats, tried in order.</summary>
    public string[] CustomFormats { get; set; } = [];
}
