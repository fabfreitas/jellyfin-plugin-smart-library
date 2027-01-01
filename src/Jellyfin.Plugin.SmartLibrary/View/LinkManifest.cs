using System.Text.Json;

namespace Jellyfin.Plugin.SmartLibrary.View;

/// <summary>Remembers which links this plugin created. Anything else in the view is left alone.</summary>
public sealed class LinkManifest(string path)
{
    public Dictionary<string, string> Load()
    {
        try
        {
            using var stream = File.OpenRead(path);
            return new Dictionary<string, string>(
                JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [],
                StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            // Without a record nothing is removed; links that are still right are adopted again.
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    public void Save(IReadOnlyDictionary<string, string> links)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(links));
        File.Move(temporary, path, overwrite: true);
    }
}
