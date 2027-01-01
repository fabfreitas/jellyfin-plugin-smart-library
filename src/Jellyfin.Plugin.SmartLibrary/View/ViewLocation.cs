using System.Diagnostics.CodeAnalysis;

namespace Jellyfin.Plugin.SmartLibrary.View;

/// <summary>Decides where the organized view goes: beside the media folder, on the same drive.</summary>
public static class ViewLocation
{
    public const string FolderName = ".jellyfin-smart-library";

    public static bool TryResolve(
        string? source,
        IEnumerable<string> mountPoints,
        [NotNullWhen(true)] out string? view,
        [NotNullWhen(false)] out string? error)
    {
        view = null;
        source = source?.Trim() ?? string.Empty;
        if (!Path.IsPathFullyQualified(source))
        {
            error = "Informe o caminho completo da pasta, como /Volumes/MeuHD/Midia.";
            return false;
        }

        source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        if (source.Split(Path.DirectorySeparatorChar).Contains(FolderName, StringComparer.OrdinalIgnoreCase))
        {
            error = "Esta é a pasta de atalhos do plugin. Escolha a pasta com os seus vídeos.";
            return false;
        }

        // On another drive, unplugging the media would leave broken links and empty the libraries.
        var mounts = mountPoints.Select(Path.TrimEndingDirectorySeparator).ToList();
        var parent = Path.GetDirectoryName(source);
        if (parent is null || GetMount(source, mounts) != GetMount(parent, mounts))
        {
            error = "Escolha uma pasta dentro do disco, e não o disco inteiro. Os atalhos ficam ao lado dela, no mesmo disco.";
            return false;
        }

        view = Path.Combine(parent, FolderName);
        error = null;
        return true;
    }

    private static string? GetMount(string path, List<string> mounts)
        => mounts
            .Where(mount => path == mount || path.StartsWith(mount == "/" ? mount : mount + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .MaxBy(mount => mount.Length);
}
