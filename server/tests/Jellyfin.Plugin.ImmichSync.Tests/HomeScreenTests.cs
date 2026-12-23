namespace Jellyfin.Plugin.ImmichSync.Tests;

using System;
using Jellyfin.Plugin.ImmichSync.Rokus;
using Xunit;

public class HomeScreenTests
{
    private sealed class Tv
    {
        public string? LastApp;
        public bool LastHome;
        public string LastPower = "PowerOn";
        public DateTimeOffset LeaveAlone;
        public int HomeCount;
        public DateTimeOffset Now = new(2026, 12, 23, 22, 0, 0, TimeSpan.Zero);

        // One look at the Roku; returns whether Stingray would be opened. Each look is 3 seconds after the last.
        public bool Look(bool home, string app = "", string power = "PowerOn", bool screensaver = false)
        {
            Now = Now.AddSeconds(3);
            return HomeScreenService.Decide("dev", home, screensaver, app, app.StartsWith("tvinput", StringComparison.Ordinal), power, Now, TimeSpan.FromMinutes(10),
                ref LastApp, ref LastHome, ref LastPower, ref LeaveAlone, ref HomeCount);
        }
    }

    [Fact]
    public void LeavingAnotherAppBringsStingrayBack()
    {
        var tv = new Tv();
        tv.Look(false, "12");
        Assert.False(tv.Look(true));
        Assert.True(tv.Look(true));
    }

    [Fact]
    public void HomeFromStingrayIsLeftAloneForTheGraceTime()
    {
        var tv = new Tv();
        tv.Look(false, "dev");
        for (var i = 0; i < 100; i++)
        {
            Assert.False(tv.Look(true));
        }

        tv.Now = tv.Now.AddMinutes(10);
        Assert.True(tv.Look(true));
    }

    [Fact]
    public void TurningTheTvOnOpensStingray()
    {
        var tv = new Tv();
        tv.Look(false, "dev");
        tv.Look(true);
        Assert.False(tv.Look(true, power: "DisplayOff"));
        tv.Look(true);
        Assert.True(tv.Look(true));
    }

    [Fact]
    public void FirstLookAfterStartingLeavesTheHomeScreenAlone()
    {
        var tv = new Tv();
        Assert.False(tv.Look(true));
        Assert.False(tv.Look(true));
    }

    [Fact]
    public void ScreensaverAndScreenOffDoNothing()
    {
        var tv = new Tv();
        tv.Look(false, "12");
        Assert.False(tv.Look(true, screensaver: true));
        Assert.False(tv.Look(true, screensaver: true));
        Assert.False(tv.Look(true, power: "DisplayOff"));
    }

    [Fact]
    public void AnAppOrInputOnScreenIsNeverInterrupted()
    {
        var tv = new Tv();
        for (var i = 0; i < 5; i++)
        {
            Assert.False(tv.Look(false, "12"));
            Assert.False(tv.Look(false, "tvinput.hdmi1"));
        }
    }
}
