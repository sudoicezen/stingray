using System;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;
using static Jellyfin.Plugin.ImmichSync.Live.ControlRoomRules;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class ControlRoomRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Sources_are_judged_by_outcome_and_age()
    {
        Assert.Equal(Off, Source(false, "error", Now, Now, 30));
        Assert.Equal(Problem, Source(true, "error", Now, Now, 30));
        Assert.Equal(Warn, Source(true, "success", Now.AddHours(-31), Now, 30));
        Assert.Equal(Ok, Source(true, "idle", Now.AddHours(-2), Now, 30));
    }

    [Fact]
    public void Subscriptions_warn_three_weeks_ahead()
    {
        Assert.Equal(Ok, Expiry(Now.AddDays(45), Now).Level);
        Assert.Equal(Warn, Expiry(Now.AddDays(10), Now).Level);
        Assert.Equal(Problem, Expiry(Now.AddDays(2), Now).Level);
        Assert.Equal(Problem, Expiry(Now.AddDays(-1), Now).Level);
        Assert.StartsWith("expires 13 Feb 2027", Expiry(new DateTime(2027, 2, 13, 0, 51, 0, DateTimeKind.Utc), Now).Text);
        Assert.Equal(string.Empty, Expiry(null, Now).Text);
    }

    [Fact]
    public void Ages_read_naturally_and_dates_parse()
    {
        Assert.Equal("never", Ago(null, Now));
        Assert.Equal("5 min ago", Ago(Now.AddMinutes(-5), Now));
        Assert.Equal("3 h ago", Ago(Now.AddHours(-3), Now));
        Assert.Equal("4 days ago", Ago(Now.AddDays(-4), Now));
        Assert.Equal(new DateTime(2026, 12, 30, 0, 51, 43, DateTimeKind.Utc), Date("2026-12-30T00:51:43.346686Z")!.Value.AddTicks(-3466860));
    }

    [Fact]
    public void Worst_and_attention()
    {
        Assert.Equal(Problem, Worst([Ok, Warn, Problem]));
        Assert.Equal(Ok, Worst([Ok, Off]));
        Assert.Equal(Off, Worst([Off]));
        var list = Attention([
            new Tile("a", "g", "A", Warn, "", [], []),
            new Tile("b", "g", "B", Ok, "", [], []),
            new Tile("c", "g", "C", Problem, "", [], [])
        ]);
        Assert.Equal(["C", "A"], list.ConvertAll(t => t.Name));
    }
}
