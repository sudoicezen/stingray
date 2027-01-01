using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class DispatcharrErrorTests
{
    [Fact]
    public void ReadsDispatcharrsError()
    {
        Assert.Equal("No alternate streams available for this channel", DispatcharrClient.ErrorOf("{\"error\": \"No alternate streams available for this channel\", \"current_stream_id\": 4}"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<html>Bad gateway</html>")]
    [InlineData("{\"message\": \"ok\"}")]
    public void NoErrorWhenThereIsNone(string? body)
    {
        Assert.Null(DispatcharrClient.ErrorOf(body));
    }

    [Fact]
    public void ReadsTheSourceAChannelIsPlaying()
    {
        Assert.Equal((39358, "active"), Jellyfin.Plugin.ImmichSync.Live.DispatcharrClient.StreamOf("{\"channel_id\":\"x\",\"state\":\"active\",\"stream_id\":39358}"));
        Assert.Equal(((int?)null, "buffering"), Jellyfin.Plugin.ImmichSync.Live.DispatcharrClient.StreamOf("{\"state\":\"buffering\"}"));
        Assert.Equal(((int?)null, (string?)null), Jellyfin.Plugin.ImmichSync.Live.DispatcharrClient.StreamOf("not json"));
    }
}
