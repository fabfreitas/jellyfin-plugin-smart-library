using Jellyfin.Plugin.SmartLibrary.Classification;

namespace Jellyfin.Plugin.SmartLibrary.Tests;

public class ClassifierTests
{
    internal static IReadOnlyList<ClassifiedFile> Classify(string[] paths, params string[] formats)
    {
        var parsed = formats.Select(text =>
        {
            Assert.True(CustomFormat.TryCreate(text, out var format, out var error), error);
            return format!;
        }).ToList();
        return new Classifier(parsed, 2027).Classify(paths.Select(path => new SourceFile("/media/" + path, path)).ToList());
    }

    private static ClassifiedFile One(string path, params string[] formats) => Classify([path], formats).Single();

    [Theory]
    [InlineData("Harbor.Lights.S01E04.1080p.WEB.mkv", "Harbor Lights", null, 1, 4, null)]
    [InlineData("Harbor.Lights.2024.S02E10.2160p-OTHER.mkv", "Harbor Lights", 2024, 2, 10, null)]
    [InlineData("Harbor Lights 1x04.mkv", "Harbor Lights", null, 1, 4, null)]
    [InlineData("Harbor.Lights.S01E01-E02.mkv", "Harbor Lights", null, 1, 1, 2)]
    [InlineData("Harbor.Lights.S01E01E02.mkv", "Harbor Lights", null, 1, 1, 2)]
    [InlineData("Harbor Lights (2024)/S01E04.mkv", "Harbor Lights", 2024, 1, 4, null)]
    [InlineData("Harbor.Lights.S03.1080p/S03E04.mkv", "Harbor Lights", null, 3, 4, null)]
    [InlineData("Harbor Lights/Season 02/05 - The Storm.mkv", "Harbor Lights", null, 2, 5, null)]
    [InlineData("Harbor Lights/Temporada 2/Episódio 5.mkv", "Harbor Lights", null, 2, 5, null)]
    [InlineData("Harbor Lights/Specials/Ep 01.mkv", "Harbor Lights", null, 0, 1, null)]
    [InlineData("Harbor Lights (2024)/Season 01/Harbor.Lights.S01E04.mkv", "Harbor Lights", 2024, 1, 4, null)]
    [InlineData("Harbor.Lights.2024.S01.1080p/Harbor.Lights.S01E04.mkv", "Harbor Lights", 2024, 1, 4, null)]
    [InlineData("Other Show (1990)/Harbor.Lights.S01E04.mkv", "Harbor Lights", null, 1, 4, null)]
    [InlineData("Harbor.Lights.S01.1080p.AMZN.WEB-DL.DDP5.1.H.264.DUAL-X1/Harbor.Lights.S01E04.1080p.AMZN.WEB-DL.DDP5.1.H.264.DUAL-X1.mkv", "Harbor Lights", null, 1, 4, null)]
    [InlineData("Harbor Lights/Season 01/Epis\u006f\u0301dio 4.mkv", "Harbor Lights", null, 1, 4, null)]
    [InlineData("[Group] Harbor Lights S01E04 [1080p].mkv", "Harbor Lights", null, 1, 4, null)]
    public void RecognizesEpisodes(string path, string title, int? year, int season, int episode, int? ending)
    {
        var file = One(path);
        Assert.Equal(
            (MediaKind.Episode, title, year, season, episode, ending),
            (file.Kind, file.Title, file.Year, file.Season, file.Episode, file.EndingEpisode));
    }

    [Theory]
    [InlineData("Quiet.River.1984.1080p.BluRay.mkv", "Quiet River", 1984)]
    [InlineData("Station 13 (1995).mkv", "Station 13", 1995)]
    [InlineData("Night.Walker.2049.2017.2160p.mkv", "Night Walker 2049", 2017)]
    [InlineData("1917.2019.1080p.mkv", "1917", 2019)]
    [InlineData("2012.1080p.mkv", "2012", null)]
    [InlineData("Quiet.River.1080p.WEB-DL.mkv", "Quiet River", null)]
    [InlineData("Station - 13.mkv", "Station - 13", null)]
    [InlineData("Quiet River (1984)/Quiet River.mkv", "Quiet River", 1984)]
    [InlineData("Quiet.River.1984.1080p-GRP/qr-1080p.mkv", "Quiet River", 1984)]
    [InlineData("Quiet.River.1984.DD5.1x264.mkv", "Quiet River", 1984)]
    [InlineData("Quiet.River.1984.DC.INTERNAL.REPACK.1080p.BluRay.x264-GRP.Dual-DoVi.mkv", "Quiet River", 1984)]
    [InlineData("Quiet.River.2023.BluRay.1080p.x264.Dual - By Someone/Quiet.River.2023.BluRay.1080p.x264.DTS-GRP.Dual.Someone.mkv", "Quiet River", 2023)]
    [InlineData("Ana.O.Herói.do.Mar.2016.2160p.UHD.BluRay.x265-GRP.mkv", "Ana O Herói do Mar", 2016)]
    [InlineData("Quiet.River.2026.1080p.Blu-ray.Remux.AVC.DTS-HD.MA.5.1-GRP.mkv", "Quiet River", 2026)]
    [InlineData("Quiet.River.2026.2160p.iT.WEB-DL.DDP.5.1.DV.HDR.H265-GRP.mkv", "Quiet River", 2026)]
    [InlineData("Shorts/Quiet River (1984).mkv", "Quiet River", 1984)]
    public void RecognizesMovies(string path, string title, int? year)
    {
        var file = One(path);
        Assert.Equal((MediaKind.Movie, title, year), (file.Kind, file.Title, file.Year));
    }

    [Theory]
    [InlineData("readme.txt", IgnoreReason.NotVideo)]
    [InlineData("Quiet.River.1984.mkv.part", IgnoreReason.NotVideo)]
    [InlineData("console.iso", IgnoreReason.DiscImage)]
    [InlineData("Quiet River/VIDEO_TS/VTS_01_1.VOB", IgnoreReason.DiscFolder)]
    [InlineData("Quiet River/BDMV/STREAM/00001.m2ts", IgnoreReason.DiscFolder)]
    [InlineData("Quiet River/quiet.river-sample.mkv", IgnoreReason.Sample)]
    [InlineData("Quiet River/Sample.mkv", IgnoreReason.Sample)]
    [InlineData("Quiet River/Sample/quiet.river.1984.mkv", IgnoreReason.Sample)]
    [InlineData("Quiet River/Trailers/first.mkv", IgnoreReason.Extra)]
    [InlineData("Quiet River/Quiet River-trailer.mkv", IgnoreReason.Extra)]
    public void IgnoresWhatIsNotATitle(string path, IgnoreReason reason)
    {
        var file = One(path);
        Assert.Equal((MediaKind.Ignored, reason), (file.Kind, file.Reason));
    }

    [Fact]
    public void NumberedNamesAreEpisodesOnlyInASequence()
    {
        Assert.All(
            Classify(["Show/Star Path - 05.mkv", "Show/Star Path - 06.mkv"]),
            file => Assert.Equal((MediaKind.Episode, "Star Path", 1), (file.Kind, file.Title, file.Season)));
        Assert.All(
            Classify(["A/Star Path - 05.mkv", "B/Star Path - 06.mkv"]),
            file => Assert.Equal(MediaKind.Movie, file.Kind));
    }

    [Fact]
    public void AFolderWithSeveralMoviesDoesNotNameThem()
        => Assert.Equal(
            ["First", "Second"],
            Classify(["Collection 1984/First.mkv", "Collection 1984/Second.mkv"]).Select(file => file.Title));

    [Theory]
    [InlineData("Ilha/Capi\u0301tulo 3 x.mkv", "Cap\u00edtulo {episodio}", "Ilha", null, 1, 3)]
    [InlineData("Ilha/Capi\u0301tulo 4 x.mkv", "Capi\u0301tulo {episodio}", "Ilha", null, 1, 4)]
    [InlineData("Vale.Dourado.Cap.045.720p.mkv", "{serie} Cap {episodio}", "Vale Dourado", null, 1, 45)]
    [InlineData("Porto Azul - 2ª Temporada - Ep 07.mkv", "{serie} {temporada}ª Temporada Ep {episodio}", "Porto Azul", null, 2, 7)]
    [InlineData("Estrela Norte [12] [1080p].mkv", "{serie} [{episodio}]", "Estrela Norte", null, 1, 12)]
    [InlineData("Ilha Clara/Cap 03 - O Retorno.mkv", "Cap {episodio}", "Ilha Clara", null, 1, 3)]
    [InlineData("Linha.Costeira.2021.Parte.3.mkv", "{serie} {ano} Parte {episodio}", "Linha Costeira", 2021, 1, 3)]
    public void CustomFormatsAddEpisodes(string path, string format, string title, int? year, int season, int episode)
    {
        Assert.Equal(MediaKind.Movie, One(path).Kind);
        var file = One(path, format);
        Assert.Equal(
            (MediaKind.Episode, title, year, season, episode),
            (file.Kind, file.Title, file.Year, file.Season, file.Episode));
    }

    [Theory]
    [InlineData("Quiet River [1984].mkv", "{serie} [{episodio}]")]
    [InlineData("Station 13 (1995).mkv", "{serie} Cap {episodio}")]
    public void CustomFormatsLeaveMoviesAlone(string path, string format)
        => Assert.Equal(MediaKind.Movie, One(path, format).Kind);

    [Fact]
    public void CustomFormatsNeverOverrideBuiltInRules()
    {
        var file = One("Harbor.Lights.S01E04.Cap.99.mkv", "{serie} Cap {episodio}");
        Assert.Equal((1, 4), (file.Season, file.Episode));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{serie} Cap")]
    [InlineData("{serie} {episodio}")]
    [InlineData("{serie} - {episodio}")]
    [InlineData("{nome} Cap {episodio}")]
    [InlineData("Cap {episodio} {episodio}")]
    [InlineData("Cap {temporada}{episodio}")]
    public void RejectsUnsafeFormats(string text)
    {
        Assert.False(CustomFormat.TryCreate(text, out _, out var error));
        Assert.NotEmpty(error!);
    }
}
