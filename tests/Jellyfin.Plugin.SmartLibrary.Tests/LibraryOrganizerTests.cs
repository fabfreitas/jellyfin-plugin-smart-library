using Jellyfin.Plugin.SmartLibrary.Classification;
using Jellyfin.Plugin.SmartLibrary.View;

namespace Jellyfin.Plugin.SmartLibrary.Tests;

public sealed class LibraryOrganizerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("smart-library-").FullName;

    public LibraryOrganizerTests()
    {
        Add("Quiet.River.1984.mkv");
        Add("Harbor.Lights.S01E01.mkv");
    }

    private string Source => Path.Combine(_root, "drive", "media");

    private string View => Path.Combine(_root, "drive", ".view");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Add(string name)
    {
        var path = Path.Combine(Source, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, name);
        return path;
    }

    private OrganizeReport Run(params CustomFormat[] formats)
        => new LibraryOrganizer(Source, View, Path.Combine(_root, "data", "links.json"), new Classifier(formats, 2027)).Run();

    private List<FileInfo> Links()
        => new DirectoryInfo(View).EnumerateFiles("*.mkv", SearchOption.AllDirectories).ToList();

    [Fact]
    public void CreatesOnlyLinksAndNeverTouchesTheSource()
    {
        var before = Directory.GetFiles(Source).ToDictionary(path => path, File.GetLastWriteTimeUtc);
        Assert.Equal(2, Run().Sync!.Created);
        Assert.Equal(2, Links().Count);
        Assert.All(Links(), link => Assert.StartsWith(Source, link.LinkTarget));
        Assert.Equal(before, Directory.GetFiles(Source).ToDictionary(path => path, File.GetLastWriteTimeUtc));
    }

    [Fact]
    public void RunningAgainChangesNothing()
    {
        Run();
        var sync = Run().Sync!;
        Assert.Equal((0, 0, 2), (sync.Created, sync.Removed, sync.Kept));
    }

    [Fact]
    public void RemovesTheLinkOfADeletedVideoAndItsEmptyFolders()
    {
        Run();
        File.Delete(Path.Combine(Source, "Harbor.Lights.S01E01.mkv"));
        Assert.Equal(1, Run().Sync!.Removed);
        Assert.Equal([ViewSynchronizer.NoteName], Directory.GetFileSystemEntries(Path.Combine(View, "Series")).Select(Path.GetFileName));
        Assert.Single(Links());
    }

    [Fact]
    public void RecreatesALinkDeletedThroughTheServer()
    {
        Run();
        Links()[0].Delete();
        Assert.Equal(1, Run().Sync!.Created);
        Assert.Equal(2, Directory.GetFiles(Source).Length);
    }

    [Fact]
    public void RebuildsAViewDeletedByHand()
    {
        Run();
        Directory.Delete(View, recursive: true);
        Assert.Equal(2, Run().Sync!.Created);
        Assert.Equal(2, Directory.GetFiles(Source).Length);
    }

    [Fact]
    public void NeverRemovesFilesItDidNotCreate()
    {
        Run();
        var movie = Path.GetDirectoryName(Links().Single(link => link.Name.StartsWith("Quiet", StringComparison.Ordinal)).FullName)!;
        var note = Path.Combine(movie, "note.txt");
        var foreign = Path.Combine(movie, "foreign.mkv");
        File.WriteAllText(note, "mine");
        File.CreateSymbolicLink(foreign, note);
        File.Delete(Path.Combine(Source, "Quiet.River.1984.mkv"));
        Assert.Equal(1, Run().Sync!.Removed);
        Assert.True(File.Exists(note));
        Assert.True(File.Exists(foreign));
    }

    [Fact]
    public void ReportsARealFileInTheWayInsteadOfReplacingIt()
    {
        Run();
        var link = Links()[0].FullName;
        File.Delete(link);
        File.WriteAllText(link, "mine");
        Assert.Single(Run().Sync!.Conflicts);
        Assert.Equal("mine", File.ReadAllText(link));
    }

    [Fact]
    public void DoesNothingWhileTheDriveIsUnplugged()
    {
        Run();
        var drive = Path.Combine(_root, "drive");
        Directory.Move(drive, drive + "-away");
        Assert.Equal(OrganizeStatus.SourceUnavailable, Run().Status);
        Assert.False(Directory.Exists(drive));
        Directory.Move(drive + "-away", drive);
        Assert.Equal(2, Run().Sync!.Kept);
    }

    [Fact]
    public void DoesNothingWhenTheSourceIsSuddenlyEmpty()
    {
        Run();
        Directory.Delete(Source, recursive: true);
        Directory.CreateDirectory(Source);
        Assert.Equal(OrganizeStatus.SourceSuddenlyEmpty, Run().Status);
        Assert.Equal(2, new DirectoryInfo(View).EnumerateFileSystemInfos("*.mkv", SearchOption.AllDirectories).Count());
    }

    [Fact]
    public void DoesNotCreateTheFolderThatHoldsTheView()
    {
        var missing = Path.Combine(_root, "unplugged");
        var organizer = new LibraryOrganizer(Source, Path.Combine(missing, ".view"), Path.Combine(_root, "links.json"), new Classifier());
        Assert.Throws<DirectoryNotFoundException>(organizer.Run);
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public void RemovingACustomFormatRestoresTheMovie()
    {
        Add("Vale.Dourado.Cap.045.mkv");
        Assert.True(CustomFormat.TryCreate("{serie} Cap {episodio}", out var format, out _));
        Run(format!);
        Assert.True(Directory.Exists(Path.Combine(View, "Series", "Vale Dourado")));
        Run();
        Assert.False(Directory.Exists(Path.Combine(View, "Series", "Vale Dourado")));
        Assert.Equal(3, Links().Count);
    }

    [Fact]
    public void SkipsHiddenFilesAndLinkedFolders()
    {
        Add("._Quiet.River.1984.mkv");
        Add(".hidden/Secret.1999.mkv");
        Directory.CreateSymbolicLink(Path.Combine(Source, "loop"), Source);
        Assert.Equal(2, Run().Files.Count);
    }
}
