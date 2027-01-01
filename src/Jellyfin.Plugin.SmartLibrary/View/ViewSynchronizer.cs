namespace Jellyfin.Plugin.SmartLibrary.View;

/// <summary>Result of applying a plan to the view.</summary>
public sealed record SyncResult(int Created, int Removed, int Kept, IReadOnlyList<string> Conflicts)
{
    /// <summary>Gets the absolute paths of the links created or removed.</summary>
    public IReadOnlyList<string> Changed { get; init; } = [];
}

/// <summary>Creates and removes links, plus one note per library. It never writes to, moves or deletes a real file.</summary>
public sealed class ViewSynchronizer(string viewRoot, LinkManifest manifest)
{
    public const string NoteName = "LEIA-ME.txt";

    private const string Note =
        "Pasta criada pelo plugin Smart Library do Jellyfin.\n" +
        "Aqui só há atalhos: os vídeos continuam na sua pasta de mídia.\n" +
        "Não é preciso mexer aqui nem incluir esta pasta no backup.\n";

    private readonly string _root = Path.GetFullPath(viewRoot);

    public SyncResult Apply(IReadOnlyDictionary<string, string> plan)
    {
        // The parent must already exist, otherwise an unplugged drive would be recreated as a folder on the system disk.
        var parent = Path.GetDirectoryName(_root);
        if (parent is null || !Directory.Exists(parent))
        {
            throw new DirectoryNotFoundException($"The folder that holds the view does not exist: {parent}");
        }

        var owned = manifest.Load();

        // Saved before any change, so links created right before a crash are still known as ours.
        var pending = new Dictionary<string, string>(owned, StringComparer.Ordinal);
        foreach (var (link, target) in plan)
        {
            pending.TryAdd(link, target);
        }

        manifest.Save(pending);

        var changed = new List<string>();
        var removed = RemoveStale(owned, plan, changed);
        int created = 0, kept = 0;
        var conflicts = new List<string>();
        var current = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var library in new[] { ViewPlanner.MoviesFolder, ViewPlanner.ShowsFolder })
        {
            // The server skips a library whose folder is empty, taking it for an unplugged drive. Without the note,
            // the first show would not appear and the last one would never leave.
            var folder = Path.Combine(_root, library);
            Directory.CreateDirectory(folder);
            var note = Path.Combine(folder, NoteName);
            if (!Path.Exists(note))
            {
                File.WriteAllText(note, Note);
            }
        }

        foreach (var (link, target) in plan)
        {
            var path = Resolve(link);
            var existing = new FileInfo(path);
            if (existing.LinkTarget == target)
            {
                kept++;
            }
            else if (existing.LinkTarget is not null || existing.Exists || Directory.Exists(path))
            {
                conflicts.Add(link);
                continue;
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.CreateSymbolicLink(path, target);
                created++;
                changed.Add(path);
            }

            current[link] = target;
        }

        manifest.Save(current);
        return new SyncResult(created, removed, kept, conflicts) { Changed = changed };
    }

    private int RemoveStale(Dictionary<string, string> owned, IReadOnlyDictionary<string, string> plan, List<string> changed)
    {
        var removed = 0;
        foreach (var (link, target) in owned)
        {
            if (plan.TryGetValue(link, out var wanted) && wanted == target)
            {
                continue;
            }

            // Only a link that still points where we made it point is ours to remove.
            var path = Resolve(link);
            if (new FileInfo(path).LinkTarget != target)
            {
                continue;
            }

            File.Delete(path);
            removed++;
            changed.Add(path);
            RemoveEmptyFolders(Path.GetDirectoryName(path)!);
        }

        return removed;
    }

    private void RemoveEmptyFolders(string folder)
    {
        // Stops at the "Filmes" and "Series" folders, which the libraries point to.
        while (Path.GetDirectoryName(folder) is { } parent
            && parent.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
            folder = parent;
        }
    }

    private string Resolve(string link)
    {
        var path = Path.GetFullPath(Path.Combine(_root, link));
        return path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? path
            : throw new InvalidOperationException($"Link outside the view: {link}");
    }
}
