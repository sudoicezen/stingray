namespace Jellyfin.Plugin.ImmichSync.Tests;

using Jellyfin.Plugin.ImmichSync.Segments;
using Xunit;

public class ComskipTests
{
    [Fact]
    public void ReadsAdvertBreaksOnly()
    {
        var breaks = Edl.Parse([
            "0.00\t32.47\t0",
            "612.31 845.10 3",
            "900 901.5 1",
            "1000 1000.4 0",
            "garbage",
            "1500,5 1600 0"]);
        Assert.Equal(2, breaks.Count);
        Assert.Equal(0, breaks[0].Start);
        Assert.Equal(324_700_000, breaks[0].End);
        Assert.Equal(6_123_100_000, breaks[1].Start);
    }

    [Fact]
    public void JoinsOverlappingBreaks()
    {
        var breaks = Edl.Parse(["100 200 0", "150 260 0", "300 400 3"]);
        Assert.Equal(2, breaks.Count);
        Assert.Equal(2_600_000_000, breaks[0].End);
    }
}
