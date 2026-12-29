using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// Wishlists: a person's standing "record anything like this" rules (a genre, words, or both; one channel or any),
/// and which coming airings each rule should record. Pure, so it can be tested; <see cref="WishlistRecorder"/> runs it.
/// </summary>
public static class WishlistPlan
{
    /// <summary>How far ahead Wishlists schedule (the rest is picked up on later passes).</summary>
    public static readonly TimeSpan Horizon = TimeSpan.FromDays(3);

    /// <summary>Whether a rule says enough to match on: words of two letters or more, or a genre.</summary>
    /// <param name="rule">Rule.</param>
    /// <returns>True when usable.</returns>
    public static bool IsUsable(WishlistRule rule) =>
        ShowCatalog.Fold(rule.Words).Length >= 2 || !string.IsNullOrWhiteSpace(rule.Genre);

    /// <summary>Whether an airing matches a rule.</summary>
    /// <param name="rule">Rule.</param>
    /// <param name="a">Airing.</param>
    /// <returns>True on a match.</returns>
    public static bool Matches(WishlistRule rule, ShowCatalog.Airing a) =>
        IsUsable(rule)
        && (string.IsNullOrWhiteSpace(rule.ChannelId) || string.Equals(Norm(rule.ChannelId), Norm(a.ChannelId), StringComparison.Ordinal))
        && ShowCatalog.HasGenre(a, rule.Genre)
        && ShowCatalog.MatchesWords(a, rule.Words)
        && (!rule.NewOnly || a.IsNew);

    /// <summary>One recording per episode (per film): the show's key plus the episode title, else the start time.</summary>
    /// <param name="a">Airing.</param>
    /// <returns>Key.</returns>
    public static string EpisodeKey(ShowCatalog.Airing a)
    {
        var episode = ShowCatalog.Fold(a.Episode);
        if (a.IsMovie)
        {
            return ShowCatalog.KeyOf(a);
        }

        return ShowCatalog.KeyOf(a) + "|" + (episode.Length > 0 ? episode : a.Start.ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// The airings a rule should record now: matches starting within the horizon and not yet begun, the first airing
    /// of each episode only, none already scheduled (by programme or by episode), soonest first, at most <paramref name="cap"/>.
    /// </summary>
    /// <param name="rule">Rule.</param>
    /// <param name="airings">Coming airings.</param>
    /// <param name="scheduledPrograms">Programme ids already set to record.</param>
    /// <param name="scheduledEpisodes">Episode keys already set to record (see <see cref="EpisodeKey"/>).</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="cap">Most to return.</param>
    /// <returns>Airings to record.</returns>
    public static List<ShowCatalog.Airing> ToRecord(
        WishlistRule rule,
        IEnumerable<ShowCatalog.Airing> airings,
        IReadOnlySet<string> scheduledPrograms,
        IReadOnlySet<string> scheduledEpisodes,
        DateTime now,
        int cap)
    {
        if (cap <= 0 || !IsUsable(rule))
        {
            return [];
        }

        return airings
            .Where(a => a.Start > now && a.Start <= now + Horizon && Matches(rule, a))
            .GroupBy(EpisodeKey)
            .Select(g => g.OrderBy(a => a.Start).First())
            .Where(a => !scheduledPrograms.Contains(a.ProgramId) && !scheduledEpisodes.Contains(EpisodeKey(a)))
            .OrderBy(a => a.Start)
            .Take(cap)
            .ToList();
    }

    /// <summary>What a rule asks for, in words, for lists.</summary>
    /// <param name="rule">Rule.</param>
    /// <param name="channelName">The rule's channel, by name (empty for any).</param>
    /// <returns>For example "New Anime on Adult Swim".</returns>
    public static string Describe(WishlistRule rule, string channelName)
    {
        var what = new List<string>();
        if (!string.IsNullOrWhiteSpace(rule.Genre))
        {
            what.Add(rule.Genre.Trim());
        }

        if (!string.IsNullOrWhiteSpace(rule.Words))
        {
            what.Add("\u201c" + rule.Words.Trim() + "\u201d");
        }

        var text = (rule.NewOnly ? "New " : "Any ") + string.Join(" with ", what);
        return text + (string.IsNullOrWhiteSpace(channelName) ? " on any channel" : " on " + channelName);
    }

    private static string Norm(string id) => id.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
}

/// <summary>One Wishlists rule.</summary>
public sealed class WishlistRule
{
    /// <summary>Gets or sets the rule's id.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Gets or sets words every match has in its name or episode title (may be empty).</summary>
    public string Words { get; set; } = string.Empty;

    /// <summary>Gets or sets a genre every match has (may be empty).</summary>
    public string Genre { get; set; } = string.Empty;

    /// <summary>Gets or sets the one channel to look on (empty: every channel but adult ones).</summary>
    public string ChannelId { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether only first runs are recorded.</summary>
    public bool NewOnly { get; set; } = true;

    /// <summary>Gets or sets when the rule was made.</summary>
    public DateTime Created { get; set; } = DateTime.UtcNow;
}
