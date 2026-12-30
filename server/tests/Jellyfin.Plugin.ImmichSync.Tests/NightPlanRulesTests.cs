using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class NightPlanRulesTests
{
    [Theory]
    [InlineData(4, 0, false)]
    [InlineData(4, 2, false)]
    [InlineData(4, 3, true)]
    [InlineData(4, 4, true)]
    [InlineData(null, 9, false)]
    public void Keeps_one_line_free(int? limit, int inUse, bool busy) => Assert.Equal(busy, NightPlanRules.TooBusy(limit, inUse));

    [Fact]
    public void Reads_the_checker_state()
    {
        Assert.False(NightPlanRules.CheckRunning("Scheduler: ✅ Running (owner PID 366)  |  Now: 2026-12-29 15:28 CST\nQueued run: no  |  Check: Idle"));
        Assert.True(NightPlanRules.CheckRunning("Scheduler: ✅ Running\nQueued run: no  |  Check: Running (120/1986)"));
        Assert.False(NightPlanRules.CheckRunning(null));
    }

    [Fact]
    public void Summarises_the_night()
    {
        var checker = "📊 Last Check Results (1,986 streams):\n🕐 Checked: 2026-12-30 06:58:41\n✅ Alive: 1,812\n❌ Dead: 174";
        var sort = "Sorted copies: 131 channels reordered. 1986 copies have measurements (174 found dead, now last).";
        var (summary, details) = NightPlanRules.Summarise(checker, sort, true, "ok", "Last check 2026-12-30T07:15 UTC: nothing flagged.", false);
        Assert.Equal("1986 copies checked: 1812 working, 174 dead · 131 channels re-sorted · guide refreshed.", summary);
        Assert.Contains("Stream Guard: nothing flagged.", details);

        var (busy, _) = NightPlanRules.Summarise(null, null, false, "warning", "Last check ...: 2 channels flagged", true);
        Assert.Equal("Check stopped early (the house was busy); it carries on tomorrow night · Stream Guard flagged channels: see the control room.", busy);
        Assert.Equal("Nothing to report.", NightPlanRules.Summarise(null, null, false, null, null, false).Summary);
    }
}
