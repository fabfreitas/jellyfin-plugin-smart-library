namespace Jellyfin.Plugin.SmartLibrary.Server;

/// <summary>A file the plugin left out, and why.</summary>
public sealed record IgnoredFile(string File, string Reason);

/// <summary>What the settings page shows about the last run.</summary>
public sealed record SyncStatus(bool IsOk, string Message)
{
    public DateTime? LastRun { get; init; }

    public int Movies { get; init; }

    public int Shows { get; init; }

    public int Episodes { get; init; }

    public int Waiting { get; init; }

    public IReadOnlyList<string> Incomplete { get; init; } = [];

    public IReadOnlyList<IgnoredFile> Ignored { get; init; } = [];

    public IReadOnlyList<string> Warnings { get; init; } = [];
}
