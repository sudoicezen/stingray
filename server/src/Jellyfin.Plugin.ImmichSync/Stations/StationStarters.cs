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
    /// <returns>The proposals, numbered from <paramref name="firstNumber"/>.</returns>
    public static List<StationChannel> Propose(IReadOnlyList<StationTitle> titles, double minHours, int firstNumber, DateTime now, StationList? list = null, string? server = null)
    {
        var movies = titles.Where(t => !t.IsEpisode && t.Minutes >= 5).ToList();
        var episodes = titles.Where(t => t.IsEpisode && t.Minutes >= 5 && (t.Season ?? 1) > 0).ToList();
        var proposals = new List<StationChannel>();

        // Family: all-ages to parental-guidance titles with a family, kids or animation genre
        string[] familyGenres = ["Family", "Kids", "Children", "Animation"];
        var family = titles.Where(t => StationRules.Level(t.OfficialRating) <= 2 && t.Genres.Any(g => familyGenres.Contains(g, StringComparer.OrdinalIgnoreCase))).ToList();
        if (Hours(family) >= minHours)
        {
            proposals.Add(new StationChannel { Name = "Kids Club", Kind = StationKind.Both, Genres = [.. familyGenres], AnyGenre = true, MaxRating = "PG", Note = Note("Family-rated", family) });
        }

        foreach (var (genre, hours) in StationRules.Groups(movies, t => t.Genres, minHours).Take(8))
        {
            proposals.Add(new StationChannel { Name = MovieName(genre), Kind = StationKind.Movies, Template = StationTemplate.Movies, Genres = [genre], Note = $"{Math.Round(hours)} hours of {genre.ToLowerInvariant()} films" });
        }

        foreach (var (genre, hours) in StationRules.Groups(episodes, t => t.Genres, minHours).Take(6))
        {
            proposals.Add(new StationChannel { Name = TvName(genre), Kind = StationKind.Episodes, Genres = [genre], Note = $"{Math.Round(hours)} hours of {genre.ToLowerInvariant()} episodes" });
        }

        foreach (var (decade, hours) in StationRules.Groups(movies, t => t.Year is { } y ? [(y - (y % 10)).ToString(CultureInfo.InvariantCulture)] : [], minHours).Take(5))
        {
            var start = int.Parse(decade, CultureInfo.InvariantCulture);
            proposals.Add(new StationChannel { Name = $"Rewind '{decade.Substring(2)}s", Kind = StationKind.Movies, Template = StationTemplate.Movies, Decades = [start], Note = $"{Math.Round(hours)} hours of films from the {decade}s" });
        }

        foreach (var (network, hours) in StationRules.Groups(episodes, t => t.Studios, minHours).Take(6))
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

        // Seasonal stations: on only in their season, with a lower bar (a season is weeks, not forever)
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

        // A suggestion that mostly repeats an earlier one (FOX and FOX (US), a family station inside Kids Club) is dropped
        var kept = new List<(StationChannel Channel, HashSet<Guid> Ids, double Hours)>();
        foreach (var p in proposals)
        {
            var pool = titles.Where(t => p.Season is { Length: > 0 } season
                ? StationRules.IsSeasonal(season, t, list?.SeasonalAdd.GetValueOrDefault(season), list?.SeasonalRemove.GetValueOrDefault(season))
                : StationRules.Fits(p, t, now)).ToList();
            var ids = pool.Select(t => t.Id).ToHashSet();
            var hours = Hours(pool);
            var repeats = p.Season is null && kept.Any(k => k.Channel.Season is null && hours > 0
                && pool.Where(t => k.Ids.Contains(t.Id)).Sum(t => t.Minutes) / 60.0 >= hours * 0.7);
            if (!repeats)
            {
                kept.Add((p, ids, hours));
            }
        }

        proposals = kept.Select(k => k.Channel).ToList();
        var number = firstNumber;
        var prefix = string.IsNullOrWhiteSpace(server) ? string.Empty : server.Trim() + " ";
        foreach (var p in proposals)
        {
            p.Number = number++;
            p.Name = prefix + p.Name;
        }

        return proposals;
    }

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

    private static string MovieName(string genre) => MovieNames.TryGetValue(genre, out var name) ? name : $"{genre} Movies";

    private static string TvName(string genre) => TvNames.TryGetValue(genre, out var name) ? name : $"{genre} TV";

    private static double Hours(IEnumerable<StationTitle> titles) => titles.Sum(t => t.Minutes) / 60.0;

    private static string Note(string what, List<StationTitle> titles) => $"{what}: {Math.Round(Hours(titles))} hours";
}
