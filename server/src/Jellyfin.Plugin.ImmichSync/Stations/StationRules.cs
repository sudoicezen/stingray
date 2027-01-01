using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Jellyfin.Plugin.ImmichSync.Stations;

/// <summary>The rules stations are built from: parental levels, matching, seasons and ranking. No Jellyfin here.</summary>
public static class StationRules
{
    /// <summary>
    /// Traditions built into Stations, not settings. Harry Potter: every November and December, on any server that
    /// has Harry Potter films or shows, it gets its own station playing them in order, and now and then in the evening
    /// it slips onto the other stations whose rules it fits (never a horror station). This stays as it is.
    /// </summary>
    public static readonly Tradition[] Traditions =
    [
        new("harry-potter", "Harry Potter", ["Harry Potter"], 11, 1, 12, 31, 0.15)
    ];

    /// <summary>The season keys, in calendar order.</summary>
    public static readonly string[] Seasons = ["valentines", "halloween", "thanksgiving", "christmas"];

    // Films whose information doesn't say they belong to a season, by their movie-database (TMDB) id. The same ids
    // on every server. Die Hard and Die Hard 2 are Christmas films.
    private static readonly Dictionary<string, string[]> KnownSeasonal = new(StringComparer.Ordinal)
    {
        ["christmas"] =
        [
            "562", "1573", "771", "772", "10719", "1585", "850", "927", "9479", "508", "5825", "5255", "11881",
            "9647", "9279", "508965", "1581", "10147", "941", "162"
        ],
        ["halloween"] = ["948", "10439", "4011", "620", "23202", "8839", "2907", "13187"],
        ["thanksgiving"] = ["2609"],
        ["valentines"] = []
    };

    private static readonly Dictionary<string, string[]> SeasonWords = new(StringComparer.Ordinal)
    {
        ["christmas"] = ["christmas", "xmas", "santa claus", "holiday season"],
        ["halloween"] = ["halloween", "trick or treat", "trick-or-treat"],
        ["thanksgiving"] = ["thanksgiving"],
        ["valentines"] = ["valentine"]
    };

    /// <summary>A parental rating as a level: 0 all ages, 1 older children, 2 parental guidance, 3 teens, 4 adults,
    /// 5 adults only. Unknown or unrated counts as 4, so it never reaches a station capped below adults.</summary>
    /// <param name="rating">A parental rating such as "PG-13" or "TV-14".</param>
    /// <returns>Its level.</returns>
    public static int Level(string? rating)
    {
        var r = (rating ?? string.Empty).Trim().ToUpperInvariant();
        var dash = r.IndexOf('-', StringComparison.Ordinal);
        // "US-PG-13" style prefixes
        if (dash == 2 && r.Length > 3 && char.IsLetter(r[0]) && char.IsLetter(r[1]) && !r.StartsWith("TV", StringComparison.Ordinal) && !r.StartsWith("PG", StringComparison.Ordinal) && !r.StartsWith("NC", StringComparison.Ordinal))
        {
            r = r[3..];
        }

        return r switch
        {
            "G" or "TV-Y" or "TV-G" or "E" or "U" => 0,
            "TV-Y7" or "TV-Y7-FV" => 1,
            "PG" or "TV-PG" or "APPROVED" or "PASSED" => 2,
            "PG-13" or "TV-14" or "12" or "12A" => 3,
            "R" or "TV-MA" or "15" or "16" => 4,
            "NC-17" or "X" or "18" or "18+" or "XXX" => 5,
            _ => 4
        };
    }

    /// <summary>Whether a title fits a station's rules (the season of a seasonal station aside).</summary>
    /// <param name="channel">The station.</param>
    /// <param name="title">The film or episode.</param>
    /// <param name="now">Now (UTC), for "newly added".</param>
    /// <returns>True when it fits.</returns>
    public static bool Fits(StationChannel channel, StationTitle title, DateTime now)
    {
        var kind = channel.Template == StationTemplate.Movies ? StationKind.Movies : channel.Kind;
        if ((kind == StationKind.Movies && title.IsEpisode) || (kind == StationKind.Episodes && !title.IsEpisode))
        {
            return false;
        }

        if (title.Minutes < 5)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(channel.MaxRating) && Level(title.OfficialRating) > Level(channel.MaxRating))
        {
            return false;
        }

        if (channel.Shows.Count > 0 && !(title.SeriesId is { } s && channel.Shows.Contains(s)))
        {
            return false;
        }

        if (channel.Genres.Count > 0)
        {
            var has = channel.Genres.Select(g => title.Genres.Any(t => string.Equals(t, g, StringComparison.OrdinalIgnoreCase)));
            if (channel.AnyGenre ? !has.Any(x => x) : !has.All(x => x))
            {
                return false;
            }
        }

        if (channel.Decades.Count > 0 && !(title.Year is { } y && channel.Decades.Contains(y - (y % 10))))
        {
            return false;
        }

        if (channel.Studios.Count > 0 && !channel.Studios.Any(s => title.Studios.Any(t => string.Equals(t, s, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        if (channel.Words.Count > 0 && !channel.Words.Any(w => Mentions(title, w)))
        {
            return false;
        }

        if (channel.UnplayedOnly && title.Played)
        {
            return false;
        }

        if (string.Equals(channel.RotateBy, "collection", StringComparison.OrdinalIgnoreCase) && title.Collections is not { Count: > 0 })
        {
            return false;
        }

        if (string.Equals(channel.RotateBy, "person", StringComparison.OrdinalIgnoreCase) && title.People is not { Count: > 0 })
        {
            return false;
        }

        return channel.NewlyAddedDays <= 0 || title.Added >= now.AddDays(-channel.NewlyAddedDays);
    }

    /// <summary>A channel name reduced for comparing: lower case, no bracketed parts, letters and digits only.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The plain form.</returns>
    public static string Plain(string? name)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(name ?? string.Empty, @"\([^)]*\)|\[[^\]]*\]", " ");
        text = System.Text.RegularExpressions.Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9]+", " ");
        return text.Trim();
    }

    /// <summary>Whether the live line-up already carries a network (FOX, Cartoon Network): a station named after it
    /// would only be a weaker copy of the real channel.</summary>
    /// <param name="network">The network or studio.</param>
    /// <param name="live">The live channels' names.</param>
    /// <returns>True when a live channel carries its name.</returns>
    public static bool OnLive(string network, IEnumerable<string> live)
    {
        var net = Plain(network);
        return net.Length > 0 && live.Select(Plain).Any(l => l.Length > 0 && (l == net || l.StartsWith(net + " ", StringComparison.Ordinal) || net.StartsWith(l + " ", StringComparison.Ordinal)));
    }

    /// <summary>A guide number's whole part ("5.1" is 5), or null.</summary>
    /// <param name="number">The live channel's number.</param>
    /// <returns>The number.</returns>
    public static int? Whole(string? number)
    {
        var digits = new string((number ?? string.Empty).Trim().TakeWhile(char.IsDigit).ToArray());
        return digits.Length is > 0 and < 9 ? int.Parse(digits, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>The first free block of a hundred guide numbers (100, 200, ...), with the number just below it free too
    /// (a built-in station sits there).</summary>
    /// <param name="used">Numbers the live channels use.</param>
    /// <param name="size">How many numbers the block needs.</param>
    /// <returns>The block's first number.</returns>
    public static int FreeBlock(IReadOnlyCollection<int> used, int size = 100)
    {
        for (var start = 100; start < 100000; start += 100)
        {
            if (Clear(used, start, size))
            {
                return start;
            }
        }

        return 100000;
    }

    /// <summary>Whether a block of guide numbers, and the one just below it, is free of live channels.</summary>
    /// <param name="used">Numbers the live channels use.</param>
    /// <param name="start">The block's first number.</param>
    /// <param name="size">The block's size.</param>
    /// <returns>True when it is.</returns>
    public static bool Clear(IReadOnlyCollection<int> used, int start, int size = 100) => !used.Any(n => n >= start - 1 && n < start + size);

    /// <summary>Whether a word appears in a title's tags, name, series name or summary.</summary>
    /// <param name="title">The title.</param>
    /// <param name="word">The word or phrase.</param>
    /// <returns>True when it does.</returns>
    public static bool Mentions(StationTitle title, string word)
    {
        if (string.IsNullOrWhiteSpace(word))
        {
            return false;
        }

        return title.Tags.Any(t => t.Contains(word, StringComparison.OrdinalIgnoreCase))
            || title.Name.Contains(word, StringComparison.OrdinalIgnoreCase)
            || (title.SeriesName?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false)
            || (title.Overview?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    /// <summary>Whether a title belongs to a season: the owner's list first, then the built-in list of known seasonal
    /// films, then the library's own information (Horror for Halloween, Romance for Valentine's, seasonal words).</summary>
    /// <param name="season">The season key.</param>
    /// <param name="title">The title.</param>
    /// <param name="added">Titles the owner added to this season.</param>
    /// <param name="removed">Titles the owner took out of this season.</param>
    /// <returns>True when it belongs.</returns>
    public static bool IsSeasonal(string season, StationTitle title, IReadOnlyCollection<Guid>? added = null, IReadOnlyCollection<Guid>? removed = null)
    {
        if (removed?.Contains(title.Id) == true || (title.SeriesId is { } rs && removed?.Contains(rs) == true))
        {
            return false;
        }

        if (added?.Contains(title.Id) == true || (title.SeriesId is { } a && added?.Contains(a) == true))
        {
            return true;
        }

        if (title.Tmdb is { Length: > 0 } tmdb && KnownSeasonal.TryGetValue(season, out var known) && known.Contains(tmdb))
        {
            return true;
        }

        if (season == "halloween" && title.Genres.Any(g => string.Equals(g, "Horror", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (season == "valentines" && !title.IsEpisode && title.Genres.Any(g => string.Equals(g, "Romance", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        // Words count in the name and tags; in a summary only for films (an episode summary mentioning Christmas
        // once doesn't make a whole series seasonal, but that one episode is)
        return SeasonWords.TryGetValue(season, out var words) && words.Any(w =>
            title.Tags.Any(t => t.Contains(w, StringComparison.OrdinalIgnoreCase))
            || title.Name.Contains(w, StringComparison.OrdinalIgnoreCase)
            || (title.Overview?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false));
    }

    /// <summary>Whether a title belongs to a tradition: its name, its series' name or its tags carry one of the
    /// tradition's words (not its summary, so a film that only mentions it doesn't count).</summary>
    /// <param name="tradition">The tradition.</param>
    /// <param name="title">The title.</param>
    /// <returns>True when it belongs.</returns>
    public static bool Belongs(Tradition tradition, StationTitle title) => tradition.Words.Any(w =>
        title.Name.Contains(w, StringComparison.OrdinalIgnoreCase)
        || (title.SeriesName?.Contains(w, StringComparison.OrdinalIgnoreCase) ?? false)
        || title.Tags.Any(t => t.Contains(w, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Whether a local date falls in a tradition's dates.</summary>
    /// <param name="tradition">The tradition.</param>
    /// <param name="local">The local date and time.</param>
    /// <returns>True when it does.</returns>
    public static bool InTradition(Tradition tradition, DateTime local)
    {
        var day = (local.Month * 100) + local.Day;
        var from = (tradition.FromMonth * 100) + tradition.FromDay;
        var to = (tradition.ToMonth * 100) + tradition.ToDay;
        return from <= to ? day >= from && day <= to : day >= from || day <= to;
    }

    /// <summary>The fourth Thursday of November.</summary>
    /// <param name="year">The year.</param>
    /// <returns>Thanksgiving Day.</returns>
    public static DateOnly Thanksgiving(int year)
    {
        var first = new DateOnly(year, 11, 1);
        var offset = ((int)DayOfWeek.Thursday - (int)first.DayOfWeek + 7) % 7;
        return first.AddDays(offset + 21);
    }

    /// <summary>The season in force at a local time, and the share of a station's programmes it takes then: a small
    /// share early on that builds towards the day, then stops. None: (null, 0).</summary>
    /// <param name="local">The local date and time.</param>
    /// <returns>The season key and its share (0 to 1).</returns>
    public static (string? Season, double Share) SeasonAt(DateTime local)
    {
        var day = DateOnly.FromDateTime(local);
        var evening = local.Hour >= 17;
        var thanks = Thanksgiving(day.Year);

        if (day.Month == 10)
        {
            if (day.Day == 31 && evening)
            {
                return ("halloween", 0.6);
            }

            return ("halloween", day.Day >= 24 ? 0.33 : 0.10 + ((0.33 - 0.10) * (day.Day - 1) / 23.0));
        }

        var christmasStart = thanks.AddDays(1);
        if (day >= christmasStart && day <= new DateOnly(day.Year, 12, 26))
        {
            if (day.Month == 12 && day.Day is 24 or 25)
            {
                return ("christmas", 0.5);
            }

            var peak = new DateOnly(day.Year, 12, 18);
            if (day >= peak)
            {
                return ("christmas", 0.33);
            }

            var span = peak.DayNumber - christmasStart.DayNumber;
            return ("christmas", 0.10 + ((0.33 - 0.10) * (day.DayNumber - christmasStart.DayNumber) / Math.Max(1, span)));
        }

        // The week of Thanksgiving: Monday to Sunday
        if (day >= thanks.AddDays(-3) && day <= thanks.AddDays(3))
        {
            return ("thanksgiving", day == thanks && evening ? 0.3 : 0.15);
        }

        if (day.Month == 2 && day.Day is >= 7 and <= 14)
        {
            return ("valentines", day.Day == 14 && evening ? 0.3 : 0.15);
        }

        return (null, 0);
    }

    /// <summary>Whether a local date is inside a season (a seasonal station is on then).</summary>
    /// <param name="season">The season key.</param>
    /// <param name="local">The local date and time.</param>
    /// <returns>True when it is.</returns>
    public static bool InSeason(string season, DateTime local) => SeasonAt(local).Season == season
        // A seasonal station runs the whole of its season, even the lighter days around it
        || (season == "christmas" && local.Month == 12 && local.Day <= 26);

    /// <summary>A title's standing: its community rating, else its critic rating, else how recently it was added, as a
    /// number where higher is better. Used only within a pool, so the scale doesn't matter.</summary>
    /// <param name="title">The title.</param>
    /// <param name="now">Now (UTC).</param>
    /// <returns>Its score.</returns>
    public static double Score(StationTitle title, DateTime now)
    {
        if (title.Rating is { } r && r > 0)
        {
            return 100 + r;
        }

        if (title.Critic is { } c && c > 0)
        {
            return 100 + (c / 10.0);
        }

        // No ratings: newer additions first, all below any rated title
        var days = Math.Max(0, (now - title.Added).TotalDays);
        return 50 - Math.Min(49, days / 30.0);
    }

    /// <summary>The genre, decade and network names worth a station, with their hours: only where there is at least
    /// <paramref name="minHours"/> of content.</summary>
    /// <param name="titles">The titles.</param>
    /// <param name="key">What to group by (a title can be in several groups).</param>
    /// <param name="minHours">The least content a group needs.</param>
    /// <returns>Group name and hours, most first.</returns>
    public static List<(string Name, double Hours)> Groups(IEnumerable<StationTitle> titles, Func<StationTitle, IEnumerable<string>> key, double minHours)
    {
        var hours = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in titles)
        {
            foreach (var k in key(t).Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                hours[k] = hours.GetValueOrDefault(k) + (t.Minutes / 60.0);
            }
        }

        return hours.Where(h => h.Value >= minHours).OrderByDescending(h => h.Value).Select(h => (h.Key, h.Value)).ToList();
    }
}

/// <summary>A built-in tradition: titles that come back at the same time every year.</summary>
/// <param name="Key">Its key.</param>
/// <param name="Name">Its name (its station is called this, after the server's name).</param>
/// <param name="Words">A title belongs when its name, series name or tags carry one of these.</param>
/// <param name="FromMonth">The month it starts.</param>
/// <param name="FromDay">The day it starts.</param>
/// <param name="ToMonth">The month it ends.</param>
/// <param name="ToDay">The day it ends (included).</param>
/// <param name="EveningShare">How often, in the evening, it slips onto the other stations it fits.</param>
public sealed record Tradition(string Key, string Name, string[] Words, int FromMonth, int FromDay, int ToMonth, int ToDay, double EveningShare);
