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
}
