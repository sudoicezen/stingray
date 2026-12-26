using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// The episode guard's decisions, without Jellyfin types (so they can be tested). For series recordings set to skip
/// episodes already in the library ("episodes I don't have"), Jellyfin records an episode aired several times only
/// once when the guide gives the airings the same episode id; many guides (an XMLTV from Dispatcharr, for one) don't,
/// and a series shown in a marathon then records every airing. The guard keeps one airing of each episode and cancels
/// the rest, and cancels airings of episodes already in the library. Ideas (episode matching, how much of a programme
/// a recording must hold to count, cancelling an airing only once, never touching one-off recordings) follow the
/// JellyDVR Episode History plugin by mackandall.
/// </summary>
public static class EpisodeGuardPlan
{
    /// <summary>A recording in the recordings folders counts only if it holds this share of the airing.</summary>
    public const double MinRecordedShare = 0.8;

    /// <summary>An episode found elsewhere (another library) counts only if it's at least this long, when known.</summary>
    public static readonly TimeSpan MinLength = TimeSpan.FromMinutes(5);

    /// <summary>Jellyfin's timer statuses, by name.</summary>
    public const string New = "New";
    public const string InProgress = "InProgress";
    public const string Cancelled = "Cancelled";
    public const string Completed = "Completed";
    public const string Error = "Error";

    /// <summary>A scheduled recording (Jellyfin timer) with the guide's episode details.</summary>
    /// <param name="Id">Timer id.</param>
    /// <param name="SeriesTimerId">The series recording it belongs to; empty for a one-off.</param>
    /// <param name="ProgramId">Guide entry id.</param>
    /// <param name="Status">Jellyfin's status name.</param>
    /// <param name="Start">Start (UTC).</param>
    /// <param name="End">End (UTC).</param>
    /// <param name="Series">Series name.</param>
    /// <param name="Season">Season number.</param>
    /// <param name="Episode">Episode number.</param>
    /// <param name="EpisodeTitle">Episode title.</param>
    public sealed record Airing(string Id, string? SeriesTimerId, string? ProgramId, string Status, DateTime Start, DateTime End, string? Series, int? Season, int? Episode, string? EpisodeTitle)
    {
        /// <summary>Gets a value indicating whether a series recording scheduled this (not a one-off chosen by hand).</summary>
        public bool FromSeries => !string.IsNullOrEmpty(SeriesTimerId);

        /// <summary>Gets a value indicating whether it will still record or is recording.</summary>
        public bool Active => Status is New or InProgress;
    }

    /// <summary>An episode in a library.</summary>
    /// <param name="Series">Series name.</param>
    /// <param name="Season">Season number.</param>
    /// <param name="Episode">Episode number.</param>
    /// <param name="Title">Episode title.</param>
    /// <param name="Length">Running time, when known.</param>
    /// <param name="IsRecording">Whether it's in the recordings folders.</param>
    public sealed record LibraryEpisode(string? Series, int? Season, int? Episode, string? Title, TimeSpan? Length, bool IsRecording);

    /// <summary>What to do.</summary>
    /// <param name="Cancel">Airings to cancel, with the reason.</param>
    /// <param name="Restore">Cancelled airings to schedule again (the kept airing failed).</param>
    /// <param name="Kept">The airing kept for each episode (key, timer id, end), for the next pass.</param>
    public sealed record Decisions(List<(Airing Airing, string Reason)> Cancel, List<Airing> Restore, Dictionary<string, (string TimerId, DateTime End)> Kept);

    /// <summary>
    /// A name for comparing: lower case, no accents or punctuation, no leading "the", no trailing "(2026)".
    /// </summary>
    /// <summary>Whether two series are the same show: they share an IMDb, TVDB or TMDB number.</summary>
    public static bool SameShow(IReadOnlyDictionary<string, string>? a, IReadOnlyDictionary<string, string>? b)
    {
        if (a is null || b is null)
        {
            return false;
        }

        foreach (var key in new[] { "Imdb", "Tvdb", "Tmdb" })
        {
            if (a.TryGetValue(key, out var x) && b.TryGetValue(key, out var y) && !string.IsNullOrWhiteSpace(x) && string.Equals(x.Trim(), y?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string Normalise(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var text = name.Trim();
        // A trailing year in brackets: "Doctor Who (2005)"
        var open = text.LastIndexOf('(');
        if (open > 0 && text.EndsWith(')') && text.Length - open == 6 && int.TryParse(text.AsSpan(open + 1, 4), NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            text = text[..open];
        }

        var builder = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
            else if (c == '&')
            {
                builder.Append(" and ");
            }
            else
            {
                builder.Append(' ');
            }
        }

        var words = builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count > 1 && words[0] == "the")
        {
            words.RemoveAt(0);
        }

        return string.Join(' ', words);
    }

    /// <summary>
    /// The keys an episode is known by: series + season/episode, and series + episode title. Two airings (or an airing
    /// and a library episode) are the same episode when they share a key. None without a series name, or with neither
    /// numbers nor a title.
    /// </summary>
    public static List<string> Keys(string? series, int? season, int? episode, string? title)
    {
        var keys = new List<string>();
        var name = Normalise(series);
        if (name.Length == 0)
        {
            return keys;
        }

        if (season is { } s && episode is { } e)
        {
            keys.Add(string.Create(CultureInfo.InvariantCulture, $"{name}|s{s}e{e}"));
        }

        var t = Normalise(title);
        // A title that's only the series name again, or nothing, tells episodes apart no better than no title
        if (t.Length > 0 && t != name)
        {
            keys.Add(name + "|t:" + t);
        }

        return keys;
    }

    /// <summary>The episode's key for grouping airings: season/episode when known, else title; null when neither.</summary>
    public static string? GroupKey(Airing a) => Keys(a.Series, a.Season, a.Episode, a.EpisodeTitle).FirstOrDefault();

    /// <summary>Whether the library has this airing's episode, as a full recording or another copy.</summary>
    public static bool InLibrary(Airing airing, ILookup<string, LibraryEpisode> library)
    {
        var length = airing.End - airing.Start;
        foreach (var key in Keys(airing.Series, airing.Season, airing.Episode, airing.EpisodeTitle))
        {
            foreach (var copy in library[key])
            {
                if (copy.Length is not { } have)
                {
                    // A recording without a length yet is still being recorded (or broke): not a copy yet. Elsewhere,
                    // an unknown length is trusted.
                    if (!copy.IsRecording)
                    {
                        return true;
                    }

                    continue;
                }

                // A recording must hold most of the airing (a stub from a failed one doesn't count); a copy from
                // elsewhere has no adverts and is shorter, so only very short ones (stubs, clips) don't count
                if (copy.IsRecording ? !IsIncomplete(have, length) : have >= MinLength)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Whether a recording holding <paramref name="recorded"/> of a programme that runs <paramref name="full"/> is incomplete.</summary>
    public static bool IsIncomplete(TimeSpan recorded, TimeSpan full) => full > TimeSpan.Zero && recorded.TotalSeconds < full.TotalSeconds * MinRecordedShare;

    /// <summary>Whether the library has any copy of this airing's episode, however short (Jellyfin's own check).</summary>
    public static bool AnyCopy(Airing airing, ILookup<string, LibraryEpisode> library) =>
        Keys(airing.Series, airing.Season, airing.Episode, airing.EpisodeTitle).Any(k => library[k].Any());

    /// <summary>The library's episodes by key.</summary>
    public static ILookup<string, LibraryEpisode> Index(IEnumerable<LibraryEpisode> episodes) =>
        episodes.SelectMany(e => Keys(e.Series, e.Season, e.Episode, e.Title).Select(k => (Key: k, Episode: e)))
            .ToLookup(x => x.Key, x => x.Episode);

    /// <summary>
    /// Decides one pass.
    /// </summary>
    /// <param name="airings">Every timer Jellyfin has (any status).</param>
    /// <param name="guardedSeries">Series recordings (ids) set to skip episodes already in the library.</param>
    /// <param name="library">The library's episodes of those series, by key (<see cref="Index"/>).</param>
    /// <param name="cancelledBefore">Guide entries (ids) the guard cancelled before: never cancelled again, so one
    /// put back by hand stays.</param>
    /// <param name="keptBefore">The airing kept for each episode on earlier passes.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="restoredBefore">Guide entries (ids) the guard scheduled again: an episode is brought back only
    /// once, so one cancelled by hand afterwards stays cancelled.</param>
    public static Decisions Plan(
        IReadOnlyList<Airing> airings,
        ISet<string> guardedSeries,
        ILookup<string, LibraryEpisode> library,
        ISet<string> cancelledBefore,
        IReadOnlyDictionary<string, (string TimerId, DateTime End)> keptBefore,
        DateTime now,
        ISet<string>? restoredBefore = null)
    {
        restoredBefore ??= new HashSet<string>();
        var cancel = new List<(Airing, string)>();
        var restore = new List<Airing>();
        var kept = new Dictionary<string, (string TimerId, DateTime End)>(StringComparer.Ordinal);
        var byId = airings.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);

        bool Guarded(Airing a) => a.FromSeries && guardedSeries.Contains(a.SeriesTimerId!);
        bool MayCancel(Airing a) => a.Status == New && Guarded(a) && a.Start > now && (a.ProgramId is null || (!cancelledBefore.Contains(a.ProgramId) && !restoredBefore.Contains(a.ProgramId)));
        bool RestoredHere(IEnumerable<Airing> g) => g.Any(a => a.ProgramId is not null && restoredBefore.Contains(a.ProgramId));

        // Every episode any guarded series (or a one-off of the same episode) has an airing for
        var groups = airings
            .Where(a => a.End > now && (a.Active || a.Status == Cancelled) && GroupKey(a) is not null)
            .GroupBy(a => GroupKey(a)!, StringComparer.Ordinal)
            .Where(g => g.Any(Guarded));

        foreach (var group in groups)
        {
            var key = group.Key;
            var active = group.Where(a => a.Active).OrderBy(a => a.Start).ToList();

            // Already in the library: no airing needed, except one already recording
            if (InLibrary(group.First(), library))
            {
                foreach (var a in active.Where(MayCancel))
                {
                    cancel.Add((a, "already in the library"));
                }

                continue;
            }

            // Keep one airing: one recording now, else one chosen by hand (a one-off, or one put back by hand), else
            // the airing kept before if it's still on, else the earliest
            var keep = active.FirstOrDefault(a => a.Status == InProgress)
                ?? active.FirstOrDefault(a => !a.FromSeries || !MayCancel(a))
                ?? (keptBefore.TryGetValue(key, out var before) ? active.FirstOrDefault(a => a.Id.Equals(before.TimerId, StringComparison.OrdinalIgnoreCase)) : null)
                ?? active.FirstOrDefault();

            if (keep is null)
            {
                // Nothing will record it. If the guard cancelled its other airings because the one it kept went
                // wrong (failed, or finished without a usable recording a while ago), schedule the next one.
                if (keptBefore.TryGetValue(key, out var was) && KeptFailed(was, byId, now))
                {
                    var next = group.Where(a => a.Status == Cancelled && a.Start > now.AddMinutes(1) && a.ProgramId is not null && cancelledBefore.Contains(a.ProgramId))
                        .OrderBy(a => a.Start)
                        .FirstOrDefault();
                    if (next is not null)
                    {
                        restore.Add(next);
                        kept[key] = (next.Id, next.End);
                    }
                }
                else if (!RestoredHere(group) && AnyCopy(group.First(), library) && group.Any(Guarded))
                {
                    // Jellyfin skipped every airing because the library has a copy, but the copy is incomplete (a
                    // stub from a recording that failed): Jellyfin doesn't look at its length. Record the next one.
                    var next = group.Where(a => a.Status == Cancelled && a.Start > now.AddMinutes(1) && a.ProgramId is not null)
                        .OrderBy(a => a.Start)
                        .FirstOrDefault();
                    if (next is not null)
                    {
                        restore.Add(next);
                        kept[key] = (next.Id, next.End);
                    }
                }
                else if (keptBefore.TryGetValue(key, out var stillWaiting) && stillWaiting.End > now.AddHours(-6))
                {
                    // Recorded, waiting for the library to pick it up: remember it a while longer
                    kept[key] = stillWaiting;
                }

                continue;
            }

            kept[key] = (keep.Id, keep.End);
            foreach (var a in active.Where(a => a != keep && MayCancel(a)))
            {
                cancel.Add((a, "another airing of this episode is being recorded"));
            }
        }

        return new Decisions(cancel, restore, kept);
    }

    /// <summary>
    /// Whether the airing kept for an episode went wrong: Jellyfin marked it failed, or it was dropped without being
    /// cancelled by hand, or it finished over 3 hours ago and still isn't in the library. One cancelled by hand isn't:
    /// that was someone's choice.
    /// </summary>
    private static bool KeptFailed((string TimerId, DateTime End) kept, IReadOnlyDictionary<string, Airing> byId, DateTime now)
    {
        if (!byId.TryGetValue(kept.TimerId, out var timer))
        {
            // Jellyfin deletes a one-off's timer when it ends; gone well after it should have ended: nothing came in
            return kept.End < now.AddHours(-3);
        }

        return timer.Status switch
        {
            Error => true,
            Cancelled => false,
            Completed => timer.End < now.AddHours(-3),
            _ => false
        };
    }
}
