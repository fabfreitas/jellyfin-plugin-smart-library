using Jellyfin.Plugin.SmartLibrary.View;

namespace Jellyfin.Plugin.SmartLibrary.Tests;

public class ViewLocationTests
{
    private static readonly string[] _mounts = ["/", "/Volumes/Drive", "/Volumes/Drive 2"];

    [Theory]
    [InlineData("/Volumes/Drive/Media", "/Volumes/Drive/.jellyfin-smart-library")]
    [InlineData(" /Volumes/Drive 2/All/Media/ ", "/Volumes/Drive 2/All/.jellyfin-smart-library")]
    [InlineData("/srv/media", "/srv/.jellyfin-smart-library")]
    public void GoesBesideTheMediaFolder(string source, string expected)
    {
        Assert.True(ViewLocation.TryResolve(source, _mounts, out var view, out _));
        Assert.Equal(expected, view);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("media")]
    [InlineData("/")]
    [InlineData("/Volumes/Drive")]
    [InlineData("/Volumes/Drive/")]
    [InlineData("/Volumes/Drive/.jellyfin-smart-library/Filmes")]
    public void RejectsFoldersThatCannotWork(string? source)
    {
        Assert.False(ViewLocation.TryResolve(source, _mounts, out _, out var error));
        Assert.NotEmpty(error!);
    }
}
