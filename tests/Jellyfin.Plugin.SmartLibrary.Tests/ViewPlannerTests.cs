using Jellyfin.Plugin.SmartLibrary.View;

namespace Jellyfin.Plugin.SmartLibrary.Tests;

public class ViewPlannerTests
{
    private static List<string> Plan(params string[] paths) => ViewPlanner.Plan(ClassifierTests.Classify(paths)).Keys.ToList();

    [Fact]
    public void BuildsTheLayoutTheServerExpects()
    {
        var links = Plan("Quiet.River.1984.1080p-OTHER.mkv", "Harbor.Lights.2024.S01E01E02.mkv");
        Assert.Matches(@"^Filmes/Quiet River \(1984\)/Quiet River \(1984\) - \[1080p [0-9a-f]{8}\]\.mkv$", links[0]);
        Assert.Matches(@"^Series/Harbor Lights \(2024\)/Season 01/Harbor Lights \(2024\) - S01E01-E02 - \[[0-9a-f]{8}\]\.mkv$", links[1]);
    }

    [Fact]
    public void LooseEpisodeJoinsTheOnlyShowOfThatName()
        => Assert.All(
            Plan("Harbor Lights (2024)/S01E01.mkv", "harbor.lights.S01E02.mkv"),
            link => Assert.StartsWith("Series/Harbor Lights (2024)/Season 01/", link));

    [Fact]
    public void LooseEpisodeStaysApartWhenTwoShowsShareTheName()
        => Assert.Contains(
            Plan("Harbor.Lights.1990.S01E01.mkv", "Harbor.Lights.2024.S01E01.mkv", "Harbor.Lights.S01E02.mkv"),
            link => link.StartsWith("Series/Harbor Lights/", StringComparison.Ordinal));

    [Fact]
    public void ShowsWithTheSameNameStayApartByTheYearOfTheirFolder()
    {
        var links = Plan("Harbor Lights (1990)/Season 01/Harbor.Lights.S01E01.mkv", "Harbor Lights (2024)/Season 01/Harbor.Lights.S01E01.mkv");
        Assert.StartsWith("Series/Harbor Lights (1990)/", links[0]);
        Assert.StartsWith("Series/Harbor Lights (2024)/", links[1]);
    }

    [Fact]
    public void CopiesOfTheSameTitleShareAFolderAndKeepBothFiles()
    {
        var links = Plan("a/Quiet.River.1984.mkv", "b/quiet.river.1984.mkv");
        Assert.Equal(2, links.Count);
        Assert.Single(links.Select(link => link.Split('/')[1]).Distinct());
    }

    [Fact]
    public void SubtitlesFollowTheirVideo()
    {
        var links = Plan("Film.1984.mkv", "Film.1984.pt-BR.srt", "Film.1984.en.forced.srt", "Other.srt");
        var video = links.Single(link => link.EndsWith(".mkv", StringComparison.Ordinal))[..^4];
        Assert.Equal(3, links.Count);
        Assert.Contains(video + ".pt-BR.srt", links);
        Assert.Contains(video + ".en.forced.srt", links);
    }

    [Fact]
    public void LongTitlesFitTheFileSystem()
        => Assert.All(
            Plan(new string('é', 124) + ".mkv", string.Concat(Enumerable.Repeat("海", 78)) + " S01E01.mkv"),
            link => Assert.All(link.Split('/'), part => Assert.True(System.Text.Encoding.UTF8.GetByteCount(part) <= 255)));
}
