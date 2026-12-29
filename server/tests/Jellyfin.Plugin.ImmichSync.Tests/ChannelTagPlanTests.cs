using System.Collections.Generic;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class ChannelTagPlanTests
{
    private static readonly string Texas = ChannelTagPlan.ChannelIdPrefix("m3u", "http://d.example/output/m3u/Texas");
    private static readonly string Adult = ChannelTagPlan.ChannelIdPrefix("m3u", "http://d.example/output/m3u/Adult");

    private static ChannelTagPlan.Channel Ch(string id, string prefix, params string[] tags) => new(id, prefix + "abc", tags);

    [Fact]
    public void PrefixHasJellyfinsShape()
    {
        Assert.Matches("^m3u_[0-9a-f]{32}$", Texas);
        Assert.NotEqual(Texas, Adult);
        Assert.Equal(Texas, ChannelTagPlan.ChannelIdPrefix("m3u", "http://d.example/output/m3u/Texas"));
    }

    [Fact]
    public void SplitTagsTrimsAndDropsRepeats()
    {
        Assert.Equal(new[] { "Texas locals", "News" }, ChannelTagPlan.SplitTags(" Texas locals, News ,news,, "));
        Assert.Empty(ChannelTagPlan.SplitTags(null));
    }

    [Fact]
    public void TunerTagsAreAddedAndRemembered()
    {
        var rules = new Dictionary<string, List<string>> { [Texas] = ["Texas locals", "News"] };
        var (changes, added) = ChannelTagPlan.Plan([Ch("a", Texas), Ch("b", Adult)], rules, []);
        Assert.Equal(new[] { "Texas locals", "News" }, changes["a"]);
        Assert.False(changes.ContainsKey("b"));
        Assert.Contains("a:texas locals", added);
        Assert.Contains("a:news", added);
    }

    [Fact]
    public void OnlyOurOwnTagsComeOff()
    {
        // "Favourite" was put there by hand; "News" by us, and the tuner no longer has it
        var rules = new Dictionary<string, List<string>> { [Texas] = ["Texas locals"] };
        var (changes, added) = ChannelTagPlan.Plan([Ch("a", Texas, "Texas locals", "News", "Favourite")], rules, ["a:texas locals", "a:news"]);
        Assert.Equal(new[] { "Texas locals", "Favourite" }, changes["a"]);
        Assert.DoesNotContain("a:news", added);
        Assert.Contains("a:texas locals", added);
    }

    [Fact]
    public void AHandAddedTagThatMatchesStaysTheAdmins()
    {
        // The admin tagged it Adult by hand before the tuner rule existed: untagging the tuner must not remove it
        var rules = new Dictionary<string, List<string>> { [Adult] = ["Adult"] };
        var (changes, added) = ChannelTagPlan.Plan([Ch("x", Adult, "Adult")], rules, []);
        Assert.Empty(changes);
        Assert.DoesNotContain("x:adult", added);
        var (later, _) = ChannelTagPlan.Plan([Ch("x", Adult, "Adult")], new Dictionary<string, List<string>>(), added);
        Assert.Empty(later);
    }

    [Fact]
    public void NothingChangesWhenAllIsInPlace()
    {
        var rules = new Dictionary<string, List<string>> { [Adult] = ["Adult"] };
        var (changes, added) = ChannelTagPlan.Plan([Ch("x", Adult, "Adult")], rules, ["x:adult"]);
        Assert.Empty(changes);
        Assert.Contains("x:adult", added);
    }

    [Fact]
    public void PlaylistGroupsAreKeyedLikeJellyfin()
    {
        var playlist = "#EXTM3U\n#EXTINF:-1 tvg-id=\"100\" tvg-chno=\"100\" group-title=\"News\",Fox News\nhttp://d.example/proxy/ts/stream/aaa\n"
            + "#EXTINF:-1 tvg-id=\"200\",No group\nhttp://d.example/proxy/ts/stream/bbb\n"
            + "#EXTINF:-1 group-title=\"Kids & Family\",Disney\r\nhttp://d.example/proxy/ts/stream/ccc\r\n";
        var groups = ChannelTagPlan.PlaylistGroups(playlist, Texas);
        Assert.Equal(2, groups.Count);
        var news = Assert.Single(groups, g => g.Value == "News").Key;
        Assert.Matches("^m3u_[0-9a-f]{32}[0-9a-f]{32}$", news);
        Assert.StartsWith(Texas, news);
        // The same address hashes the same way as the tuner prefix does (Jellyfin's GetMD5)
        Assert.Equal(ChannelTagPlan.ChannelIdPrefix("x", "http://d.example/proxy/ts/stream/aaa")[2..], news[Texas.Length..]);
        Assert.Contains("Kids & Family", groups.Values);
    }

    [Fact]
    public void GroupTagsFollowTheGroupButNeverOnAdultChannels()
    {
        var none = new Dictionary<string, List<string>>();
        var adultRule = new Dictionary<string, List<string>> { [Adult] = ["Adult"] };
        var (changes, added) = ChannelTagPlan.Plan([Ch("a", Texas)], none, [], new Dictionary<string, string> { [Texas + "abc"] = "News" });
        Assert.Equal(new[] { "News" }, changes["a"]);
        // Moved to another group: the old group tag goes, the new one comes
        var (moved, _) = ChannelTagPlan.Plan([Ch("a", Texas, "News")], none, added, new Dictionary<string, string> { [Texas + "abc"] = "Sports" });
        Assert.Equal(new[] { "Sports" }, moved["a"]);
        var (adult, _) = ChannelTagPlan.Plan([Ch("x", Adult)], adultRule, [], new Dictionary<string, string> { [Adult + "abc"] = "XXX" });
        Assert.Equal(new[] { "Adult" }, adult["x"]);
    }
}
