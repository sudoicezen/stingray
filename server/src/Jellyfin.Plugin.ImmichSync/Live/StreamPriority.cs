using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// The household first: streams kept for viewers on the home network (Jellyfin's LAN networks), and, when every
/// stream is in use, someone at home taking an outside viewer's stream at once. Settings on the plugin page.
/// </summary>
public static class StreamPriority
{
    /// <summary>Gets how many streams are kept for the household.</summary>
    public static int Reserved => System.Math.Max(0, Plugin.Instance?.Configuration.HomeReservedStreams ?? 0);

    /// <summary>Gets a value indicating whether someone at home takes an outside viewer's stream when all are in use.</summary>
    public static bool HomeFirst => Plugin.Instance?.Configuration.HomeTakesOutsideStreams == true;

    /// <summary>Whether a new stream may start: anyone while one is free, outside viewers only beyond the reserve.</summary>
    /// <param name="free">Free streams (null: unknown or unlimited).</param>
    /// <param name="atHome">Whether the viewer is on the home network.</param>
    /// <param name="reserved">Streams kept for the household.</param>
    /// <returns>Whether it may start.</returns>
    public static bool CanStart(int? free, bool atHome, int reserved) =>
        free is null || (atHome ? free > 0 : free > reserved);

    /// <summary>
    /// Whether a guide preview may take a new stream: free streams plus idle pooled channels (which the pool closes
    /// when it needs room) must leave at least one free after the preview, plus those kept for the household. A
    /// preview is a nicety; it never takes the last stream someone could tune.
    /// </summary>
    /// <param name="free">Streams free in the TV service now (int.MaxValue when the channel is already playing there).</param>
    /// <param name="idle">Pooled channels nobody is watching.</param>
    /// <param name="reserved">Streams kept for the household.</param>
    /// <returns>True if there is room.</returns>
    public static bool PreviewHasRoom(int free, int idle, int reserved) =>
        free == int.MaxValue || (long)free + idle >= 2 + reserved;

    /// <summary>Why a stream can't start.</summary>
    /// <param name="what">What was asked for.</param>
    /// <param name="atHome">Whether the viewer is on the home network.</param>
    /// <param name="reserved">Streams kept for the household.</param>
    /// <returns>The message.</returns>
    public static string OutOfStreamsMessage(string what, bool atHome, int reserved) =>
        !atHome && reserved > 0
            ? $"The TV service's streams left are kept for the household ({reserved}), so {what} can't start from outside the home now. Try again later."
            : $"All of your TV service's streams are in use, so {what} can't start. Stop watching a channel on another TV and try again.";

    /// <summary>The outside viewer's stream someone at home takes at once (household first), or null.</summary>
    /// <param name="streams">The streams in use.</param>
    /// <param name="atHome">Whether the one asking is at home.</param>
    /// <param name="homeFirst">Whether household first is on.</param>
    /// <returns>The stream to take, or null.</returns>
    public static StreamInUse? OutsideToTake(IEnumerable<StreamInUse> streams, bool atHome, bool homeFirst) =>
        atHome && homeFirst ? streams.FirstOrDefault(s => s.Outside && s.CanTakeOver) : null;
}
