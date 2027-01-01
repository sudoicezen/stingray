using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Jellyfin.Plugin.ImmichSync.Stations;

/// <summary>
/// Starter stations for a library: proposed only where the library can fill them for days without repeating. A small
/// library gets a few broad stations, a large one niche ones as well. Nothing is saved until the owner keeps them.
/// </summary>
public static class StationStarters
{
    /// <summary>Proposes stations.</summary>
    /// <param name="titles">Every film and episode.</param>
    /// <param name="minHours">The least content a station needs.</param>
    /// <param name="firstNumber">The first guide number.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="list">The station list (seasonal lists).</param>
    /// <param name="server">The server's name, put in front of every station's name ("THOR Fright Night").</param>
    /// <param name="live">The live channels' names: a network the line-up already carries gets no station of its own.</param>
    /// <param name="taken">Guide numbers already in use (live channels, saved stations): skipped.</param>
    /// <param name="most">The most stations proposed, seasonal ones aside.</param>
    /// <returns>The proposals, numbered from <paramref name="firstNumber"/>.</returns>
    public static List<StationChannel> Propose(IReadOnlyList<StationTitle> titles, double minHours, int firstNumber, DateTime now, StationList? list = null, string? server = null, IReadOnlyCollection<string>? live = null, IReadOnlyCollection<int>? taken = null, int most = 10)
    {
        var movies = titles.Where(t => !t.IsEpisode && t.Minutes >= 5).ToList();
        var episodes = titles.Where(t => t.IsEpisode && t.Minutes >= 5 && (t.Season ?? 1) > 0).ToList();
        var everything = movies.Concat(episodes).ToList();
        var proposals = new List<StationChannel>();

        // First, what only this library can do: no provider has these
        var unseen = everything.Where(t => !t.Played).ToList();
        if (Hours(unseen) >= minHours)
        {
            proposals.Add(new StationChannel { Name = "Haven't Seen It", Kind = StationKind.Both, UnplayedOnly = true, Note = Note("Films and shows nobody here has played yet", unseen) });
        }

        foreach (var days in new[] { 30, 60, 90 })
        {
            var fresh = everything.Where(t => t.Added >= now.AddDays(-days)).ToList();
            if (Hours(fresh) >= Math.Max(8, minHours / 4))
            {
                proposals.Add(new StationChannel { Name = "Just Added", Kind = StationKind.Both, NewlyAddedDays = days, Note = Note($"Everything added in the last {days} days", fresh) });
                break;
            }
        }

        if (Hours(everything) >= minHours * 2)
        {
            var rated = everything.Where(t => t.Rating is > 0 || t.Critic is > 0).ToList();
            if (Hours(rated) >= minHours)
            {
                proposals.Add(new StationChannel { Name = "The Best of {server}", Kind = StationKind.Both, TopPercent = 10, Note = "The top tenth of the library by rating" });
            }
        }

        var collections = Grouped(movies, t => t.Collections, 2);
        if (collections.Count >= 3)
        {
            proposals.Add(new StationChannel { Name = "Franchise Night", Kind = StationKind.Movies, Template = StationTemplate.Marathon, RotateBy = "collection", Note = $"{collections.Count} film series, one after another, each in order" });
        }

        var shows = episodes.GroupBy(t => t.SeriesId).Where(g => g.Sum(t => t.Minutes) >= 8 * 60).Count();
        if (shows >= 3)
        {
            proposals.Add(new StationChannel { Name = "Binge Day", Kind = StationKind.Episodes, Template = StationTemplate.Binge, Note = $"One show back to back all day, a different one each day ({shows} shows)" });
        }

        var people = Grouped(movies, t => t.People, 4);
        if (people.Count >= 3)
        {
            proposals.Add(new StationChannel { Name = "Spotlight", Kind = StationKind.Movies, Template = StationTemplate.Marathon, RotateBy = "person", Note = $"One director's or actor's films after another ({people.Count} people)" });
        }

        // Family: all-ages to parental-guidance titles with a family, kids or animation genre
        string[] familyGenres = ["Family", "Kids", "Children", "Animation"];
        var family = everything.Where(t => StationRules.Level(t.OfficialRating) <= 2 && t.Genres.Any(g => familyGenres.Contains(g, StringComparer.OrdinalIgnoreCase))).ToList();
        if (Hours(family) >= minHours)
        {
            proposals.Add(new StationChannel { Name = "Kids Club", Kind = StationKind.Both, Genres = [.. familyGenres], AnyGenre = true, MaxRating = "PG", Note = Note("Family-rated", family) });
        }

        // The big genres, films and episodes together: one station each, not one for films and one for TV
        // (TV's "Sci-Fi & Fantasy" and films' "Science Fiction" are one station)
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (genre, hours) in StationRules.Groups(everything, t => t.Genres.Select(Canon), minHours).Where(g => !familyGenres.Contains(g.Name, StringComparer.OrdinalIgnoreCase)).Take(6))
        {
            var name = GenreName(genre);
            if (named.Add(name))
            {
                var variants = Variants(genre);
                proposals.Add(new StationChannel { Name = name, Kind = StationKind.Both, Genres = variants, AnyGenre = variants.Count > 1, Note = $"{Math.Round(hours)} hours of {genre.ToLowerInvariant()}" });
            }
        }

        foreach (var (decade, hours) in StationRules.Groups(movies, t => t.Year is { } y ? [(y - (y % 10)).ToString(CultureInfo.InvariantCulture)] : [], minHours).Take(3))
        {
            var start = int.Parse(decade, CultureInfo.InvariantCulture);
            proposals.Add(new StationChannel { Name = $"Rewind '{decade.Substring(2)}s", Kind = StationKind.Movies, Template = StationTemplate.Movies, Decades = [start], Note = $"{Math.Round(hours)} hours of films from the {decade}s" });
        }

        // A network the live line-up already carries (FOX, Cartoon Network) gets no station: the real one is there
        foreach (var (network, hours) in StationRules.Groups(episodes, t => t.Studios, minHours).Where(g => live is null || !StationRules.OnLive(g.Name, live)).Take(3))
        {
            proposals.Add(new StationChannel { Name = $"{network} Vault", Kind = StationKind.Episodes, Studios = [network], Note = $"{Math.Round(hours)} hours of shows from {network}" });
        }

        // A thin library: broad stations so there is something to watch
        if (proposals.Count < 3)
        {
            if (Hours(movies) >= minHours / 2)
            {
                proposals.Add(new StationChannel { Name = "Movie Night", Kind = StationKind.Movies, Template = StationTemplate.Movies, Note = Note("Every film", movies) });
            }

            if (Hours(episodes) >= minHours / 2)
            {
                proposals.Add(new StationChannel { Name = "Reruns", Kind = StationKind.Episodes, Note = Note("Every episode", episodes) });
            }
        }

        // A suggestion that mostly repeats an earlier one (FOX and FOX (US), a family station inside Kids Club) is
        // dropped. The library-only stations above are broad by design, so they neither drop others nor are dropped.
        var kept = new List<(StationChannel Channel, HashSet<Guid> Ids)>();
        foreach (var p in proposals)
        {
            if (Special(p))
            {
                kept.Add((p, []));
                continue;
            }

            var pool = titles.Where(t => StationRules.Fits(p, t, now)).ToList();
            var hours = Hours(pool);
            var repeats = kept.Any(k => !Special(k.Channel) && hours > 0
                && pool.Where(t => k.Ids.Contains(t.Id)).Sum(t => t.Minutes) / 60.0 >= hours * 0.7);
            if (!repeats)
            {
                kept.Add((p, pool.Select(t => t.Id).ToHashSet()));
            }
        }

        proposals = kept.Select(k => k.Channel).Take(Math.Max(1, most)).ToList();

        // Seasonal stations: on only in their season, with a lower bar (a season is weeks, not forever). Out of season
        // they are hidden, so they don't count towards the limit.
        var names = new Dictionary<string, string> { ["halloween"] = "Frightmare", ["thanksgiving"] = "Harvest", ["christmas"] = "Yuletide", ["valentines"] = "Sweethearts" };
        var seasonWords = new Dictionary<string, string> { ["halloween"] = "Halloween", ["thanksgiving"] = "Thanksgiving", ["christmas"] = "Christmas", ["valentines"] = "Valentine's" };
        foreach (var season in StationRules.Seasons)
        {
            var pool = titles.Where(t => StationRules.IsSeasonal(season, t, list?.SeasonalAdd.GetValueOrDefault(season), list?.SeasonalRemove.GetValueOrDefault(season))).ToList();
            if (Hours(pool) >= Math.Max(8, minHours / 4))
            {
                proposals.Add(new StationChannel { Name = names[season], Kind = StationKind.Both, Season = season, Note = Note($"{seasonWords[season]} titles, on only in season", pool) });
            }
        }

        // Numbers: from the first, skipping any a live channel or a saved station has
        var used = taken?.ToHashSet() ?? [];
        var number = firstNumber;
        var serverName = string.IsNullOrWhiteSpace(server) ? string.Empty : server.Trim();
        foreach (var p in proposals)
        {
            while (used.Contains(number))
            {
                number++;
            }

            p.Number = number++;
            p.Name = p.Name.Contains("{server}", StringComparison.Ordinal)
                ? p.Name.Replace("{server}", serverName.Length > 0 ? serverName : "the Library", StringComparison.Ordinal)
                : (serverName.Length > 0 ? serverName + " " + p.Name : p.Name);
        }

        return proposals;
    }

    // Genre names TV and films spell differently, under one name
    private static readonly Dictionary<string, string> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sci-Fi & Fantasy"] = "Science Fiction", ["Sci-Fi"] = "Science Fiction", ["Action & Adventure"] = "Action",
        ["War & Politics"] = "War", ["Kids"] = "Family", ["Children"] = "Family", ["Suspense"] = "Thriller"
    };

    private static string Canon(string genre) => Synonyms.TryGetValue(genre, out var canon) ? canon : genre;

    private static List<string> Variants(string canon) => [canon, .. Synonyms.Where(x => string.Equals(x.Value, canon, StringComparison.OrdinalIgnoreCase)).Select(x => x.Key)];

    // The library-only stations: broad on purpose (everything unplayed, the best, a rotation)
    private static bool Special(StationChannel p) => p.UnplayedOnly || p.TopPercent > 0 || p.NewlyAddedDays > 0 || p.RotateBy is not null || p.Template == StationTemplate.Binge;

    // Group names with at least this many films
    private static List<string> Grouped(List<StationTitle> movies, Func<StationTitle, IReadOnlyList<string>?> names, int min) =>
        movies.SelectMany(t => names(t) ?? [], (t, n) => n).GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() >= min).Select(g => g.Key).ToList();

    // A station name for a genre: a catchy one for the common genres, plain for the rest. Never a real network's name.
    private static readonly Dictionary<string, string> MovieNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Comedy"] = "Laughs", ["Action"] = "Adrenaline", ["Drama"] = "Drama House", ["Horror"] = "Fright Night",
        ["Science Fiction"] = "Sci-Fi Zone", ["Thriller"] = "Edge of Your Seat", ["Romance"] = "Date Night",
        ["Animation"] = "Toon Time", ["Family"] = "Family Room", ["Documentary"] = "Real Stories", ["Crime"] = "Case Files",
        ["Adventure"] = "Expedition", ["Fantasy"] = "Realms", ["Western"] = "Frontier", ["Mystery"] = "Whodunit",
        ["War"] = "Front Line", ["Music"] = "Encore", ["History"] = "Time Machine"
    };

    private static readonly Dictionary<string, string> TvNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Comedy"] = "Laugh Track", ["Drama"] = "Prime Drama", ["Animation"] = "Cartoon Corner", ["Crime"] = "Precinct",
        ["Reality"] = "Unscripted", ["Documentary"] = "Real Stories TV", ["Science Fiction"] = "Star Date",
        ["Sci-Fi & Fantasy"] = "Star Date", ["Action & Adventure"] = "Adrenaline TV", ["Mystery"] = "Whodunit TV",
        ["Kids"] = "Kids Club TV", ["Family"] = "Family Room TV", ["Western"] = "Frontier TV", ["Horror"] = "Fright Night TV"
    };

    private static string GenreName(string genre) => MovieNames.TryGetValue(genre, out var name) ? name
        : TvNames.TryGetValue(genre, out var tv) ? tv.Replace(" TV", string.Empty, StringComparison.Ordinal) : genre;

    private static double Hours(IEnumerable<StationTitle> titles) => titles.Sum(t => t.Minutes) / 60.0;

    private static string Note(string what, List<StationTitle> titles) => $"{what}: {Math.Round(Hours(titles))} hours";
}
