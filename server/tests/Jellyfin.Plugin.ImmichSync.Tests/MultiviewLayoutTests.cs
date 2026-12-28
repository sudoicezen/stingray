using System.Linq;
using Jellyfin.Plugin.ImmichSync.Multiview;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class MultiviewLayoutTests
{
    private static string Filter(MultiviewLayout layout, int count)
    {
        var args = MultiviewService.BuildArguments(Enumerable.Range(0, count).Select(i => $"http://x/{i}").ToList(), layout, 0, "/tmp/mv").ToList();
        return args[args.IndexOf("-filter_complex") + 1];
    }

    [Theory]
    [InlineData("pip", MultiviewLayout.PictureInPicture)]
    [InlineData("pip-tl", MultiviewLayout.PipTopLeft)]
    [InlineData("focus", MultiviewLayout.Focus)]
    [InlineData("nonsense", MultiviewLayout.SideBySide)]
    public void NamesRoundTrip(string name, MultiviewLayout layout)
    {
        Assert.Equal(layout, MultiviewLayouts.Parse(name));
        if (name != "nonsense")
        {
            Assert.Equal(name, MultiviewLayouts.Name(layout));
        }
    }

    [Fact]
    public void LayoutsFitTheNumberOfChannels()
    {
        Assert.Equal(MultiviewLayout.Quad, MultiviewLayouts.Fit(MultiviewLayout.PipTopLeft, 3));
        Assert.Equal(MultiviewLayout.Focus, MultiviewLayouts.Fit(MultiviewLayout.Focus, 4));
        Assert.Equal(MultiviewLayout.SideBySide, MultiviewLayouts.Fit(MultiviewLayout.Focus, 2));
        Assert.Equal(MultiviewLayout.PipTopRight, MultiviewLayouts.Fit(MultiviewLayout.PipTopRight, 2));
    }

    [Fact]
    public void ThePictureGoesInTheChosenCorner()
    {
        Assert.Contains("overlay=48:48[v]", Filter(MultiviewLayout.PipTopLeft, 2));
        Assert.Contains("overlay=main_w-overlay_w-48:48[v]", Filter(MultiviewLayout.PipTopRight, 2));
        Assert.Contains("overlay=main_w-overlay_w-48:main_h-overlay_h-48[v]", Filter(MultiviewLayout.PictureInPicture, 2));
    }

    [Fact]
    public void FocusPutsOneBigAndTheRestInAColumn()
    {
        var f = Filter(MultiviewLayout.Focus, 4);
        Assert.Contains("[0:v]scale=1440:810", f);
        Assert.Contains("[3:v]scale=480:270", f);
        Assert.Contains("[c0][t0]overlay=0:135", f);
        Assert.Contains("[o2][t3]overlay=1440:675:shortest=1[v]", f);
        Assert.EndsWith("[v]", f);
        Assert.EndsWith("overlay=1440:405:shortest=1[v]", Filter(MultiviewLayout.Focus, 3));
    }
}
