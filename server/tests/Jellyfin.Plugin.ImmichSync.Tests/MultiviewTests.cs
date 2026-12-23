using Jellyfin.Plugin.ImmichSync.Multiview;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class MultiviewTests
{
    private static string Filter(IReadOnlyList<string> args) => args[args.ToList().IndexOf("-filter_complex") + 1];

    private static int Inputs(IReadOnlyList<string> args) => args.Count(a => a == "-i");

    [Fact]
    public void SideBySideHasTwoInputsAndAudioFromTheChosenChannel()
    {
        var args = MultiviewService.BuildArguments(["http://a", "http://b"], MultiviewLayout.SideBySide, 1, "/tmp/x");
        Assert.Equal(2, Inputs(args));
        Assert.Contains("hstack=inputs=2", Filter(args), StringComparison.Ordinal);
        Assert.Contains("1:a:0?", args);
    }

    [Fact]
    public void QuadWithFourChannelsStacksFourTiles()
    {
        var args = MultiviewService.BuildArguments(["http://a", "http://b", "http://c", "http://d"], MultiviewLayout.Quad, 3, "/tmp/x");
        Assert.Equal(4, Inputs(args));
        Assert.Contains("xstack=inputs=4:layout=0_0|w0_0|0_h0|w0_h0", Filter(args), StringComparison.Ordinal);
        Assert.DoesNotContain("color=c=black", Filter(args), StringComparison.Ordinal);
        Assert.Contains("3:a:0?", args);
    }

    [Fact]
    public void QuadWithThreeChannelsFillsTheLastTileWithBlack()
    {
        var args = MultiviewService.BuildArguments(["http://a", "http://b", "http://c"], MultiviewLayout.Quad, 0, "/tmp/x");
        Assert.Equal(3, Inputs(args));
        Assert.Contains("color=c=black:s=960x540:r=30[t3]", Filter(args), StringComparison.Ordinal);
    }
}
