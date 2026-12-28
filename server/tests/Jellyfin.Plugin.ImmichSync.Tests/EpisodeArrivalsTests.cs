using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class EpisodeArrivalsTests
{
    [Fact]
    public void EpisodesAreNamedBySeasonAndNumber()
    {
        Assert.Equal("S10E9 The Last One", EpisodeArrivals.Label(10, 9, "The Last One"));
        Assert.Equal("Pilot", EpisodeArrivals.Label(null, 1, "Pilot"));
    }

    [Fact]
    public void SeveralEpisodesMakeOneNotice()
    {
        Assert.Equal("New episode of Friends: S10E9 The Last One", EpisodeArrivals.Text(new("Friends", ["S10E9 The Last One"])));
        Assert.Equal("3 new episodes of Friends: S10E7 to S10E9", EpisodeArrivals.Text(new("Friends", ["S10E7", "S10E8", "S10E9"])));
    }
}
