using System.Linq;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class RegionalNewsTests
{
    [Fact]
    public void Names_are_unique_and_patterns_compile()
    {
        Assert.Equal(RegionalNews.All.Count, RegionalNews.All.Select(c => c.Name.ToLowerInvariant()).Distinct().Count());
        foreach (var c in RegionalNews.All)
        {
            _ = System.Text.RegularExpressions.Regex.IsMatch("x", c.Pattern);
        }
    }

    [Theory]
    [InlineData("CBS News Texas", "US: CBS NEWS TEXAS HD")]
    [InlineData("CBS News Texas", "USA  CBS News Texas")]
    [InlineData("FOX LOCAL Dallas-Fort Worth", "US: FOX LOCAL DALLAS / FORT WORTH")]
    [InlineData("Spectrum News Austin", "US: Spectrum News 1 Austin")]
    [InlineData("Spectrum News Austin", "Spectrum News   Austin (A)")]
    [InlineData("News 12 The Bronx", "News12 Bronx")]
    [InlineData("NBC News Los Angeles", "Peacock Live | NBC News LA")]
    [InlineData("Spectrum Bay News 9", "US: Bay News 9 Tampa")]
    public void Matches_provider_names(string channel, string stream) =>
        Assert.True(RegionalNews.Matches(RegionalNews.Find(channel)!, stream));

    [Theory]
    [InlineData("CBS News Texas", "CBS News Texas Sports")]
    [InlineData("News 12 Connecticut", "News12 Conneticut [Geo-blocked]")]
    [InlineData("FOX LOCAL Houston", "FOX LOCAL Austin")]
    public void Leaves_out_other_streams(string channel, string stream) =>
        Assert.False(RegionalNews.Matches(RegionalNews.Find(channel)!, stream));

    [Fact]
    public void Offers_an_areas_channels()
    {
        // Austin, Texas
        var austin = RegionalNews.Near(30.27, -97.74).Select(c => c.Name).ToList();
        Assert.Contains("FOX LOCAL Austin", austin);
        Assert.Contains("Spectrum News Austin", austin);
        Assert.Contains("Spectrum News San Antonio", austin); // 75 miles away, within its 80
        Assert.DoesNotContain("FOX LOCAL Houston", austin);
        Assert.DoesNotContain("CBS News Chicago", austin);
        Assert.Equal("FOX LOCAL Austin", austin[0]);
    }
}
