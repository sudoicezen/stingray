using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class EspnScoresTests
{
    [Theory]
    // Basketball: 4th quarter or OT, <=5 min left, within 6
    [InlineData("basketball/nba", 4, 120, 101, 98, true)]      // Q4, 2:00, 3 apart
    [InlineData("basketball/nba", 5, 60, 110, 108, true)]       // OT, close
    [InlineData("basketball/nba", 4, 120, 101, 90, false)]      // 11 apart, not close
    [InlineData("basketball/nba", 4, 400, 101, 98, false)]      // 6:40 left, too early
    [InlineData("basketball/nba", 3, 60, 70, 69, false)]        // only Q3
    // Football: 4th/OT, <=5 min, within 8
    [InlineData("football/nfl", 4, 180, 24, 17, true)]          // one score
    [InlineData("football/college-football", 4, 90, 35, 28, true)]
    [InlineData("football/nfl", 4, 180, 24, 10, false)]         // 14 apart
    // Hockey: 3rd/OT, <=5 min, within 1
    [InlineData("hockey/nhl", 3, 120, 3, 2, true)]
    [InlineData("hockey/nhl", 3, 120, 4, 2, false)]             // 2 apart
    // Baseball: 8th inning+, within 1, no clock
    [InlineData("baseball/mlb", 9, double.NaN, 4, 3, true)]
    [InlineData("baseball/mlb", 7, double.NaN, 4, 3, false)]    // only 7th
    [InlineData("baseball/mlb", 9, double.NaN, 6, 3, false)]    // 3 apart
    // Unknown sport (soccer etc.): never close
    [InlineData("soccer/eng.1", 2, 60, 1, 0, false)]
    public void IsCloseGame_appliesPerSportThresholds(string league, int period, double clock, int a, int b, bool expected)
    {
        Assert.Equal(expected, EspnScores.IsCloseGame(league, period, clock, a, b));
    }
}
