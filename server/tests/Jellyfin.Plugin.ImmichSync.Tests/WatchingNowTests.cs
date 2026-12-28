using System.Text.Json.Nodes;
using Jellyfin.Plugin.ImmichSync.Api;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class WatchingNowTests
{
    [Fact]
    public void PeopleShowUnlessTheyTurnItOff()
    {
        Assert.True(WatchingNowController.Shares(null));
        Assert.True(WatchingNowController.Shares(JsonNode.Parse("""{"stingray.theme":"ocean"}""")));
        Assert.False(WatchingNowController.Shares(JsonNode.Parse("""{"stingray.shareWatching":"false"}""")));
        Assert.False(WatchingNowController.Shares(JsonNode.Parse("""{"stingray.shareWatching":false}""")));
        Assert.True(WatchingNowController.Shares(JsonNode.Parse("""{"stingray.shareWatching":"true"}""")));
    }
}
