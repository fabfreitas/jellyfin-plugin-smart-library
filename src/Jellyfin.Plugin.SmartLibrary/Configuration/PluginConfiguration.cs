using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.SmartLibrary.Configuration;

/// <summary>Settings stored by the server.</summary>
public sealed class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets the mixed media folder. It is only ever read.</summary>
    public string SourcePath { get; set; } = string.Empty;

    public string MoviesLibraryName { get; set; } = "Filmes";

    public string ShowsLibraryName { get; set; } = "Séries";

    /// <summary>Gets or sets the metadata language given to the libraries when they are created.</summary>
    public string Language { get; set; } = "en";

    /// <summary>Gets or sets the extra episode name formats, tried in order.</summary>
    public string[] CustomFormats { get; set; } = [];

    /// <summary>
    /// Gets or sets the view whose libraries were already created, so a library the user deletes is not created
    /// again on every run. The settings page clears it when saving.
    /// </summary>
    public string PreparedViewPath { get; set; } = string.Empty;

    /// <summary>Gets or sets the last metadata review applied to the titles that were already in the libraries.</summary>
    public int MetadataReview { get; set; }
}
