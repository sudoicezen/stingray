using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// The control room's judgements (see <see cref="ControlRoom"/>): how healthy a guide source, provider account or
/// plugin looks, in plain words. Pure, so it can be tested.
/// </summary>
public static class ControlRoomRules
{
    /// <summary>All is well.</summary>
    public const string Ok = "ok";

    /// <summary>Worth a look.</summary>
    public const string Warn = "warn";

    /// <summary>Something is broken.</summary>
    public const string Problem = "problem";

    /// <summary>Not set up, or turned off on purpose.</summary>
    public const string Off = "off";

    /// <summary>One tile: a piece of the system and how it is.</summary>
    /// <param name="Key">Stable key.</param>
    /// <param name="Group">Which part of the page it belongs to.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Level">ok, warn, problem or off.</param>
    /// <param name="Summary">One line.</param>
    /// <param name="Details">More lines.</param>
    /// <param name="Actions">Action ids offered on the tile.</param>
    public sealed record Tile(string Key, string Group, string Name, string Level, string Summary, IReadOnlyList<string> Details, IReadOnlyList<string> Actions);

    /// <summary>"5 min ago", "3 h ago", "2 days ago".</summary>
    /// <param name="when">When.</param>
    /// <param name="now">Now.</param>
    /// <returns>Text, or "never".</returns>
    public static string Ago(DateTime? when, DateTime now)
    {
        if (when is not { } w)
        {
            return "never";
        }

        var span = now - w.ToUniversalTime();
        if (span.TotalMinutes < 1)
        {
            return "just now";
        }

        if (span.TotalHours < 1)
        {
            return $"{(int)span.TotalMinutes} min ago";
        }

        if (span.TotalDays < 2)
        {
            return $"{(int)span.TotalHours} h ago";
        }

        return $"{(int)span.TotalDays} days ago";
    }

    /// <summary>
    /// Teamarr (the sports game channels), from its /api/v1/stats/homepage: did its last run work, is its scheduler on,
    /// has it run lately, and how many of the provider's game streams it matched to real games.
    /// </summary>
    /// <param name="stats">Teamarr's answer.</param>
    /// <param name="now">Now (UTC).</param>
    /// <returns>The tile.</returns>
    public static Tile Teamarr(JsonElement stats, DateTime now)
    {
        string Str(string name) => stats.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
        long Num(string name) => stats.TryGetProperty(name, out var v) && v.TryGetInt64(out var n) ? n : 0;
        var status = Str("last_run_status");
        var last = Date(Str("last_run_at"));
        var scheduler = stats.TryGetProperty("scheduler_running", out var r) && r.ValueKind == JsonValueKind.True;
        double? percent = stats.TryGetProperty("match_percent", out var p) && p.TryGetDouble(out var d) ? d : null;
        var failed = status is "failed" or "error";
        var stale = last is null || (now - last.Value).TotalHours > 6;
        var level = failed ? Problem : !scheduler || stale || percent < 50 ? Warn : Ok;
        var summary = failed ? "Last run failed: game channels may be out of date"
            : !scheduler ? "Its schedule is off: game channels won't update"
            : stale ? $"Hasn't run for a while (last {Ago(last, now)})"
            : $"Ran {Ago(last, now)} · {Num("channels_total")} game channel(s)";
        var details = new List<string>
        {
            $"{Num("streams_matched")} provider stream(s) matched to games, {Num("streams_unmatched")} not"
                + (percent is { } pc ? $" ({pc.ToString("0", CultureInfo.InvariantCulture)}% matched)" : string.Empty),
            $"{Num("games_today")} game(s) today, {Num("live_now")} live now"
        };
        if (percent < 50)
        {
            details.Add("Fewer than half of the game streams matched: check Teamarr's leagues and event groups.");
        }

        return new Tile("teamarr", "Guide sources", "Teamarr (sports game channels)", level, summary, details, []);
    }

    /// <summary>Reads a date as Dispatcharr writes it, or null.</summary>
    /// <param name="text">Text.</param>
    /// <returns>UTC time, or null.</returns>
    public static DateTime? Date(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    /// <summary>A guide source or provider playlist: its last refresh's outcome and how long ago.</summary>
    /// <param name="active">Whether it's turned on.</param>
    /// <param name="status">Dispatcharr's status (success, error, idle, fetching, parsing, disabled...).</param>
    /// <param name="updated">When it last changed.</param>
    /// <param name="now">Now.</param>
    /// <param name="staleHours">How long without a refresh before it counts as stale.</param>
    /// <returns>A level.</returns>
    public static string Source(bool active, string? status, DateTime? updated, DateTime now, double staleHours)
    {
        if (!active)
        {
            return Off;
        }

        var s = (status ?? string.Empty).ToLowerInvariant();
        if (s is "error" or "failed")
        {
            return Problem;
        }

        if (updated is { } u && now - u > TimeSpan.FromHours(staleHours))
        {
            return Warn;
        }

        return Ok;
    }

    /// <summary>A provider account's expiry: amber within three weeks, red within three days or past.</summary>
    /// <param name="expires">When it expires, if known.</param>
    /// <param name="now">Now.</param>
    /// <returns>A level, and words for it (empty when not known).</returns>
    public static (string Level, string Text) Expiry(DateTime? expires, DateTime now)
    {
        if (expires is not { } e)
        {
            return (Ok, string.Empty);
        }

        var days = (int)Math.Floor((e - now).TotalDays);
        var date = e.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        if (days < 0)
        {
            return (Problem, $"expired on {date}");
        }

        if (days <= 3)
        {
            return (Problem, $"expires in {days} day{(days == 1 ? string.Empty : "s")} ({date})");
        }

        return days <= 21 ? (Warn, $"expires in {days} days ({date})") : (Ok, $"expires {date}");
    }

    /// <summary>The worst of some levels (off counts as fine).</summary>
    /// <param name="levels">Levels.</param>
    /// <returns>The worst.</returns>
    public static string Worst(IEnumerable<string> levels)
    {
        var list = levels.ToList();
        return list.Contains(Problem) ? Problem : list.Contains(Warn) ? Warn : list.Count > 0 && list.All(l => l == Off) ? Off : Ok;
    }

    /// <summary>The first few non-empty lines of a plugin's message.</summary>
    /// <param name="message">Message.</param>
    /// <param name="lines">How many.</param>
    /// <returns>Lines.</returns>
    public static List<string> Lines(string? message, int lines = 4) =>
        (message ?? string.Empty).Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n')
            .Select(l => l.Trim()).Where(l => l.Length > 0).Take(lines).ToList();

    /// <summary>What needs the administrator, most urgent first: the problems, then the warnings.</summary>
    /// <param name="tiles">Tiles.</param>
    /// <returns>Tiles needing attention.</returns>
    public static List<Tile> Attention(IEnumerable<Tile> tiles) =>
        tiles.Where(t => t.Level is Problem or Warn).OrderBy(t => t.Level == Problem ? 0 : 1).ToList();
}
