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

    /// <summary>Gets what follows the name of the video in the link of each subtitle.</summary>
    private static List<string> SubtitleEndings(string video, params string[] others)
    {
        var plan = ViewPlanner.Plan(ClassifierTests.Classify([video, .. others]));
        var link = plan.Single(pair => pair.Value.EndsWith("/" + video, StringComparison.Ordinal)).Key;
        var stem = Path.ChangeExtension(link, null);
        return plan.Keys.Where(key => key != link && key.StartsWith(stem, StringComparison.Ordinal)).Select(key => key[stem.Length..]).ToList();
    }

    [Theory]
    [InlineData("F/Film.1984.mkv", "F/Subs/Film.1984.pt-BR.srt", ".pt-BR.srt")]
    [InlineData("F/Film.1984.mkv", "F/Legenda/Film.1984.srt", ".srt")]
    [InlineData("F/Film.1984.mkv", "F/Subs/English.srt", ".English.srt")]
    [InlineData("F/Film.1984.mkv", "F/Subs/2_English.srt", ".English.srt")]
    [InlineData("F/Film.1984.mkv", "F/Legendas/Português.srt", ".por.srt")]
    [InlineData("F/Film.1984.mkv", "F/Subs/pt-BR/Film.1984.srt", ".pt-BR.srt")]
    [InlineData("F/Film.1984.mkv", "F/Subs/Film.1984.Another.Release.1080p.BluRay.x264-GROUP.pt-BR.srt", ".Another.Release.1080p.BluRay.x264-GROUP.pt-BR.srt")]
    [InlineData("F/Film.1984.mkv", "F/Subs/Totally.Different.Name.1984.1080p.BluRay.x264-GROUP.pt-BR.srt", ".pt-BR.srt")]
    [InlineData("S/Show.S01E02.mkv", "S/Subs/Show.S01E02/3_English.srt", ".English.srt")]
    [InlineData("S/Show.S01E02.1080p.mkv", "S/Subs/Show.S01E02.pt-BR.srt", ".Show.S01E02.pt-BR.srt")]
    public void SubtitlesInASubfolderFollowTheirVideo(string video, string subtitle, string ending)
        => Assert.Equal([ending], SubtitleEndings(video, subtitle));

    [Theory]
    [InlineData("S/Show.S01E02.mkv", "S/Show.S01E03.mkv", "S/Subs/English.srt")]
    [InlineData("S/Show.S01E02.mkv", "S/Show.S01E03.mkv", "S/Subs/Show.S01E03.srt")]
    [InlineData("S/Show.S01E02.mkv", "S/Show.S01E03.mkv", "S/Subs/S01E04.srt")]
    [InlineData("F/Film.1984.mkv", "G/Other.1990.mkv", "G/Subs/English.srt")]
    [InlineData("F/Film.1984.mkv", "G/Other.1990.mkv", "F/Extras/English.srt")]
    public void SubtitlesOfSomethingElseStayOut(string video, string other, string subtitle)
        => Assert.Empty(SubtitleEndings(video, other, subtitle));

    [Fact]
    public void CopiesOfASubtitleKeepBothAndTheLanguageLast()
    {
        Assert.Equal([".Legenda.srt", ".srt"], SubtitleEndings("F/Film.1984.mkv", "F/Film.1984.srt", "F/Legenda/Film.1984.srt"));
        Assert.Equal([".Subs.pt-BR.srt", ".pt-BR.srt"], SubtitleEndings("F/Film.1984.mkv", "F/Film.1984.pt-BR.srt", "F/Subs/Film.1984.pt-BR.srt"));
        Assert.Equal([".English.srt", ".Subs.2.English.srt", ".Subs.English.srt"], SubtitleEndings("F/Film.1984.mkv", "F/Subs/2_English.srt", "F/Subs/3_English.srt", "F/Subs/4_English.srt"));
    }

    [Fact]
    public void SubtitlesInTwoFilesStayTogether()
        => Assert.Equal(
            [".Subs.idx", ".Subs.sub", ".srt", ".sub"],
            SubtitleEndings("F/Film.1984.mkv", "F/Film.1984.srt", "F/Film.1984.sub", "F/Subs/Film.1984.idx", "F/Subs/Film.1984.sub"));

    [Fact]
    public void AGenericSubtitleWaitsWhileAnotherVideoOfTheFolderIsIncomplete()
    {
        var all = ClassifierTests.Classify(["S/Show.S01E02.mkv", "S/Show.S01E03.mkv", "S/Subs/English.srt"]);
        var ready = all.Where(file => !file.File.RelativePath.Contains("E03", StringComparison.Ordinal)).ToList();
        Assert.Single(ViewPlanner.Plan(ready, all));
    }

    [Fact]
    public void LongTitlesFitTheFileSystem()
        => Assert.All(
            Plan(new string('é', 124) + ".mkv", string.Concat(Enumerable.Repeat("海", 78)) + " S01E01.mkv"),
            link => Assert.All(link.Split('/'), part => Assert.True(System.Text.Encoding.UTF8.GetByteCount(part) <= 255)));
}
