using System.Net;
using Jellyfin.Plugin.ImmichSync.Security;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class StreamGuardTests
{
    [Theory]
    [InlineData("/Videos/2855ac61a3397ea64ababdbde792ad52/stream", true)]
    [InlineData("/videos/2855ac61-a339-7ea6-4aba-bdbde792ad52/stream.mkv", true)]
    [InlineData("/Videos/abc/master.m3u8", true)]
    [InlineData("/Videos/abc/main.m3u8", true)]
    [InlineData("/Videos/abc/hls1/main/12.mp4", true)]
    [InlineData("/Audio/abc/stream.mp3", true)]
    [InlineData("/Audio/abc/universal", true)]
    [InlineData("/Items/abc/Images/Primary", false)]
    [InlineData("/Videos/abc/Subtitles/3/0/Stream.vtt", false)]
    [InlineData("/Stingray/Live/abc/sig/index.m3u8", false)]
    [InlineData("/Users/Me", false)]
    public void OnlyStreamAddressesAreGuarded(string path, bool guarded) => Assert.Equal(guarded, StreamGuard.IsStreamPath(path));

    [Fact]
    public void TheServerAndListedAddressesAreExcepted()
    {
        Assert.True(StreamGuard.IsExcepted(IPAddress.Loopback, null));
        Assert.True(StreamGuard.IsExcepted(IPAddress.Parse("::ffff:127.0.0.1"), null));
        Assert.True(StreamGuard.IsExcepted(IPAddress.Parse("192.168.1.60"), "192.168.1.60"));
        Assert.True(StreamGuard.IsExcepted(IPAddress.Parse("192.168.5.9"), "10.0.0.1, 192.168.5.0/24"));
        Assert.False(StreamGuard.IsExcepted(IPAddress.Parse("203.0.113.7"), "192.168.0.0/16"));
        Assert.False(StreamGuard.IsExcepted(null, "0.0.0.0/0"));
    }
}
