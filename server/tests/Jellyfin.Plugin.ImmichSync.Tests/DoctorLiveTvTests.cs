using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.ImmichSync.Doctor;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class DoctorLiveTvTests
{
    private static LiveTvLook Look(
        int tuners = 1, int tags = 0, int guides = 1, int channels = 100, int noGuide = 0, int noLogo = 0,
        List<(string, int)>? dupes = null, List<string>? every = null, int skipping = 0, bool guard = true) =>
        new(Enumerable.Range(1, tuners).Select(i => ("Tuner " + i, tags)).ToList(), guides, channels, noGuide, noLogo, dupes ?? [], every ?? [], skipping, guard);

    private static List<string> Titles(LiveTvLook look) => DoctorRules.LiveTv(look).Select(f => f.Title).ToList();

    [Fact]
    public void NoLiveTvSaysNothing() => Assert.Empty(DoctorRules.LiveTv(Look(tuners: 0)));

    [Fact]
    public void AWellSetUpServerSaysNothing() => Assert.Empty(Titles(Look(tuners: 3, tags: 1)));

    [Fact]
    public void MissingGuideAndChannelsAreProblems()
    {
        var findings = DoctorRules.LiveTv(Look(guides: 0, channels: 0)).ToList();
        Assert.Equal(2, findings.Count);
        Assert.All(findings, f => Assert.Equal("problem", f.Level));
    }

    [Fact]
    public void ManyChannelsWithoutGuideOrLogoAreWarned()
    {
        var titles = Titles(Look(noGuide: 30, noLogo: 25));
        Assert.Contains(titles, t => t.Contains("nothing in the guide"));
        Assert.Contains(titles, t => t.Contains("no logo"));
        Assert.Empty(Titles(Look(noGuide: 10, noLogo: 10)));
    }

    [Fact]
    public void DuplicatesUntaggedTunersEverySeriesAndGuardAreWarned()
    {
        var titles = Titles(Look(tuners: 2, dupes: [("Adult Swim", 7)], every: ["Friends"], skipping: 1, guard: false));
        Assert.Contains(titles, t => t.Contains("Adult Swim (7)"));
        Assert.Contains(titles, t => t.Contains("none gives its channels tags"));
        Assert.Contains(titles, t => t.Contains("\"Friends\" records every airing"));
        Assert.Contains(titles, t => t.Contains("episode guard is off"));
    }

    private static Dictionary<string, ChecklistStep> Steps(LiveTvLook look, bool folder = true, bool dispatcharr = true) =>
        DoctorRules.LiveTvChecklist(look, folder, dispatcharr).ToDictionary(s => s.Title);

    [Fact]
    public void AFreshServerHasOnlyTheFirstStepsToDo()
    {
        var steps = Steps(Look(tuners: 0, guides: 0, channels: 0), folder: false, dispatcharr: false);
        Assert.False(steps["Add your TV service as a tuner"].Done);
        Assert.False(steps["Add the guide"].Done);
        Assert.False(steps.ContainsKey("Channels show what's on"));
        Assert.True(steps["Link Dispatcharr"].Optional);
    }

    [Fact]
    public void AWellSetUpServerTicksEverything()
    {
        Assert.All(Steps(Look(tuners: 3, tags: 1)).Values, s => Assert.True(s.Done, s.Title));
    }

    [Fact]
    public void GapsAreNamed()
    {
        var steps = Steps(Look(tuners: 2, tags: 0, channels: 100, noGuide: 30, every: ["Friends"]));
        Assert.False(steps["Channels show what's on"].Done);
        Assert.Contains("30 of 100", steps["Channels show what's on"].Detail);
        Assert.Contains("Tuner 1, Tuner 2", steps["Tag each tuner's channels"].Detail);
        Assert.Contains("Friends", steps["Series recordings skip what you have"].Detail);
    }

    [Fact]
    public void OneTunerNeedsNoTags() => Assert.False(Steps(Look(tuners: 1, tags: 0)).ContainsKey("Tag each tuner's channels"));
}
