using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.ImmichSync.Stations;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class StationTests
{
    private static readonly DateTime Now = new(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    private static StationTitle Movie(string name, string[] genres, float? rating = null, string? rated = "PG-13", int year = 2000, string? tmdb = null, int minutes = 100) =>
        new(Guid.NewGuid(), name, false, null, null, null, null, minutes, genres, rating, null, rated, year, [], [], null, Now.AddDays(-100), tmdb);

    private static List<StationTitle> Show(string name, int episodes, string[] genres, float rating = 7, int minutes = 22, string rated = "TV-PG")
    {
        var series = Guid.NewGuid();
        return Enumerable.Range(1, episodes).Select(i => new StationTitle(Guid.NewGuid(), $"Episode {i}", true, series, name, 1 + ((i - 1) / 10), 1 + ((i - 1) % 10), minutes, genres, rating, null, rated, 2005, ["Network A"], [], null, Now.AddDays(-50), null)).ToList();
    }

    [Theory]
    [InlineData("G", 0)]
    [InlineData("TV-Y7", 1)]
    [InlineData("PG", 2)]
    [InlineData("TV-PG", 2)]
    [InlineData("PG-13", 3)]
    [InlineData("TV-14", 3)]
    [InlineData("R", 4)]
    [InlineData("NC-17", 5)]
    [InlineData("US-PG-13", 3)]
    [InlineData(null, 4)]
    [InlineData("Not Rated", 4)]
    public void ParentalLevels(string? rating, int level) => Assert.Equal(level, StationRules.Level(rating));

    [Fact]
    public void SeveralGenresMeanEveryOne()
    {
        var channel = new StationChannel { Genres = ["Action", "Comedy"] };
        Assert.True(StationRules.Fits(channel, Movie("Both", ["Action", "Comedy"]), Now));
        Assert.False(StationRules.Fits(channel, Movie("One", ["Action"]), Now));
        channel.AnyGenre = true;
        Assert.True(StationRules.Fits(channel, Movie("One", ["Action"]), Now));
    }

    [Fact]
    public void RatingCapIsAHardLimit()
    {
        var kids = new StationChannel { MaxRating = "PG" };
        Assert.True(StationRules.Fits(kids, Movie("Cartoon", ["Animation"], rated: "G"), Now));
        Assert.False(StationRules.Fits(kids, Movie("Slasher", ["Horror"], rated: "R"), Now));
        Assert.False(StationRules.Fits(kids, Movie("Unrated", ["Animation"], rated: null), Now));
    }

    [Fact]
    public void DieHardIsAChristmasFilm()
    {
        var dieHard = Movie("Die Hard", ["Action", "Thriller"], 8.2f, "R", 1988, tmdb: "562");
        var dieHard2 = Movie("Die Hard 2", ["Action", "Thriller"], 7.1f, "R", 1990, tmdb: "1573");
        Assert.True(StationRules.IsSeasonal("christmas", dieHard));
        Assert.True(StationRules.IsSeasonal("christmas", dieHard2));
        Assert.False(StationRules.IsSeasonal("halloween", dieHard));
    }

    [Fact]
    public void SeasonsComeFromTheLibraryAndTheOwner()
    {
        var horror = Movie("Night Thing", ["Horror"]);
        var elf = Movie("A Christmas Tale", ["Comedy"]);
        var plain = Movie("Plain", ["Drama"]);
        Assert.True(StationRules.IsSeasonal("halloween", horror));
        Assert.True(StationRules.IsSeasonal("christmas", elf));
        Assert.False(StationRules.IsSeasonal("christmas", plain));
        Assert.True(StationRules.IsSeasonal("christmas", plain, added: [plain.Id]));
        Assert.False(StationRules.IsSeasonal("christmas", elf, removed: [elf.Id]));
    }

    [Fact]
    public void SeasonsBuildTowardsTheDayThenStop()
    {
        var early = StationRules.SeasonAt(new DateTime(2027, 10, 2, 12, 0, 0));
        var late = StationRules.SeasonAt(new DateTime(2027, 10, 28, 12, 0, 0));
        var night = StationRules.SeasonAt(new DateTime(2027, 10, 31, 20, 0, 0));
        Assert.Equal("halloween", early.Season);
        Assert.True(early.Share < late.Share && late.Share < night.Share);
        Assert.Null(StationRules.SeasonAt(new DateTime(2027, 11, 5, 12, 0, 0)).Season);
        Assert.Equal("christmas", StationRules.SeasonAt(new DateTime(2027, 12, 20, 12, 0, 0)).Season);
        Assert.Null(StationRules.SeasonAt(new DateTime(2027, 12, 28, 12, 0, 0)).Season);
        Assert.Equal(new DateOnly(2027, 11, 25), StationRules.Thanksgiving(2027));
        Assert.Equal("thanksgiving", StationRules.SeasonAt(new DateTime(2027, 11, 25, 12, 0, 0)).Season);
        Assert.Equal("christmas", StationRules.SeasonAt(new DateTime(2027, 11, 26, 12, 0, 0)).Season);
    }

    [Fact]
    public void PlansBackToBackWithoutGapsAndNeverRewritesThePast()
    {
        var titles = new List<StationTitle>();
        for (var i = 0; i < 40; i++)
        {
            titles.Add(Movie($"Film {i}", ["Comedy"], 5 + (i % 5)));
        }

        titles.AddRange(Show("Sitcom", 30, ["Comedy"]));
        var channel = new StationChannel { Name = "Laughs", Number = 900 };
        var schedule = new StationSchedule();
        var settings = new PlannerSettings(Seasonal: false);
        StationPlanner.Extend(channel, titles, schedule, Now, Now.AddDays(1), settings, TimeZoneInfo.Utc);
        Assert.True(schedule.PlannedUntil >= Now.AddDays(1));
        for (var i = 1; i < schedule.Slots.Count; i++)
        {
            Assert.Equal(schedule.Slots[i - 1].End, schedule.Slots[i].Start);
        }

        var firstDay = schedule.Slots.ToList();
        StationPlanner.Extend(channel, titles, schedule, Now.AddHours(6), Now.AddDays(2), settings, TimeZoneInfo.Utc);
        Assert.Equal(firstDay, schedule.Slots.Take(firstDay.Count).ToList());
    }

    [Fact]
    public void FilmsDontRepeatInsideTheWindowAndShowsPlayInOrder()
    {
        var titles = Enumerable.Range(0, 60).Select(i => Movie($"Film {i}", ["Drama"], 6)).ToList();
        var show = Show("Serial", 12, ["Drama"], minutes: 45);
        titles.AddRange(show);
        var channel = new StationChannel { Name = "Drama" };
        var schedule = new StationSchedule();
        StationPlanner.Extend(channel, titles, schedule, Now, Now.AddDays(3), new PlannerSettings(RepeatDays: 14, Seasonal: false), TimeZoneInfo.Utc);
        var films = schedule.Slots.Where(s => !show.Any(e => e.Id == s.ItemId)).Select(s => s.ItemId).ToList();
        Assert.Equal(films.Count, films.Distinct().Count());
        var episodes = schedule.Slots.Select(s => show.FindIndex(e => e.Id == s.ItemId)).Where(i => i >= 0).ToList();
        for (var i = 1; i < episodes.Count; i++)
        {
            Assert.Equal((episodes[i - 1] + 1) % show.Count, episodes[i]);
        }
    }

    [Fact]
    public void PrimeTimeGetsTheBest()
    {
        var titles = Enumerable.Range(0, 80).Select(i => Movie($"Film {i}", ["Drama"], i < 20 ? 9 : 4)).ToList();
        var channel = new StationChannel { Name = "Films", Template = StationTemplate.Movies };
        var schedule = new StationSchedule();
        StationPlanner.Extend(channel, titles, schedule, Now, Now.AddDays(3), new PlannerSettings(0.25, 14, false), TimeZoneInfo.Utc);
        var prime = schedule.Slots.Where(s => s.Start.Hour is >= 20 and < 23).ToList();
        Assert.NotEmpty(prime);
        var best = titles.Where(t => t.Rating == 9).Select(t => t.Id).ToHashSet();
        Assert.All(prime, s => Assert.Contains(s.ItemId, best));
    }

    [Fact]
    public void AKidsStationNeverGetsHorrorEvenAtHalloween()
    {
        var titles = Enumerable.Range(0, 30).Select(i => Movie($"Cartoon {i}", ["Animation"], 6, "G")).ToList();
        titles.AddRange(Enumerable.Range(0, 30).Select(i => Movie($"Slasher {i}", ["Horror"], 8, "R")));
        var kids = new StationChannel { Name = "Kids Club", MaxRating = "PG" };
        var schedule = new StationSchedule();
        var halloween = new DateTime(2027, 10, 31, 12, 0, 0, DateTimeKind.Utc);
        StationPlanner.Extend(kids, titles, schedule, halloween, halloween.AddDays(1), new PlannerSettings(), TimeZoneInfo.Utc);
        Assert.NotEmpty(schedule.Slots);
        Assert.All(schedule.Slots, s => Assert.StartsWith("Cartoon", s.Title, StringComparison.Ordinal));
    }

    [Fact]
    public void ChristmasWeekLeansSeasonalButNotOnly()
    {
        var titles = Enumerable.Range(0, 60).Select(i => Movie($"Film {i}", ["Action"], 6, "R")).ToList();
        titles.Add(Movie("Die Hard", ["Action"], 8.2f, "R", 1988, tmdb: "562"));
        titles.Add(Movie("Die Hard 2", ["Action"], 7.1f, "R", 1990, tmdb: "1573"));
        titles.AddRange(Enumerable.Range(0, 10).Select(i => Movie($"Christmas Caper {i}", ["Action"], 6, "R")));
        var channel = new StationChannel { Name = "Adrenaline", Kind = StationKind.Movies };
        var schedule = new StationSchedule();
        var week = new DateTime(2027, 12, 20, 0, 0, 0, DateTimeKind.Utc);
        StationPlanner.Extend(channel, titles, schedule, week, week.AddDays(4), new PlannerSettings(), TimeZoneInfo.Utc);
        var seasonal = schedule.Slots.Count(s => s.Seasonal == "christmas");
        Assert.InRange(seasonal, 1, schedule.Slots.Count - 1);
    }

    [Fact]
    public void StartersOnlyWhereTheLibraryCanFillThemAndCarryTheServerName()
    {
        var titles = Enumerable.Range(0, 40).Select(i => Movie($"Comedy {i}", ["Comedy"], 6)).ToList();
        titles.AddRange(Enumerable.Range(0, 3).Select(i => Movie($"Western {i}", ["Western"], 6)));
        var proposals = StationStarters.Propose(titles, 40, 900, Now, server: "THOR");
        Assert.Contains(proposals, p => p.Name == "THOR Laughs");
        Assert.Contains(proposals, p => p.Name == "THOR Haven't Seen It" && p.Number == 900);
        Assert.DoesNotContain(proposals, p => p.Genres.Contains("Western"));
        Assert.Equal(proposals.Count, proposals.Select(p => p.Number).Distinct().Count());
    }

    private static List<StationTitle> Potter() => new[]
    {
        ("Harry Potter and the Philosopher's Stone", 2001), ("Harry Potter and the Chamber of Secrets", 2002),
        ("Harry Potter and the Prisoner of Azkaban", 2004), ("Harry Potter and the Goblet of Fire", 2005),
        ("Harry Potter and the Order of the Phoenix", 2007), ("Harry Potter and the Half-Blood Prince", 2009),
        ("Harry Potter and the Deathly Hallows: Part 1", 2010), ("Harry Potter and the Deathly Hallows: Part 2", 2011)
    }.Select(f => Movie(f.Item1, ["Adventure", "Fantasy", "Family"], 7.5f, "PG-13", f.Item2, minutes: 150)).ToList();

    [Fact]
    public void HarryPotterStationPlaysTheFilmsInOrderEveryNovemberAndDecember()
    {
        var potter = Potter();
        var titles = potter.Concat(Enumerable.Range(0, 40).Select(i => Movie($"Film {i}", ["Drama"], 6))).ToList();
        var tradition = StationRules.Traditions.Single(t => t.Key == "harry-potter");
        Assert.True(StationRules.InTradition(tradition, new DateTime(2027, 11, 1, 9, 0, 0)));
        Assert.True(StationRules.InTradition(tradition, new DateTime(2027, 12, 31, 23, 0, 0)));
        Assert.False(StationRules.InTradition(tradition, new DateTime(2027, 10, 31, 23, 0, 0)));
        Assert.False(StationRules.InTradition(tradition, new DateTime(2028, 1, 1, 0, 0, 0)));

        var station = new StationChannel { Name = "Thor Harry Potter", Template = StationTemplate.Marathon, Tradition = "harry-potter" };
        var schedule = new StationSchedule();
        var nov = new DateTime(2027, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        StationPlanner.Extend(station, titles, schedule, nov, nov.AddDays(2), new PlannerSettings(), TimeZoneInfo.Utc);
        var order = potter.OrderBy(p => p.Year).Select(p => p.Id).ToList();
        Assert.All(schedule.Slots, s => Assert.Contains(s.ItemId, order));
        for (var i = 0; i < schedule.Slots.Count; i++)
        {
            Assert.Equal(order[i % order.Count], schedule.Slots[i].ItemId);
        }
    }

    [Fact]
    public void HarryPotterSlipsIntoStationsItFitsInTheEveningButNeverHorror()
    {
        var titles = Potter();
        titles.AddRange(Enumerable.Range(0, 60).Select(i => Movie($"Quest {i}", ["Adventure", "Fantasy"], 8, "PG"))); // rated above Harry Potter, so it only arrives by slipping in
        titles.AddRange(Enumerable.Range(0, 60).Select(i => Movie($"Slasher {i}", ["Horror"], 6, "R")));
        var nov = new DateTime(2027, 11, 10, 0, 0, 0, DateTimeKind.Utc);

        var fantasy = new StationChannel { Name = "Realms", Kind = StationKind.Movies, Template = StationTemplate.Movies, Genres = ["Fantasy"] };
        var f = new StationSchedule();
        StationPlanner.Extend(fantasy, titles, f, nov, nov.AddDays(14), new PlannerSettings(Seasonal: false), TimeZoneInfo.Utc);
        var slipped = f.Slots.Where(s => s.Seasonal == "harry-potter").ToList();
        Assert.NotEmpty(slipped);
        Assert.All(slipped, s => Assert.InRange(s.Start.Hour, 17, 22));
        // and only as evening slip-ins: never at random in the day or late at night
        Assert.All(f.Slots.Where(s => s.Title.StartsWith("Harry Potter", StringComparison.Ordinal)), s => Assert.Equal("harry-potter", s.Seasonal));

        var horror = new StationChannel { Name = "Fright Night", Kind = StationKind.Movies, Template = StationTemplate.Movies, Genres = ["Horror"] };
        var h = new StationSchedule();
        StationPlanner.Extend(horror, titles, h, nov, nov.AddDays(14), new PlannerSettings(Seasonal: false), TimeZoneInfo.Utc);
        Assert.DoesNotContain(h.Slots, s => s.Title.StartsWith("Harry Potter", StringComparison.Ordinal));

        var march = new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var m = new StationSchedule();
        StationPlanner.Extend(fantasy, titles, m, march, march.AddDays(14), new PlannerSettings(Seasonal: false), TimeZoneInfo.Utc);
        Assert.DoesNotContain(m.Slots, s => s.Seasonal == "harry-potter");
    }

    [Fact]
    public void FilmStationsKeepFamilyMornings()
    {
        var titles = Enumerable.Range(0, 40).Select(i => Movie($"Family {i}", ["Comedy"], 6, "PG")).ToList();
        titles.AddRange(Enumerable.Range(0, 40).Select(i => Movie($"Adult {i}", ["Comedy"], 6, "R")));
        var channel = new StationChannel { Name = "Laughs", Kind = StationKind.Movies, Template = StationTemplate.Movies };
        var schedule = new StationSchedule();
        StationPlanner.Extend(channel, titles, schedule, Now, Now.AddDays(3), new PlannerSettings(Seasonal: false), TimeZoneInfo.Utc);
        Assert.All(schedule.Slots.Where(s => s.Start.Hour is >= 6 and < 12), s => Assert.StartsWith("Family", s.Title, StringComparison.Ordinal));
    }

    [Fact]
    public void NearDuplicateSuggestionsAreDropped()
    {
        var titles = new List<StationTitle>();
        for (var i = 0; i < 40; i++)
        {
            var series = Guid.NewGuid();
            titles.AddRange(Enumerable.Range(1, 20).Select(e => new StationTitle(Guid.NewGuid(), $"E{e}", true, series, $"Show {i}", 1, e, 22, [i % 2 == 0 ? "Comedy" : "Drama"], 7, null, "TV-PG", 2005, ["FOX", "FOX (US)"], [], null, Now.AddDays(-5), null)));
        }

        var proposals = StationStarters.Propose(titles, 40, 900, Now);
        Assert.Single(proposals, p => p.Studios.Count > 0);
    }

    [Fact]
    public void NoStationForANetworkTheLiveLineUpCarries()
    {
        var titles = new List<StationTitle>();
        foreach (var network in new[] { "FOX (US)", "Cartoon Network", "Obscure Films TV" })
        {
            for (var i = 0; i < 15; i++)
            {
                var series = Guid.NewGuid();
                titles.AddRange(Enumerable.Range(1, 10).Select(e => new StationTitle(Guid.NewGuid(), $"E{e}", true, series, $"{network} {i}", 1, e, 22, [i % 2 == 0 ? "Drama" : "Comedy"], 7, null, "TV-PG", 2005, [network], [], null, Now.AddDays(-400), null)));
            }
        }

        var proposals = StationStarters.Propose(titles, 40, 900, Now, live: ["FOX 7 (KTBC)", "Cartoon Network", "CNN"], most: 30);
        Assert.DoesNotContain(proposals, p => p.Studios.Contains("FOX (US)") || p.Studios.Contains("Cartoon Network"));
        Assert.Contains(proposals, p => p.Studios.Contains("Obscure Films TV"));
    }

    [Theory]
    [InlineData("FOX", true)]
    [InlineData("FOX (US)", true)]
    [InlineData("Cartoon Network", true)]
    [InlineData("20th Television", false)]
    [InlineData("HBO", true)]
    [InlineData("Foxtel", false)]
    public void LiveLineUpMatching(string network, bool carried) =>
        Assert.Equal(carried, StationRules.OnLive(network, ["FOX 7 (KTBC)", "Cartoon Network", "HBO Comedy (West)", "AMC"]));

    [Fact]
    public void AFreeNumberBlockClearOfTheLiveLineUp()
    {
        int[] used = [2, 4, 5, 100, 101, 205, 250, 399, 700];
        Assert.Equal(500, StationRules.FreeBlock(used)); // 400 has 399 just below it
        Assert.True(StationRules.Clear(used, 600));
        Assert.False(StationRules.Clear(used, 700));
        Assert.True(StationRules.Clear([2, 4, 5], 900));
        Assert.False(StationRules.Clear([899], 900)); // the built-in station sits just below
        Assert.Equal(5, StationRules.Whole("5.1"));
        Assert.Null(StationRules.Whole("abc"));
    }

    [Fact]
    public void SuggestionsSkipTakenNumbersAndStopAtTen()
    {
        var titles = new List<StationTitle>();
        foreach (var genre in new[] { "Comedy", "Drama", "Action", "Thriller", "Crime", "Horror", "Romance", "Western", "Mystery", "War", "Music", "History" })
        {
            titles.AddRange(Enumerable.Range(0, 30).Select(i => Movie($"{genre} {i}", [genre], 6, year: 1950 + (i * 2))));
        }

        var proposals = StationStarters.Propose(titles, 40, 900, Now, taken: [901, 902]);
        Assert.True(proposals.Count(p => p.Season is null) <= 10);
        Assert.DoesNotContain(proposals, p => p.Number is 901 or 902);
        Assert.Equal(proposals.Count, proposals.Select(p => p.Number).Distinct().Count());
    }

    [Fact]
    public void TvAndFilmSpellingsOfAGenreAreOneStation()
    {
        var titles = Enumerable.Range(0, 20).Select(i => Movie($"Film {i}", ["Science Fiction"], 6)).ToList();
        titles.AddRange(Show("Space Show", 60, ["Sci-Fi & Fantasy"], minutes: 44));
        var proposals = StationStarters.Propose(titles, 40, 900, Now, most: 30);
        var scifi = Assert.Single(proposals, p => p.Genres.Contains("Science Fiction"));
        Assert.Contains("Sci-Fi & Fantasy", scifi.Genres);
        Assert.True(scifi.AnyGenre);
    }

    [Fact]
    public void HavenTSeenItLeavesOutAnythingPlayed()
    {
        var channel = new StationChannel { Kind = StationKind.Both, UnplayedOnly = true };
        Assert.True(StationRules.Fits(channel, Movie("New", ["Drama"]), Now));
        Assert.False(StationRules.Fits(channel, Movie("Seen", ["Drama"]) with { Played = true }, Now));
    }

    [Fact]
    public void FranchiseNightPlaysEachCollectionInOrderThenTheNext()
    {
        var titles = new List<StationTitle>();
        foreach (var franchise in new[] { "Bond", "Alien", "Rocky" })
        {
            titles.AddRange(Enumerable.Range(0, 4).Select(i => Movie($"{franchise} {i}", ["Action"], 7, year: 1980 + (i * 3)) with { Collections = [$"{franchise} Collection"] }));
        }

        titles.Add(Movie("Alone", ["Action"], 9));
        var channel = new StationChannel { Kind = StationKind.Movies, Template = StationTemplate.Marathon, RotateBy = "collection" };
        var schedule = new StationSchedule();
        StationPlanner.Extend(channel, titles, schedule, Now, Now.AddHours(100), new PlannerSettings(), TimeZoneInfo.Utc);
        var first12 = schedule.Slots.Take(12).ToList();
        Assert.DoesNotContain(first12, s => s.Title == "Alone");
        // each collection's four films together, in year order, with the collection named
        for (var block = 0; block < 3; block++)
        {
            var films = first12.Skip(block * 4).Take(4).ToList();
            var franchise = films[0].Title.Split(' ')[0];
            Assert.All(films, f => Assert.StartsWith(franchise, f.Title));
            Assert.Equal(films.Select(f => f.Title).OrderBy(t => t), films.Select(f => f.Title));
            Assert.All(films, f => Assert.StartsWith($"{franchise} Collection · ", f.Subtitle));
        }
    }

    [Fact]
    public void BingeDayIsOneShowAllDayAndADifferentShowTomorrow()
    {
        var titles = new List<StationTitle>();
        for (var i = 0; i < 4; i++)
        {
            titles.AddRange(Show($"Show {i}", 40, ["Comedy"], minutes: 30));
        }

        var channel = new StationChannel { Kind = StationKind.Episodes, Template = StationTemplate.Binge };
        var schedule = new StationSchedule();
        var midnight = new DateTime(2027, 3, 10, 0, 0, 0, DateTimeKind.Utc);
        StationPlanner.Extend(channel, titles, schedule, midnight, midnight.AddDays(2), new PlannerSettings(), TimeZoneInfo.Utc);
        var today = schedule.Slots.Where(s => s.Start.Date == midnight.Date).ToList();
        var tomorrow = schedule.Slots.Where(s => s.Start.Date == midnight.Date.AddDays(1)).ToList();
        Assert.Single(today.Select(s => s.Title).Distinct());
        Assert.Single(tomorrow.Select(s => s.Title).Distinct());
        Assert.NotEqual(today[0].Title, tomorrow[0].Title);
        Assert.StartsWith("S1 E1 ·", today[0].Subtitle);
        Assert.StartsWith("S1 E2 ·", today[1].Subtitle);
    }

    [Fact]
    public void TheBestOfKeepsOnlyTheTopTenth()
    {
        var titles = Enumerable.Range(0, 100).Select(i => Movie($"Film {i}", ["Drama"], i / 10f)).ToList();
        var pool = StationPlanner.Pool(new StationChannel { Kind = StationKind.Both, TopPercent = 10 }, titles, Now);
        Assert.Equal(10, pool.Count);
        Assert.All(pool, u => Assert.True(u.Items[0].Rating >= 9));
    }
}
