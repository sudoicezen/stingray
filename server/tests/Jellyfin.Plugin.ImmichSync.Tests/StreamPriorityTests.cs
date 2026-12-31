using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class StreamPriorityTests
{
    [Fact]
    public void TheHouseholdCanUseTheLastStreams()
    {
        Assert.True(StreamPriority.CanStart(1, atHome: true, reserved: 1));
        Assert.False(StreamPriority.CanStart(1, atHome: false, reserved: 1));
        Assert.True(StreamPriority.CanStart(2, atHome: false, reserved: 1));
        Assert.False(StreamPriority.CanStart(0, atHome: true, reserved: 0));
        Assert.True(StreamPriority.CanStart(null, atHome: false, reserved: 3));
    }

    [Fact]
    public void OutsideViewersAreToldStreamsAreKept()
    {
        Assert.Contains("kept for the household (1)", StreamPriority.OutOfStreamsMessage("News", atHome: false, reserved: 1));
        Assert.Contains("All of your TV service's streams are in use", StreamPriority.OutOfStreamsMessage("News", atHome: true, reserved: 1));
    }

    [Fact]
    public void HouseholdFirstTakesAnOutsideStreamOnly()
    {
        var streams = new[]
        {
            new StreamInUse("pool:a", "News", "Guest (bob)", true, null, Outside: false),
            new StreamInUse("pool:b", "Sports", "Phone (amy)", false, "an administrator is watching", Outside: true),
            new StreamInUse("vod:c", "A Film (on demand)", "Laptop (ken)", true, null, Outside: true)
        };
        Assert.Equal("vod:c", StreamPriority.OutsideToTake(streams, atHome: true, homeFirst: true)?.Id);
        Assert.Null(StreamPriority.OutsideToTake(streams, atHome: false, homeFirst: true));
        Assert.Null(StreamPriority.OutsideToTake(streams, atHome: true, homeFirst: false));
    }

    [Theory]
    [InlineData(2, 0, true)]   // one for the preview, one still free
    [InlineData(1, 0, false)]  // the last free stream: not for a preview
    [InlineData(1, 1, true)]   // an idle channel can make way
    [InlineData(0, 1, false)]
    [InlineData(0, 0, false)]
    [InlineData(int.MaxValue, 0, true)] // already playing in the TV service: joining costs nothing
    public void PreviewNeverTakesTheLastStream(int free, int idle, bool expected) =>
        Assert.Equal(expected, StreamPriority.PreviewHasRoom(free, idle, 0));

    [Fact]
    public void PreviewLeavesTheHouseholdsStreamsToo() =>
        Assert.False(StreamPriority.PreviewHasRoom(2, 0, 1)); // 2 free, 1 kept for the household: no preview
}
