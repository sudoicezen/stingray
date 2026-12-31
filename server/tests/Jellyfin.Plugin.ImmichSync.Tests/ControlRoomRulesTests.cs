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

    // Teamarr's real /api/v1/stats/homepage answer on the reference server (2026-12-31)
    private const string TeamarrReal = """{"live_now":0,"games_today":114,"channels_total":116,"channels_team":0,"channels_event":116,"programmes_total":1976,"streams_matched":495,"streams_unmatched":162,"match_percent":75.3,"last_run_status":"completed","last_run_at":"2026-12-31T11:00:21-05:00","next_run_at":"2026-12-31T11:00:00-06:00","scheduler_running":true,"dispatcharr_configured":true}""";

    private static ControlRoomRules.Tile TeamarrTile(string json, DateTime now)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        return ControlRoomRules.Teamarr(doc.RootElement, now);
    }

    [Fact]
    public void TeamarrHealthyAfterARecentRun()
    {
        var tile = TeamarrTile(TeamarrReal, new DateTime(2026, 12, 31, 16, 40, 0, DateTimeKind.Utc));
        Assert.Equal(ControlRoomRules.Ok, tile.Level);
        Assert.Contains("116 game channel(s)", tile.Summary);
        Assert.Contains("495 provider stream(s) matched to games, 162 not (75% matched)", tile.Details[0]);
    }

    [Fact]
    public void TeamarrFailedRunIsAProblem() =>
        Assert.Equal(ControlRoomRules.Problem, TeamarrTile(TeamarrReal.Replace("\"completed\"", "\"failed\""), new DateTime(2026, 12, 31, 16, 40, 0, DateTimeKind.Utc)).Level);

    [Fact]
    public void TeamarrNotRunForHoursOrScheduleOffIsAWarning()
    {
        Assert.Equal(ControlRoomRules.Warn, TeamarrTile(TeamarrReal, new DateTime(2027, 1, 1, 9, 0, 0, DateTimeKind.Utc)).Level);
        var off = TeamarrTile(TeamarrReal.Replace("\"scheduler_running\":true", "\"scheduler_running\":false"), new DateTime(2026, 12, 31, 16, 40, 0, DateTimeKind.Utc));
        Assert.Equal(ControlRoomRules.Warn, off.Level);
        Assert.Contains("schedule is off", off.Summary);
    }

    [Fact]
    public void TeamarrPoorMatchingIsAWarning()
    {
        var tile = TeamarrTile(TeamarrReal.Replace("75.3", "31.0"), new DateTime(2026, 12, 31, 16, 40, 0, DateTimeKind.Utc));
        Assert.Equal(ControlRoomRules.Warn, tile.Level);
        Assert.Contains(tile.Details, d => d.Contains("Fewer than half", StringComparison.Ordinal));
    }
}
