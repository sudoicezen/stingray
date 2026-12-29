using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// Groups guide airings into shows: "everything this network airs in the coming days" (the Networks page) and
/// "every show of this genre or with these words" (Wishlists). Pure: no Jellyfin types, so it can be tested.
/// </summary>
public static class ShowCatalog
{
    /// <summary>Genres that describe the listing, not the show; never offered as a filter.</summary>
    private static readonly HashSet<string> NotGenres = new(StringComparer.OrdinalIgnoreCase)
    {
        "Episode", "Series", "Movie", "Feature Film", "Special", "Sports event", "Sports non-event", "Show", PlaceholderGenre
    };

    /// <summary>The genre Stingray Events gives its "Coming up" listings: not shows.</summary>
    public const string PlaceholderGenre = "Event placeholder";

    /// <summary>The longest word of a search, for narrowing the guide query by name (the full match is checked after).</summary>
    /// <param name="words">Search.</param>
    /// <returns>A word, or empty.</returns>
    public static string LongestWord(string? words) =>
        Fold(words).Split(' ', StringSplitOptions.RemoveEmptyEntries).OrderByDescending(w => w.Length).FirstOrDefault() ?? string.Empty;

    /// <summary>Whether an airing is a placeholder, not a programme.</summary>
    /// <param name="a">Airing.</param>
    /// <returns>True for a placeholder.</returns>
    public static bool IsPlaceholder(Airing a) => a.Genres.Any(g => string.Equals(g, PlaceholderGenre, StringComparison.OrdinalIgnoreCase));

    /// <summary>One airing of a programme.</summary>
    /// <param name="ProgramId">Jellyfin programme id.</param>
    /// <param name="ChannelId">Jellyfin channel id.</param>
    /// <param name="ChannelName">Channel name.</param>
    /// <param name="ChannelNumber">Channel number.</param>
    /// <param name="Name">Show or film name.</param>
    /// <param name="Episode">Episode title, if any.</param>
    /// <param name="Start">Start (UTC).</param>
    /// <param name="End">End (UTC).</param>
    /// <param name="Genres">Genres from the guide.</param>
    /// <param name="SeriesKey">The guide's series id, if any.</param>
    /// <param name="IsMovie">A film.</param>
    /// <param name="IsNew">First run (new or premiere, not a repeat).</param>
    /// <param name="Overview">Description.</param>
    /// <param name="HasImage">The programme has artwork.</param>
    public sealed record Airing(
        string ProgramId,
        string ChannelId,
        string ChannelName,
        string ChannelNumber,
        string Name,
        string Episode,
        DateTime Start,
        DateTime End,
        IReadOnlyList<string> Genres,
        string SeriesKey,
        bool IsMovie,
        bool IsNew,
        string Overview,
        bool HasImage);

    /// <summary>A show's next airing.</summary>
    /// <param name="ProgramId">Programme id.</param>
    /// <param name="ChannelId">Channel id.</param>
    /// <param name="ChannelName">Channel name.</param>
    /// <param name="ChannelNumber">Channel number.</param>
    /// <param name="Start">Start (UTC).</param>
    /// <param name="End">End (UTC).</param>
    /// <param name="Episode">Episode title.</param>
    /// <param name="IsNew">First run.</param>
    public sealed record NextAiring(string ProgramId, string ChannelId, string ChannelName, string ChannelNumber,
        DateTime Start, DateTime End, string Episode, bool IsNew);

    /// <summary>A show (or film) with its coming airings summarised.</summary>
    /// <param name="Key">Stable key (the guide's series id, else the folded name).</param>
    /// <param name="Name">Name.</param>
    /// <param name="IsMovie">A film.</param>
    /// <param name="Genres">Genres (listing words left out).</param>
    /// <param name="Overview">Description (the first that isn't empty).</param>
    /// <param name="ImageProgramId">A programme of this show that has artwork, if any.</param>
    /// <param name="Airings">How many airings in the window.</param>
    /// <param name="NewAirings">How many of them are first runs.</param>
    /// <param name="Next">The next airing (on air now counts).</param>
    /// <param name="Channels">The channels it airs on, by name.</param>
    public sealed record Show(string Key, string Name, bool IsMovie, IReadOnlyList<string> Genres, string Overview,
        string ImageProgramId, int Airings, int NewAirings, NextAiring Next, IReadOnlyList<string> Channels);

    /// <summary>A genre and how many shows have it.</summary>
    /// <param name="Name">Genre.</param>
    /// <param name="Count">Shows.</param>
    public sealed record GenreCount(string Name, int Count);

    /// <summary>Lower-case, accents dropped, punctuation folded to single spaces.</summary>
    /// <param name="s">Text.</param>
    /// <returns>Folded text.</returns>
    public static string Fold(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        foreach (var ch in s.Replace("&", " and ", StringComparison.Ordinal).Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        }

        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>The key airings of one show share: the guide's series id, else the folded name.</summary>
    /// <param name="a">Airing.</param>
    /// <returns>Key.</returns>
    public static string KeyOf(Airing a) =>
        a.IsMovie ? "movie:" + Fold(a.Name) : !string.IsNullOrWhiteSpace(a.SeriesKey) ? "series:" + a.SeriesKey : "name:" + Fold(a.Name);

    /// <summary>Whether a genre is a real genre (not "Episode", "Series"...).</summary>
    /// <param name="genre">Genre.</param>
    /// <returns>True for a real genre.</returns>
    public static bool IsRealGenre(string genre) => !string.IsNullOrWhiteSpace(genre) && !NotGenres.Contains(genre);

    /// <summary>Whether an airing matches every word of a search (in its name or episode title).</summary>
    /// <param name="a">Airing.</param>
    /// <param name="words">Search words.</param>
    /// <returns>True on a match; true for an empty search.</returns>
    public static bool MatchesWords(Airing a, string? words)
    {
        var w = Fold(words).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (w.Length == 0)
        {
            return true;
        }

        var hay = " " + Fold(a.Name) + " " + Fold(a.Episode) + " ";
        return w.All(x => hay.Contains(" " + x, StringComparison.Ordinal));
    }

    /// <summary>Whether an airing has a genre (case and accents ignored).</summary>
    /// <param name="a">Airing.</param>
    /// <param name="genre">Genre; empty matches everything.</param>
    /// <returns>True on a match.</returns>
    public static bool HasGenre(Airing a, string? genre) =>
        string.IsNullOrWhiteSpace(genre) || a.Genres.Any(g => Fold(g) == Fold(genre));

    /// <summary>Groups airings into shows, ordered by next airing. Airings that have ended are ignored.</summary>
    /// <param name="airings">Airings.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="kind">"series", "movies" or anything else for both.</param>
    /// <returns>Shows.</returns>
    public static List<Show> Group(IEnumerable<Airing> airings, DateTime now, string? kind = null)
    {
        var live = airings.Where(a => a.End > now && !IsPlaceholder(a));
        if (string.Equals(kind, "series", StringComparison.OrdinalIgnoreCase))
        {
            live = live.Where(a => !a.IsMovie);
        }
        else if (string.Equals(kind, "movies", StringComparison.OrdinalIgnoreCase))
        {
            live = live.Where(a => a.IsMovie);
        }

        return live.GroupBy(KeyOf)
            .Select(g =>
            {
                var list = g.OrderBy(a => a.Start).ToList();
                var first = list[0];
                var genres = list.SelectMany(a => a.Genres).Where(IsRealGenre)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var overview = list.Select(a => a.Overview).FirstOrDefault(o => !string.IsNullOrWhiteSpace(o)) ?? string.Empty;
                var image = list.FirstOrDefault(a => a.HasImage)?.ProgramId ?? string.Empty;
                var channels = list.Select(a => a.ChannelName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return new Show(g.Key, first.Name, first.IsMovie, genres, overview, image, list.Count, list.Count(a => a.IsNew),
                    new NextAiring(first.ProgramId, first.ChannelId, first.ChannelName, first.ChannelNumber, first.Start, first.End,
                        first.Episode, first.IsNew),
                    channels);
            })
            .OrderBy(s => s.Next.Start).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The genres of a set of shows, most shows first.</summary>
    /// <param name="shows">Shows.</param>
    /// <returns>Genres with counts.</returns>
    public static List<GenreCount> Genres(IEnumerable<Show> shows) =>
        shows.SelectMany(s => s.Genres.Select(g => g.Trim()))
            .GroupBy(g => g, StringComparer.OrdinalIgnoreCase)
            .Select(g => new GenreCount(g.First(), g.Count()))
            .OrderByDescending(g => g.Count).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
