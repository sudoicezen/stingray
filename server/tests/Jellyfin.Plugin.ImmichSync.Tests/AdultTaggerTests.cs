using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class AdultTaggerTests
{
    [Fact]
    public void PrefixHasJellyfinsShape()
    {
        // Jellyfin's M3U tuner: "m3u_" + the address's MD5 as a 32-character Guid
        var prefix = AdultChannelTagger.ChannelIdPrefix("m3u", "http://dispatcharr.example:9191/output/m3u/Adult");
        Assert.StartsWith("m3u_", prefix);
        Assert.Equal(36, prefix.Length);
        Assert.Matches("^m3u_[0-9a-f]{32}$", prefix);
    }

    [Fact]
    public void SameAddressSamePrefixOtherAddressOther()
    {
        var a = AdultChannelTagger.ChannelIdPrefix("m3u", "http://x/output/m3u/News");
        Assert.Equal(a, AdultChannelTagger.ChannelIdPrefix("m3u", "http://x/output/m3u/News"));
        Assert.NotEqual(a, AdultChannelTagger.ChannelIdPrefix("m3u", "http://x/output/m3u/Adult"));
    }
}
