using System;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class SafeRestartTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 18, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Ahead = TimeSpan.FromMinutes(10);

    private static SafeRestart.Timer T(string status, int startMin, int endMin) => new("Show", status, Now.AddMinutes(startMin), Now.AddMinutes(endMin));

    [Fact]
    public void QuietWhenNothingRecordsOrPlays()
    {
        Assert.Empty(SafeRestart.Busy([T("New", 60, 120), T("Cancelled", -5, 30), T("Completed", -90, -30)], 0, Now, Ahead));
    }

    [Fact]
    public void ARecordingUnderWayWaits()
    {
        var busy = SafeRestart.Busy([T("InProgress", -30, 37)], 0, Now, Ahead);
        Assert.Equal("Show is recording (ends in 37 minutes)", Assert.Single(busy));
    }

    [Fact]
    public void ARecordingAboutToStartWaits()
    {
        Assert.Equal("Show starts recording in 5 minutes", Assert.Single(SafeRestart.Busy([T("New", 5, 65)], 0, Now, Ahead)));
        Assert.Empty(SafeRestart.Busy([T("New", 11, 65)], 0, Now, Ahead));
    }

    [Fact]
    public void ANewTimerPastItsStartCountsAsRecording()
    {
        Assert.Single(SafeRestart.Busy([T("New", -1, 59)], 0, Now, Ahead));
    }

    [Fact]
    public void PeopleWatchingWait()
    {
        Assert.Equal("2 people are watching", Assert.Single(SafeRestart.Busy([], 2, Now, Ahead)));
    }
}
