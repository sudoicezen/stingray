namespace Jellyfin.Plugin.ImmichSync.Tests;

using System;
using Jellyfin.Plugin.ImmichSync.Immich;
using Xunit;

public class OnThisDayTests
{
    private static DateTimeOffset On(int y, int m, int d) => new(y, m, d, 14, 30, 0, TimeSpan.Zero);

    [Fact]
    public void SameDayInAnEarlierYear() => Assert.True(OnThisDay.Matches(On(2019, 12, 23), 12, 23, 0));

    [Fact]
    public void OtherDaysOnlyWithinTheWindow()
    {
        Assert.False(OnThisDay.Matches(On(2019, 12, 24), 12, 23, 0));
        Assert.True(OnThisDay.Matches(On(2019, 12, 25), 12, 23, 2));
        Assert.False(OnThisDay.Matches(On(2019, 12, 27), 12, 23, 2));
    }

    [Fact]
    public void WindowCrossesNewYear()
    {
        Assert.True(OnThisDay.Matches(On(2020, 1, 1), 12, 30, 3));
        Assert.True(OnThisDay.Matches(On(2019, 12, 30), 1, 1, 3));
    }

    [Fact]
    public void LeapDayFallsBackToThe28th() => Assert.True(OnThisDay.Matches(On(2019, 2, 28), 2, 29, 0));
}
