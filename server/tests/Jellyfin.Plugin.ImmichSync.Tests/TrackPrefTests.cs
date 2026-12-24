namespace Jellyfin.Plugin.ImmichSync.Tests;

using Jellyfin.Plugin.ImmichSync.Playback;
using Xunit;

public class TrackPrefTests
{
    [Theory]
    [InlineData("jpn", false, "jpn")]
    [InlineData(" ENG ", false, "eng")]
    [InlineData("pt-br", false, "pt-br")]
    [InlineData("off", true, "off")]
    [InlineData("off", false, "off")]
    [InlineData("", true, null)]
    [InlineData(null, true, null)]
    [InlineData("e", false, null)]
    [InlineData("toolonglanguage", false, null)]
    [InlineData("en;drop", false, null)]
    [InlineData("eng:forced", true, "eng:forced")]
    [InlineData("ENG:FORCED", true, "eng:forced")]
    [InlineData("eng:forced", false, null)]
    [InlineData(":forced", true, null)]
    public void Clean(string? given, bool allowOff, string? expected)
    {
        Assert.Equal(expected, TrackPrefService.Clean(given, allowOff));
    }
}
