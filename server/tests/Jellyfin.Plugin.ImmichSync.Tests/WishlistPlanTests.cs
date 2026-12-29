using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class WishlistPlanTests
{
    private static readonly DateTime Now = new(2027, 1, 2, 20, 0, 0, DateTimeKind.Utc);
    private static readonly HashSet<string> None = [];

    private static ShowCatalog.Airing A(string id, string name, double hours, string episode = "", bool isNew = true, string channel = "as",
        bool movie = false, params string[] genres) =>
        new(id, channel, channel, "1", name, episode, Now.AddHours(hours), Now.AddHours(hours + 0.5), genres, "", movie, isNew, "", false);

    [Fact]
    public void A_rule_needs_a_genre_or_words()
    {
        Assert.False(WishlistPlan.IsUsable(new WishlistRule()));
        Assert.False(WishlistPlan.IsUsable(new WishlistRule { Words = "x" }));
        Assert.True(WishlistPlan.IsUsable(new WishlistRule { Genre = "Anime" }));
        Assert.True(WishlistPlan.IsUsable(new WishlistRule { Words = "Dragon Ball" }));
        Assert.Empty(WishlistPlan.ToRecord(new WishlistRule(), [A("p1", "Anything", 1)], None, None, Now, 10));
    }

    [Fact]
    public void Records_new_matches_once_per_episode_within_the_horizon()
    {
        var rule = new WishlistRule { Genre = "Anime" };
        var airings = new[]
        {
            A("p1", "Gachiakuta", 3, "Ep 1", genres: ["Anime"]),
            A("p2", "Gachiakuta", 27, "Ep 1", genres: ["Anime"]), // the same episode again: only the first
            A("p3", "Gachiakuta", 4, "Ep 2", isNew: false, genres: ["Anime"]), // a repeat: new only
            A("p4", "Family Guy", 2, "Ep 9", genres: ["Comedy"]),
            A("p5", "Lazarus", 100, "Ep 3", genres: ["Anime"]), // beyond three days
            A("p6", "Wind Breaker", -0.2, "Ep 4", genres: ["Anime"]) // already begun
        };
        Assert.Equal(["p1"], WishlistPlan.ToRecord(rule, airings, None, None, Now, 10).Select(a => a.ProgramId));
        rule.NewOnly = false;
        Assert.Equal(["p1", "p3"], WishlistPlan.ToRecord(rule, airings, None, None, Now, 10).Select(a => a.ProgramId));
    }

    [Fact]
    public void Skips_what_is_already_scheduled_and_keeps_to_the_cap_and_channel()
    {
        var airings = Enumerable.Range(1, 6).Select(i => A("p" + i, "Dragon Ball Super", i, "Ep " + i, channel: i % 2 == 0 ? "cn" : "as")).ToList();
        var rule = new WishlistRule { Words = "dragon ball" };
        var already = new HashSet<string> { WishlistPlan.EpisodeKey(airings[0]) };
        Assert.Equal(["p2", "p3"], WishlistPlan.ToRecord(rule, airings, new HashSet<string> { "p4" }, already, Now, 2).Select(a => a.ProgramId));
        rule.ChannelId = "as";
        Assert.Equal(["p1", "p3", "p5"], WishlistPlan.ToRecord(rule, airings, None, None, Now, 10).Select(a => a.ProgramId));
    }

    [Fact]
    public void Describes_rules()
    {
        Assert.Equal("New Anime on Adult Swim", WishlistPlan.Describe(new WishlistRule { Genre = "Anime" }, "Adult Swim"));
        Assert.Equal("Any Comedy with \u201cchristmas\u201d on any channel", WishlistPlan.Describe(new WishlistRule { Genre = "Comedy", Words = "christmas", NewOnly = false }, ""));
    }
}
