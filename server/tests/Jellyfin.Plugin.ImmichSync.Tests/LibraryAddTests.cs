using Jellyfin.Plugin.ImmichSync.LibraryAdd;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class LibraryAddTests
{
    [Theory]
    [InlineData(2160, "WEBDL-2160p")]
    [InlineData(1080, "WEBDL-1080p")]
    [InlineData(1036, "WEBDL-1080p")]
    [InlineData(720, "WEBDL-720p")]
    [InlineData(576, "WEBDL-480p")]
    [InlineData(0, "WEBDL-1080p")]
    public void QualityNamesRadarrAndSonarrRecognise(int height, string expected) =>
        Assert.Equal(expected, ProviderDownloads.QualityFor(height));

    [Fact]
    public void NamesTheyCanParse()
    {
        var film = new DownloadJob { Kind = "movie", Title = "Mission: Impossible", Year = 1996 };
        Assert.Equal(("Mission Impossible (1996)", "Mission Impossible (1996) WEBDL-1080p.mp4"), ProviderDownloads.NamesFor(film, "WEBDL-1080p", ".mp4"));

        var episode = new DownloadJob { Kind = "episode", Title = "Love & Hip Hop: The Final Chapter", Season = 1, Episode = 6 };
        Assert.Equal(("Love & Hip Hop The Final Chapter - S01E06", "Love & Hip Hop The Final Chapter - S01E06 - WEBDL-720p.mkv"), ProviderDownloads.NamesFor(episode, "WEBDL-720p", ".mkv"));
        Assert.Equal("episode:0:1:6", episode.Key);
    }

    [Fact]
    public void CatalogueNamesCompareWithoutYearsAndPunctuation()
    {
        Assert.Equal(ProviderDownloads.Comparable("Mission: Impossible"), ProviderDownloads.Comparable("Mission Impossible (1996)"));
        Assert.NotEqual(ProviderDownloads.Comparable("Mission: Impossible"), ProviderDownloads.Comparable("Mission: Impossible II"));
    }

    [Theory]
    [InlineData("radarr", "radarr", "http://radarr:7878")]
    [InlineData("sonarr", "sonarr", "http://sonarr:8989")]
    [InlineData("192.0.2.5", "radarr", "http://192.0.2.5:7878")]
    [InlineData("http://192.0.2.5:7000/radarr/", "radarr", "http://192.0.2.5:7000/radarr")]
    [InlineData("https://arr.example.com/sonarr", "sonarr", "https://arr.example.com/sonarr")]
    public void TypedAddressesAreCompleted(string typed, string kind, string expected) =>
        Assert.Equal(expected, ArrClient.Normalize(typed, kind));
}
