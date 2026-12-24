using Jellyfin.Plugin.ImmichSync.Doctor;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class DoctorSkipIntroTests
{
    [Fact]
    public void QuietWhenMarkersExistOrTooFewEpisodes()
    {
        Assert.Null(DoctorRules.SkipIntro("Shows", 30, 4, 1));
        Assert.Null(DoctorRules.SkipIntro("Shows", 3, 0, 0));
    }

    [Fact]
    public void SaysWhetherAProviderIsMissing()
    {
        Assert.Contains("no segment provider", DoctorRules.SkipIntro("Shows", 30, 0, 0)!.Title);
        Assert.Contains("newest episodes", DoctorRules.SkipIntro("Shows", 30, 0, 2)!.Title);
    }
}
