using Jellyfin.Plugin.SmartLibrary.Metadata;

namespace Jellyfin.Plugin.SmartLibrary.Tests;

public class MovieMatcherTests
{
    private static readonly Dictionary<int, int?> _minutes = new() { [1] = 80, [2] = 125, [3] = 127, [4] = null, [5] = 0, [6] = 124 };

    private static MovieCandidate Movie(int id, string title, int? year = 2023, string? original = null) => new(id, title, original ?? title, year);

    private static async Task<int?> Match(string title, int minutes, params MovieCandidate[] candidates)
        => (await MovieMatcher.ByDurationAsync(candidates, title, 2023, TimeSpan.FromMinutes(minutes), id => Task.FromResult<TimeSpan?>(
            _minutes[id] is { } value and > 0 ? TimeSpan.FromMinutes(value) : null)))?.Id;

    [Fact]
    public async Task TheOnlyFilmAsLongAsTheVideoWins()
        => Assert.Equal(2, await Match("Quiet River", 127, Movie(1, "The Quiet River Gang"), Movie(4, "Rivers"), Movie(2, "Silent Stream", 2022)));

    [Fact]
    public async Task TwoFilmsOfThatLengthAreNotGuessed()
        => Assert.Null(await Match("Quiet River", 126, Movie(2, "Silent Stream"), Movie(3, "Still Water")));

    [Theory]
    [InlineData("Quiet River", "Quiet River")]
    [InlineData("Silent Stream", "Quiet-River!")]
    public async Task AnExactTitleIsLeftAlone(string title, string original)
        => Assert.Null(await Match("quiet river", 126, Movie(1, title, 2023, original), Movie(2, "Silent Stream")));

    [Fact]
    public async Task AnExactTitleOfAnotherYearCompetes()
    {
        Assert.Null(await Match("Quiet River", 126, Movie(3, "Quiet River", 1984), Movie(2, "Silent Stream")));
        Assert.Equal(2, await Match("Quiet River", 126, Movie(1, "Quiet River", 1984), Movie(2, "Silent Stream")));
    }

    [Fact]
    public async Task OtherYearsAndUnknownDurationsDoNotCount()
        => Assert.Null(await Match("Quiet River", 126, Movie(2, "Silent Stream", 2020), Movie(3, "Still Water", null), Movie(4, "A"), Movie(5, "B")));

    [Fact]
    public async Task ResultsFarDownTheListDoNotCount()
        => Assert.Null(await Match("Quiet River", 126, [.. Enumerable.Repeat(Movie(1, "Other"), 10), Movie(2, "Silent Stream")]));

    [Fact]
    public void KnowsWhatTheServerChooses()
    {
        static int? Choose(params MovieCandidate[] candidates) => MovieMatcher.ServerChoice(candidates, "Quiet River", 2023)?.Id;
        Assert.Null(Choose());
        Assert.Equal(1, Choose(Movie(1, "Other"), Movie(2, "Another")));
        Assert.Equal(2, Choose(Movie(1, "Other", 1990), Movie(2, "Another")));
        Assert.Equal(2, Choose(Movie(1, "Other"), Movie(2, "Quiet River Gang")));
        Assert.Equal(3, Choose(Movie(1, "Other"), Movie(2, "Quiet River Gang"), Movie(3, "Quiet River", 1984)));
    }

    [Theory]
    [InlineData("ja", "JP", "en", "ja")]
    [InlineData("pt", "BR", "en", "pt-BR,pt")]
    [InlineData("pt", "PT", "en", "pt,pt-BR")]
    [InlineData("es", "AR", "en", "es-AR,es,es-MX")]
    [InlineData("pt", "BR", "pt-BR", "pt")]
    [InlineData("en", "US", "en", "")]
    [InlineData(null, "US", "en", "")]
    public void LooksForTheSynopsisInTheOriginalLanguage(string? original, string country, string preferred, string expected)
        => Assert.Equal(expected, string.Join(',', OriginalLanguage.GetSearchOrder(original, [country], preferred)));
}
