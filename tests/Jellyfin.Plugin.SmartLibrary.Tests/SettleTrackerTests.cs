using Jellyfin.Plugin.SmartLibrary.Classification;
using Jellyfin.Plugin.SmartLibrary.View;

namespace Jellyfin.Plugin.SmartLibrary.Tests;

public sealed class SettleTrackerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("smart-library-").FullName;
    private readonly Clock _clock = new();
    private readonly SettleTracker _tracker;

    public SettleTrackerTests()
    {
        _tracker = new SettleTracker(TimeSpan.FromSeconds(60), _clock);
        Directory.CreateDirectory(Path.Combine(_root, "media"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string name, string content, int ageInSeconds = 0)
    {
        var path = Path.Combine(_root, "media", name);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, _clock.Now.UtcDateTime.AddSeconds(-ageInSeconds));
        return path;
    }

    [Fact]
    public void OldFilesAreReadyAtStartupAndRecentOnesWait()
    {
        var old = Write("old.mkv", "a", ageInSeconds: 3600);
        var recent = Write("recent.mkv", "a");
        Assert.Equal([recent], _tracker.Observe([old, recent]).Writing);
    }

    [Fact]
    public void ANewFileWaitsUntilItStopsGrowing()
    {
        _tracker.Observe([]);

        // Copies may keep the original date, so the date alone never makes a new file ready.
        var file = Write("new.mkv", "a", ageInSeconds: 3600);
        Assert.Single(_tracker.Observe([file]).Writing);
        _clock.Advance(59);
        Write("new.mkv", "ab", ageInSeconds: 3600);
        Assert.Single(_tracker.Observe([file]).Writing);
        _clock.Advance(59);
        Assert.Single(_tracker.Observe([file]).Writing);
        _clock.Advance(1);
        var result = _tracker.Observe([file]);
        Assert.Empty(result.Writing);
        Assert.Empty(result.Updated);
    }

    [Fact]
    public void AFileThatChangesLaterIsReportedOnceItSettles()
    {
        var file = Write("film.mkv", "a", ageInSeconds: 3600);
        _tracker.Observe([file]);
        Write("film.mkv", "abc");
        Assert.Empty(_tracker.Observe([file]).Updated);
        _clock.Advance(60);
        Assert.Equal([file], _tracker.Observe([file]).Updated);
        _clock.Advance(60);
        Assert.Empty(_tracker.Observe([file]).Updated);
    }

    [Fact]
    public void OnlyNewVideosAreHeldBackFromTheView()
    {
        var film = Write("Film.1984.mkv", "a", ageInSeconds: 3600);
        var view = Path.Combine(_root, "view");
        var organizer = new LibraryOrganizer(Path.GetDirectoryName(film)!, view, Path.Combine(_root, "links.json"), new Classifier(), _tracker);
        Assert.Equal(1, organizer.Run().Sync!.Created);

        Write("Film.1984.mkv", "abc");
        Write("Other.1990.mkv", "a");
        var report = organizer.Run();
        Assert.Equal((0, 0, 1, 1), (report.Sync!.Created, report.Sync.Removed, report.Sync.Kept, report.Waiting));

        _clock.Advance(60);
        report = organizer.Run();
        Assert.Equal((1, 0), (report.Sync!.Created, report.Waiting));
        Assert.Single(report.Sync.Changed);
        Assert.StartsWith(Path.Combine(view, "Filmes", "Film (1984)"), Assert.Single(report.Updated));
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; private set; } = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

        public void Advance(int seconds) => Now = Now.AddSeconds(seconds);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
