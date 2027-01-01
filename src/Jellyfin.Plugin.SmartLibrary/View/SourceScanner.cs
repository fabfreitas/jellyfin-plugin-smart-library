using Jellyfin.Plugin.SmartLibrary.Classification;

namespace Jellyfin.Plugin.SmartLibrary.View;

/// <summary>Lists the files of the media folder. Only reads.</summary>
public static class SourceScanner
{
    private static readonly HashSet<string> _systemFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "$RECYCLE.BIN", "System Volume Information", "lost+found", "@eaDir"
    };

    private static readonly EnumerationOptions _everything = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false
    };

    /// <summary>Lists every file, or throws: a partial list would look like deleted files.</summary>
    /// <exception cref="IOException">The folder is missing or could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">Access was denied.</exception>
    public static IReadOnlyList<SourceFile> Scan(string root)
    {
        var files = new List<SourceFile>();
        Scan(new DirectoryInfo(root), string.Empty, files);
        return files;
    }

    private static void Scan(DirectoryInfo folder, string prefix, List<SourceFile> files)
    {
        foreach (var entry in folder.EnumerateFileSystemInfos("*", _everything))
        {
            if (entry.Name.StartsWith('.'))
            {
                continue;
            }

            if (entry is not DirectoryInfo child)
            {
                files.Add(new SourceFile(entry.FullName, prefix + entry.Name));
            }
            else if (child.LinkTarget is null && !_systemFolders.Contains(child.Name))
            {
                // Linked folders are skipped because they can loop back to a parent.
                Scan(child, prefix + child.Name + "/", files);
            }
        }
    }
}
