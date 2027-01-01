namespace Jellyfin.Plugin.SmartLibrary.View;

/// <summary>Videos that are still changing, paused downloads, and videos that changed and are now complete.</summary>
public sealed record SettleResult(IReadOnlySet<string> Writing, IReadOnlySet<string> Incomplete, IReadOnlySet<string> Updated)
{
    public static SettleResult Nothing { get; } = new(new HashSet<string>(), new HashSet<string>(), new HashSet<string>());
}

/// <summary>Tells finished videos from downloads in progress by watching whether the file stops changing.</summary>
public sealed class SettleTracker(TimeSpan wait, TimeProvider clock)
{
    private Dictionary<string, Seen>? _seen;

    /// <param name="paths">The videos to check.</param>
    /// <param name="linked">Videos already in the library. Their content is not read again.</param>
    /// <exception cref="IOException">A file could not be read: the drive may be going away.</exception>
    public SettleResult Observe(IEnumerable<string> paths, IReadOnlySet<string> linked)
    {
        var now = clock.GetUtcNow();
        var current = new Dictionary<string, Seen>(StringComparer.Ordinal);
        var writing = new HashSet<string>(StringComparer.Ordinal);
        var incomplete = new HashSet<string>(StringComparer.Ordinal);
        var updated = new HashSet<string>(StringComparer.Ordinal);

        foreach (var path in paths)
        {
            var info = new FileInfo(path);
            var stamp = (info.Length, info.LastWriteTimeUtc);
            Seen seen;
            if (_seen is null)
            {
                // Right after starting there is no history, so an old file is taken as finished.
                seen = new Seen(stamp, now, now - info.LastWriteTimeUtc >= wait, Recheck: true);
            }
            else if (!_seen.TryGetValue(path, out var previous))
            {
                seen = new Seen(stamp, now, Settled: false, Recheck: false);
            }
            else if (previous.Stamp != stamp)
            {
                seen = new Seen(stamp, now, Settled: false, Recheck: previous.Settled || previous.Recheck);
            }
            else if (!previous.Settled && now - previous.Since >= wait)
            {
                seen = previous with { Settled = true };
                if (previous.Recheck)
                {
                    updated.Add(path);
                }
            }
            else
            {
                seen = previous;
            }

            if (seen is { Settled: true, Incomplete: null } && !linked.Contains(path))
            {
                seen = seen with { Incomplete = DownloadCheck.IsIncomplete(path) };
            }

            current[path] = seen;
            if (!seen.Settled)
            {
                writing.Add(path);
            }
            else if (seen.Incomplete == true)
            {
                incomplete.Add(path);
            }
        }

        _seen = current;
        return new SettleResult(writing, incomplete, updated);
    }

    private sealed record Seen((long Length, DateTime Modified) Stamp, DateTimeOffset Since, bool Settled, bool Recheck)
    {
        /// <summary>Gets whether it is a paused download; null until the content was read.</summary>
        public bool? Incomplete { get; init; }
    }
}
