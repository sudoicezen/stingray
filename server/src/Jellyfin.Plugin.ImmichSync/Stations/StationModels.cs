using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.ImmichSync.Stations;

/// <summary>What a station plays.</summary>
public enum StationKind
{
    /// <summary>Films and episodes.</summary>
    Both,

    /// <summary>Films only.</summary>
    Movies,

    /// <summary>Episodes only.</summary>
    Episodes
}

/// <summary>How a station's day is laid out.</summary>
public enum StationTemplate
{
    /// <summary>Broadcast day parts: mornings, daytime, early evening, prime time, late night, overnight.</summary>
    Network,

    /// <summary>One show (or a few) in order, all day.</summary>
    Marathon,

    /// <summary>Films, the best in prime time.</summary>
    Movies,

    /// <summary>One show back to back all day, a different show each day.</summary>
    Binge
}

/// <summary>
/// A station: rules, never a list of titles, so it works on any library. Several genres mean every one of them
/// unless <see cref="AnyGenre"/>.
/// </summary>
public sealed class StationChannel
{
    /// <summary>Gets or sets the station's id.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Gets or sets the name shown in the guide.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the guide number.</summary>
    public int Number { get; set; }

    /// <summary>Gets or sets a value indicating whether the station is on.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets what it plays.</summary>
    public StationKind Kind { get; set; }

    /// <summary>Gets or sets how its day is laid out.</summary>
    public StationTemplate Template { get; set; }

    /// <summary>Gets or sets genres every title must have (any of them, with <see cref="AnyGenre"/>).</summary>
    public List<string> Genres { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether any one of <see cref="Genres"/> is enough.</summary>
    public bool AnyGenre { get; set; }

    /// <summary>Gets or sets series ids (a marathon station's shows).</summary>
    public List<Guid> Shows { get; set; } = [];

    /// <summary>Gets or sets decades by their first year (1980 for the 1980s).</summary>
    public List<int> Decades { get; set; } = [];

    /// <summary>Gets or sets the highest parental rating played ("PG", "TV-PG"); empty for no limit.</summary>
    public string? MaxRating { get; set; }

    /// <summary>Gets or sets networks or studios (any of them).</summary>
    public List<string> Studios { get; set; } = [];

    /// <summary>Gets or sets words that must appear in a title's tags, name or summary (any of them).</summary>
    public List<string> Words { get; set; } = [];

    /// <summary>Gets or sets a limit to titles added in this many days (0 for no limit).</summary>
    public int NewlyAddedDays { get; set; }

    /// <summary>Gets or sets a value indicating whether only titles nobody on the server has played yet are played.</summary>
    public bool UnplayedOnly { get; set; }

    /// <summary>Gets or sets a limit to the best percent of the titles the rules find, by rating (0 for no limit).</summary>
    public int TopPercent { get; set; }

    /// <summary>Gets or sets what a marathon station works through, group after group: "collection" (a film series such
    /// as every Bond film, in order) or "person" (a director's or actor's films); empty for a plain marathon.</summary>
    public string? RotateBy { get; set; }

    /// <summary>Gets or sets a season key: a seasonal station, on only in its season.</summary>
    public string? Season { get; set; }

    /// <summary>Gets or sets a tradition key: a built-in tradition's station (see <see cref="StationRules.Traditions"/>).</summary>
    public string? Tradition { get; set; }

    /// <summary>Gets or sets why it was proposed and how much it holds, for the settings page.</summary>
    public string? Note { get; set; }
}

/// <summary>A film or an episode, as the planner sees it: only information every Jellyfin library keeps.</summary>
/// <param name="Id">The item id.</param>
/// <param name="Name">The film's or episode's name.</param>
/// <param name="IsEpisode">Whether it is an episode.</param>
/// <param name="SeriesId">The series, for an episode.</param>
/// <param name="SeriesName">The series' name, for an episode.</param>
/// <param name="Season">The season number, for an episode.</param>
/// <param name="Episode">The episode number, for an episode.</param>
/// <param name="Minutes">Its running time in minutes.</param>
/// <param name="Genres">Its genres (a series' genres for an episode).</param>
/// <param name="Rating">Its community rating out of 10 (the series' for an episode).</param>
/// <param name="Critic">Its critic rating out of 100.</param>
/// <param name="OfficialRating">Its parental rating ("PG-13").</param>
/// <param name="Year">The year it came out.</param>
/// <param name="Studios">Its studios or networks.</param>
/// <param name="Tags">Its tags.</param>
/// <param name="Overview">Its summary.</param>
/// <param name="Added">When it was added to the library (UTC).</param>
/// <param name="Tmdb">Its movie-database id, if known.</param>
/// <param name="Played">Whether anyone on the server has played it.</param>
/// <param name="Collections">The film collections it is in ("James Bond Collection").</param>
/// <param name="People">Its director and leading actors.</param>
public sealed record StationTitle(
    Guid Id,
    string Name,
    bool IsEpisode,
    Guid? SeriesId,
    string? SeriesName,
    int? Season,
    int? Episode,
    int Minutes,
    IReadOnlyList<string> Genres,
    float? Rating,
    float? Critic,
    string? OfficialRating,
    int? Year,
    IReadOnlyList<string> Studios,
    IReadOnlyList<string> Tags,
    string? Overview,
    DateTime Added,
    string? Tmdb,
    bool Played = false,
    IReadOnlyList<string>? Collections = null,
    IReadOnlyList<string>? People = null);

/// <summary>One programme on a station's schedule.</summary>
/// <param name="ItemId">The film or episode played.</param>
/// <param name="Start">When it starts (UTC).</param>
/// <param name="End">When it ends (UTC).</param>
/// <param name="Title">The film's name, or the series' name for an episode.</param>
/// <param name="Subtitle">The episode ("S2 E5 · Name"), or the year for a film.</param>
/// <param name="Seasonal">The season it was picked for, if any.</param>
public sealed record StationSlot(Guid ItemId, DateTime Start, DateTime End, string Title, string? Subtitle, string? Seasonal);

/// <summary>A station's published schedule and where it is up to (saved per station).</summary>
public sealed class StationSchedule
{
    /// <summary>Gets or sets the programmes, in order (published: never changed once written).</summary>
    public List<StationSlot> Slots { get; set; } = [];

    /// <summary>Gets or sets the next episode to play of each series, by its place in the series' order.</summary>
    public Dictionary<Guid, int> SeriesNext { get; set; } = [];

    /// <summary>Gets or sets when each film, or each series, last played (UTC).</summary>
    public Dictionary<Guid, DateTime> LastPlayed { get; set; } = [];

    /// <summary>Gets or sets a fingerprint of the rules the schedule was planned with.</summary>
    public string? Rules { get; set; }

    /// <summary>Gets the end of the published schedule (UTC), or null.</summary>
    public DateTime? PlannedUntil => Slots.Count > 0 ? Slots[^1].End : null;
}

/// <summary>The saved station list and the owner's seasonal additions and removals.</summary>
public sealed class StationList
{
    /// <summary>Gets or sets the stations.</summary>
    public List<StationChannel> Channels { get; set; } = [];

    /// <summary>Gets or sets titles the owner added to a season, by season key.</summary>
    public Dictionary<string, List<Guid>> SeasonalAdd { get; set; } = [];

    /// <summary>Gets or sets titles the owner took out of a season, by season key.</summary>
    public Dictionary<string, List<Guid>> SeasonalRemove { get; set; } = [];
}
