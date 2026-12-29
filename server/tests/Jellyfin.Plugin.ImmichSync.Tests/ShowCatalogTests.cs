using System;
using System.Linq;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class ShowCatalogTests
{
    private static readonly DateTime Now = new(2027, 1, 2, 20, 0, 0, DateTimeKind.Utc);

    private static ShowCatalog.Airing A(string id, string name, double startHours, string series = "", bool isNew = false,
        bool movie = false, string episode = "", string channel = "Adult Swim", params string[] genres) =>
        new(id, "c-" + channel, channel, "225", name, episode, Now.AddHours(startHours), Now.AddHours(startHours + 0.5),
            genres, series, movie, isNew, id == "p1" ? "" : "About " + name, id != "p1");

    [Fact]
    public void Groups_airings_into_shows_by_series_then_name()
    {
        var shows = ShowCatalog.Group(
            [
                A("p1", "Dragon Ball Z Kai", 2, "SH01", true, genres: ["Anime", "Series"]),
                A("p2", "Dragon Ball Z Kai", 26, "SH01", genres: ["Animated"]),
                A("p3", "Rick and Morty", 1, genres: ["Comedy"]),
                A("p4", "rick & morty", 5),
                A("p0", "Ended show", -2)
            ],
            Now);
        Assert.Equal(["Rick and Morty", "Dragon Ball Z Kai"], shows.Select(s => s.Name));
        var dbz = shows[1];
        Assert.Equal((2, 1, "p1", "p2"), (dbz.Airings, dbz.NewAirings, dbz.Next.ProgramId, dbz.ImageProgramId));
        Assert.Equal(["Anime", "Animated"], dbz.Genres);
        Assert.Equal("About Dragon Ball Z Kai", dbz.Overview);
        Assert.Equal(2, shows[0].Airings); // "rick & morty" folds to the same name
    }

    [Fact]
    public void On_air_now_counts_as_next_and_kind_filters()
    {
        var shows = ShowCatalog.Group([A("p1", "Now", -0.25), A("p2", "Film", 1, movie: true)], Now, "series");
        Assert.Single(shows);
        Assert.Equal("Now", shows[0].Name);
        Assert.Single(ShowCatalog.Group([A("p1", "Now", -0.25), A("p2", "Film", 1, movie: true)], Now, "movies"));
    }

    [Fact]
    public void Words_and_genres_match_loosely()
    {
        var a = A("p1", "Dragon Ball Super", 1, episode: "Goku's Fury", genres: ["Anime"]);
        Assert.True(ShowCatalog.MatchesWords(a, "dragon ball"));
        Assert.True(ShowCatalog.MatchesWords(a, "goku"));
        Assert.False(ShowCatalog.MatchesWords(a, "naruto"));
        Assert.True(ShowCatalog.HasGenre(a, "anime"));
        Assert.False(ShowCatalog.HasGenre(a, "News"));
        Assert.Equal("pokemon", ShowCatalog.Fold("Pokémon!"));
    }

    [Fact]
    public void Genre_counts_leave_out_listing_words()
    {
        var shows = ShowCatalog.Group(
            [A("p1", "A", 1, genres: ["Anime", "Series"]), A("p2", "B", 2, genres: ["anime", "Episode"]), A("p3", "C", 3, genres: ["Comedy"])], Now);
        var g = ShowCatalog.Genres(shows);
        Assert.Equal(("Anime", 2), (g[0].Name, g[0].Count));
        Assert.DoesNotContain(g, x => x.Name is "Series" or "Episode");
    }
}
