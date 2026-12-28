using System.Linq;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class LocalStationsTests
{
    [Fact]
    public void TheDataIsBuiltIn()
    {
        Assert.True(LocalStations.Count > 2000);
        Assert.True(LocalStations.KnownZip("78701"));
        Assert.False(LocalStations.KnownZip("00000"));
        Assert.False(LocalStations.KnownZip("7870"));
    }

    [Fact]
    public void AustinsBigFourAreLocalToDowntownAustin()
    {
        var near = LocalStations.Near("78701").Select(n => n.Station.Call).ToList();
        Assert.Contains("KTBC", near);
        Assert.Contains("KXAN", near);
        Assert.Contains("KVUE", near);
        Assert.Contains("KEYE", near);
        Assert.DoesNotContain("WFLA", near);
        Assert.DoesNotContain("KRIV", near); // Houston, too far for an antenna
    }

    [Fact]
    public void CallSignsAreFoundInChannelNames()
    {
        Assert.Equal(["KTBC"], LocalStations.CallSigns("FOX 7 (KTBC)"));
        Assert.Equal(["KXAN"], LocalStations.CallSigns("USA | NBC 36 KXAN-DT HD"));
        Assert.Empty(LocalStations.CallSigns("Fox News"));
        Assert.Empty(LocalStations.CallSigns("KTBCX something"));
        Assert.True(LocalStations.Mentions("KXAN", "USA: KXAN (NBC)"));
        Assert.False(LocalStations.Mentions("KXAN", "USA: kxan (NBC)"));
    }

    [Fact]
    public void NewChannelsAreNamedLikeTheLineup()
    {
        Assert.Equal("FOX 7 (KTBC)", LocalStations.ChannelName(LocalStations.Find("KTBC")!));
        var multicast = new LocalStation("WPXI", "PITTSBURGH, PA", "PA", 40.4, -80.0, "NBC, ME-TV", "11.1", "DT", "Pittsburgh");
        Assert.Equal("NBC", LocalStations.Network(multicast));
        Assert.Equal("NBC 11 (WPXI)", LocalStations.ChannelName(multicast));
        Assert.DoesNotContain(",", LocalStations.ChannelName(multicast with { Network = string.Empty }), StringComparison.Ordinal);
    }

    [Fact]
    public void TheLocalsTunerCopiesAnExistingAddress()
    {
        Assert.Equal("https://tv.example/output/m3u/Locals?cachedlogos=false", LocalChannels.LineupUrl("https://tv.example/output/m3u/News?cachedlogos=false", "Locals"));
        Assert.Equal("http://dispatcharr:9191/output/m3u/My%20Locals", LocalChannels.LineupUrl("http://dispatcharr:9191/output/m3u/Sports%20Networks", "My Locals"));
    }

    [Fact]
    public void TheGuideIsTheEntryNamedForTheStation()
    {
        var guide = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase)
        {
            ["KNVA-DT2"] = 2, ["KNVA-DT"] = 3, ["Univision Network HD"] = 9, ["KTFO-CA"] = 5, ["KLRU"] = 7, ["KLRU-DT"] = 8
        };
        Assert.Equal(3, LocalChannels.GuideFor("KNVA", guide));
        Assert.Equal(5, LocalChannels.GuideFor("KTFO", guide));
        Assert.Equal(7, LocalChannels.GuideFor("KLRU", guide));
        Assert.Equal(0, LocalChannels.GuideFor("KAKW", guide));
    }
}
