using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.LiveTv;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// Restarts Jellyfin when it's safe: nothing recording, nothing starting to record within 10 minutes, and nobody
/// watching. A restart cuts a recording in progress into two files (and the second may never finish), so an update's
/// restart waits for a quiet moment. Asked for on the plugin page, or by itself after an update when
/// <see cref="Configuration.PluginConfiguration.RestartWhenSafe"/> is on. Checks every minute.
/// </summary>
public sealed class SafeRestart(
    ILiveTvManager liveTvManager,
    ISessionManager sessionManager,
    IServerApplicationHost host,
    ISystemManager systemManager,
    ILogger<SafeRestart> logger) : BackgroundService
{
    /// <summary>A recording timer, as far as restarting goes.</summary>
    public sealed record Timer(string Name, string Status, DateTime Start, DateTime End);

    /// <summary>What Stingray Server knows about restarting.</summary>
    public sealed record State(bool PendingRestart, bool Requested, bool Automatic, IReadOnlyList<string> Busy, IReadOnlyList<Timer> Recording);

    /// <summary>Gets or sets a value indicating whether someone asked for a restart when it's safe.</summary>
    public bool Requested { get; set; }

    /// <summary>
    /// Why now is not a good time to restart, nicely put; empty when it is. Recordings under way or starting within
    /// <paramref name="ahead"/>, and people watching.
    /// </summary>
    /// <param name="timers">Recording timers.</param>
    /// <param name="watching">How many sessions are playing something.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="ahead">How soon a recording may start.</param>
    /// <returns>The reasons.</returns>
    public static List<string> Busy(IEnumerable<Timer> timers, int watching, DateTime now, TimeSpan ahead)
    {
        var reasons = new List<string>();
        foreach (var t in timers)
        {
            if (string.Equals(t.Status, nameof(RecordingStatus.InProgress), StringComparison.OrdinalIgnoreCase) || (t.Start <= now && t.End > now && string.Equals(t.Status, nameof(RecordingStatus.New), StringComparison.OrdinalIgnoreCase)))
            {
                reasons.Add($"{t.Name} is recording (ends in {Minutes(t.End - now)})");
            }
            else if (string.Equals(t.Status, nameof(RecordingStatus.New), StringComparison.OrdinalIgnoreCase) && t.Start > now && t.Start - now <= ahead)
            {
                reasons.Add($"{t.Name} starts recording in {Minutes(t.Start - now)}");
            }
        }

        if (watching > 0)
        {
            reasons.Add(watching == 1 ? "1 person is watching" : $"{watching} people are watching");
        }

        return reasons;
    }

    private static string Minutes(TimeSpan span)
    {
        var m = Math.Max(1, (int)Math.Ceiling(span.TotalMinutes));
        return m == 1 ? "1 minute" : m.ToString(CultureInfo.InvariantCulture) + " minutes";
    }

    /// <summary>Recordings under way, for the notices on the TVs and the plugin page.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Recording timers in progress.</returns>
    public async Task<List<Timer>> RecordingAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        return (await TimersAsync(cancellationToken).ConfigureAwait(false))
            .Where(t => string.Equals(t.Status, nameof(RecordingStatus.InProgress), StringComparison.OrdinalIgnoreCase) || (t.Start <= now && t.End > now && string.Equals(t.Status, nameof(RecordingStatus.New), StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    /// <summary>Gets the state for the plugin page.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The state.</returns>
    public async Task<State> GetStateAsync(CancellationToken cancellationToken)
    {
        var timers = await TimersAsync(cancellationToken).ConfigureAwait(false);
        var now = DateTime.UtcNow;
        return new State(host.HasPendingRestart, Requested, Plugin.Instance?.Configuration.RestartWhenSafe == true, Busy(timers, Watching(), now, TimeSpan.FromMinutes(10)), await RecordingAsync(cancellationToken).ConfigureAwait(false));
    }

    private async Task<List<Timer>> TimersAsync(CancellationToken cancellationToken)
    {
        var result = await liveTvManager.GetTimers(new TimerQuery(), cancellationToken).ConfigureAwait(false);
        return result.Items
            .Select(t => new Timer(string.IsNullOrEmpty(t.ProgramInfo?.EpisodeTitle) ? t.Name : $"{t.Name}: {t.ProgramInfo.EpisodeTitle}", t.Status.ToString(), t.StartDate, t.EndDate))
            .ToList();
    }

    private int Watching() => sessionManager.Sessions.Count(s => s.NowPlayingItem is not null);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var tick = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await tick.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var automatic = Plugin.Instance?.Configuration.RestartWhenSafe == true && host.HasPendingRestart;
                if (!Requested && !automatic)
                {
                    continue;
                }

                var busy = Busy(await TimersAsync(stoppingToken).ConfigureAwait(false), Watching(), DateTime.UtcNow, TimeSpan.FromMinutes(10));
                if (busy.Count > 0)
                {
                    continue;
                }

                logger.LogInformation("Stingray: restarting Jellyfin now that nothing is recording or playing ({Why})", Requested ? "asked on the plugin page" : "to finish an update");
                Requested = false;
                systemManager.Restart();
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Stingray: couldn't check whether it's safe to restart");
            }
        }
    }
}
