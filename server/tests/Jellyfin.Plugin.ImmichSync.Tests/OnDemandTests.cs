using System;
using System.Linq;
using System.Text.Json;
using Jellyfin.Plugin.ImmichSync.Doctor;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class OnDemandTests
{
    [Fact]
    public void ALibraryOfStrmFilesIsOnDemand()
    {
        Assert.True(OnDemandLibraries.LooksOnDemand(["/x/a.strm", "/x/b.strm", "/x/c.mkv", "/x/d.strm"]));
        Assert.False(OnDemandLibraries.LooksOnDemand(["/x/a.mkv", "/x/b.mp4", "/x/c.strm"]));
        Assert.False(OnDemandLibraries.LooksOnDemand(["/x/a.strm", null]));
    }

    [Fact]
    public void HidingAddsTheLibrariesOnceAndShowingTakesThemAway()
    {
        var vod = new[] { Guid.Parse("11111111-2222-3333-4444-555555555555") };
        var hidden = OnDemandLibraries.LatestExcludes(["aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", "11111111222233334444555555555555"], vod, hide: true);
        Assert.Equal(2, hidden.Length);
        Assert.Contains("11111111222233334444555555555555", hidden);
        var shown = OnDemandLibraries.LatestExcludes(hidden, vod, hide: false);
        Assert.Equal(["aaaaaaaabbbbccccddddeeeeeeeeeeee"], shown);
    }

    [Fact]
    public void FilmsPlayingThroughDispatcharrCountAsStreams()
    {
        var accounts = JsonDocument.Parse("""[{"is_active":true,"locked":false,"profiles":[{"is_active":true,"max_streams":4}]}]""").RootElement;
        var stats = JsonDocument.Parse("""{"live":{"channels":[{"channel_id":"ABC","channel_name":"News"}]}}""").RootElement;
        var vod = JsonDocument.Parse("""{"vod_connections":[{"client_id":"c1","content_name":"A Film"},{"session_id":"c2","content_name":"Show - Pilot"}],"total_connections":2}""").RootElement;
        var status = DispatcharrClient.Parse(accounts, stats, vod);
        Assert.Equal(3, status.InUse);
        Assert.Equal(1, status.Free);
        Assert.Equal(["c1", "c2"], status.Vod.Select(v => v.ClientId));
        Assert.Equal(1, DispatcharrClient.Parse(accounts, stats).InUse);
    }

    [Fact]
    public void TheDoctorWarnsAboutBackgroundReadsOfOnDemandLibraries()
    {
        var findings = DoctorRules.OnDemand([("On Demand Movies", true, false), ("On Demand Shows", false, false)], introSkipper: true).ToList();
        Assert.Equal(2, findings.Count);
        Assert.Contains("trickplay previews", findings[0].Title);
        Assert.Contains("Intro Skipper", findings[1].Title);
        Assert.Empty(DoctorRules.OnDemand([], introSkipper: true));
    }

    [Fact]
    public void ADeadFirstVersionFallsBackToOneThatAnswers()
    {
        Assert.Equal(new OnDemandHealth.Verdict(true, null), OnDemandHealth.Decide([("a", true), ("b", false)]));
        Assert.Equal(new OnDemandHealth.Verdict(true, "b"), OnDemandHealth.Decide([("a", false), ("b", true)]));
        Assert.Equal(new OnDemandHealth.Verdict(false, null), OnDemandHealth.Decide([("a", false), ("b", false)]));
        Assert.Equal(new OnDemandHealth.Verdict(true, null), OnDemandHealth.Decide([]));
    }
}
