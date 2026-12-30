using System;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// Whether a live channel's copy is still healthy. A copy can go bad while its source keeps running: when Dispatcharr
/// fails over to a backup feed mid-stream, a running "copy" ffmpeg loses most of the frames, so the picture stutters
/// as if the connection were slow. A fresh copy is fine, so the watchdog restarts the copy when this says so.
/// </summary>
public static class SegmentHealth
{
    /// <summary>Segments in a row that must be bad before a restart.</summary>
    public const int BadInARow = 3;

    /// <summary>Below this share of the channel's usual frame rate, a segment counts as bad.</summary>
    public const double BadShare = 0.6;

    /// <summary>A copy that writes nothing for this long has stalled.</summary>
    public static readonly TimeSpan StallAfter = TimeSpan.FromSeconds(20);

    /// <summary>Restarts of one channel are at least this far apart.</summary>
    public static readonly TimeSpan RestartGap = TimeSpan.FromSeconds(30);

    /// <summary>Restarts in a row that don't bring the picture back before the source is taken for dead and a backup feed is tried.</summary>
    public const int FailoverAfter = 2;

    /// <summary>Switches to a backup feed for one channel are at least this far apart, so a channel never thrashes through its sources.</summary>
    public static readonly TimeSpan FailoverCooldown = TimeSpan.FromSeconds(45);

    /// <summary>Frames per second in a segment, or null when it can't be told.</summary>
    /// <param name="frames">Video packets counted in the segment.</param>
    /// <param name="seconds">The segment's length.</param>
    /// <returns>Frames per second.</returns>
    public static double? Rate(long frames, double seconds) => seconds >= 0.5 && frames > 0 ? frames / seconds : null;

    /// <summary>The usual rate after one more segment: the highest seen since the copy started (a failing feed only loses frames).</summary>
    /// <param name="usual">The usual rate so far, if any.</param>
    /// <param name="rate">This segment's rate.</param>
    /// <returns>The new usual rate.</returns>
    public static double Learn(double? usual, double rate) => usual is { } u ? Math.Max(u, rate) : rate;

    /// <summary>Whether a segment's rate is bad against the usual one. Rates under 10 fps aren't judged.</summary>
    /// <param name="usual">The usual rate.</param>
    /// <param name="rate">This segment's rate.</param>
    /// <returns>True when the segment lost frames.</returns>
    public static bool IsBad(double? usual, double rate) => usual is >= 10 && rate < usual.Value * BadShare;
}
