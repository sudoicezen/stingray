using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// The night plan's judgements and words (see <see cref="NightPlan"/>): whether the house is too busy for the nightly
/// copy check, and the morning summary made from what the plugins said. Pure, so it can be tested.
/// </summary>
public static partial class NightPlanRules
{
    /// <summary>
    /// Whether the nightly check should stop: it opens one provider connection of its own (Dispatcharr doesn't count
    /// it), so it stops when viewers and recordings leave no spare line.
    /// </summary>
    /// <param name="limit">The provider's connection limit, if known.</param>
    /// <param name="inUse">Connections Dispatcharr has in use.</param>
    /// <returns>True when it should stop.</returns>
    public static bool TooBusy(int? limit, int inUse) => limit is { } l && l > 0 && inUse >= l - 1;

    /// <summary>Whether IPTV Checker's scheduler status says a check is running.</summary>
    /// <param name="status">Its status message.</param>
    /// <returns>True while running.</returns>
    public static bool CheckRunning(string? status) =>
        CheckState().Match(status ?? string.Empty) is { Success: true } m && m.Groups[1].Value.StartsWith("run", StringComparison.OrdinalIgnoreCase);

    /// <summary>The morning summary: one line for the TV notice, and the details for the control room.</summary>
    /// <param name="checker">IPTV Checker's last results (its "view status" message).</param>
    /// <param name="sort">Stingray Line-up's sort message.</param>
    /// <param name="guideRefreshed">Whether the guide refresh started.</param>
    /// <param name="streamGuardStatus">Stream Guard's report status (ok or warning).</param>
    /// <param name="streamGuard">Stream Guard's report message.</param>
    /// <param name="stoppedEarly">Whether the check was stopped because the house was busy.</param>
    /// <returns>Summary and details.</returns>
    public static (string Summary, List<string> Details) Summarise(string? checker, string? sort, bool guideRefreshed, string? streamGuardStatus, string? streamGuard, bool stoppedEarly)
    {
        var parts = new List<string>();
        var details = new List<string>();
        var total = Number(CheckedTotal().Match(checker ?? string.Empty));
        var alive = Number(Alive().Match(checker ?? string.Empty));
        var dead = Number(Dead().Match(checker ?? string.Empty));
        if (total is { } t)
        {
            var text = $"{t} cop{(t == 1 ? "y" : "ies")} checked" + (alive is { } a && dead is { } d ? $": {a} working, {d} dead" : string.Empty);
            parts.Add(text);
            details.Add("IPTV Checker: " + text);
        }

        if (stoppedEarly)
        {
            parts.Add("check stopped early (the house was busy); it carries on tomorrow night");
            details.Add("The copy check was stopped to keep a line free for viewers or recordings.");
        }

        var reordered = Number(Reordered().Match(sort ?? string.Empty));
        if (reordered is { } r)
        {
            parts.Add(r == 0 ? "copies already in order" : $"{r} channel{(r == 1 ? string.Empty : "s")} re-sorted");
            details.Add("Stingray Line-up: " + (sort ?? string.Empty).Split('\n')[0].Trim());
        }
        else if (!string.IsNullOrWhiteSpace(sort))
        {
            details.Add("Stingray Line-up: " + sort.Split('\n')[0].Trim());
        }

        if (guideRefreshed)
        {
            parts.Add("guide refreshed");
            details.Add("Jellyfin's guide refreshed.");
        }

        if (string.Equals(streamGuardStatus, "warning", StringComparison.OrdinalIgnoreCase))
        {
            parts.Add("Stream Guard flagged channels: see the control room");
            details.Add("Stream Guard: " + (streamGuard ?? string.Empty).Split('\n')[0].Trim());
        }
        else if (!string.IsNullOrWhiteSpace(streamGuard))
        {
            details.Add("Stream Guard: nothing flagged.");
        }

        var summary = parts.Count == 0 ? "Nothing to report." : char.ToUpperInvariant(parts[0][0]) + parts[0][1..] + (parts.Count > 1 ? " · " + string.Join(" · ", parts.Skip(1)) : string.Empty) + ".";
        return (summary, details);
    }

    private static int? Number(Match m) =>
        m.Success && int.TryParse(m.Groups[1].Value.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    [GeneratedRegex(@"Check:\s*(\w+)", RegexOptions.IgnoreCase)]
    private static partial Regex CheckState();

    [GeneratedRegex(@"\(([\d,]+)\s+streams?\)", RegexOptions.IgnoreCase)]
    private static partial Regex CheckedTotal();

    [GeneratedRegex(@"Alive:\s*([\d,]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Alive();

    [GeneratedRegex(@"Dead:\s*([\d,]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Dead();

    [GeneratedRegex(@"([\d,]+)\s+channels?\s+reordered", RegexOptions.IgnoreCase)]
    private static partial Regex Reordered();
}
