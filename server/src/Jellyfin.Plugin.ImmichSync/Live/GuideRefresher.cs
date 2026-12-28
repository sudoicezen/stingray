using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.LiveTv;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// Keeps Jellyfin's guide in step with Dispatcharr. Jellyfin refreshes its guide on a schedule (every 24 hours by
/// default) and re-reads its downloaded copy of an XMLTV guide for an hour after each download
/// (XmlTvListingsProvider._maxCacheAge), so channels or programmes Dispatcharr gains in between (local stations,
/// event names from Stingray Events) took hours to show. This refreshes Jellyfin's guide, clearing that copy first:
/// when asked (new local channels; the plugin page's Refresh guide now), and when any active Dispatcharr guide source
/// has changed, at most once an hour.
/// </summary>
public sealed class GuideRefresher(
    DispatcharrClient dispatcharr,
    MediaBrowser.Common.Configuration.IConfigurationManager configuration,
    ITaskManager tasks,
    ILogger<GuideRefresher> logger) : BackgroundService
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AutomaticGap = TimeSpan.FromMinutes(60);
    private readonly object _lock = new();
    private DateTime? _due;
    private DateTime? _followUp;
    private string _lastSeen = string.Empty;
    private DateTime _lastRefresh = DateTime.MinValue;

    private static Configuration.PluginConfiguration Config => Plugin.Instance?.Configuration ?? new Configuration.PluginConfiguration();

    /// <summary>Gets when Stingray last refreshed Jellyfin's guide, and why.</summary>
    public string LastResult { get; private set; } = string.Empty;

    /// <summary>
    /// Refreshes the guide in a few minutes, once Dispatcharr has read the new programmes (it does so in the
    /// background), and again later for a slow read. Requests close together share the same refreshes.
    /// </summary>
    public void RequestSoon()
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            _due ??= now.AddMinutes(4);
            _followUp = now.AddMinutes(15);
        }
    }

    /// <summary>Refreshes the guide now, with a fresh download of every guide.</summary>
    /// <returns>Whether a refresh was started (false while one is already running).</returns>
    public async Task<bool> RefreshNowAsync()
    {
        return await RunAsync("asked on the plugin page").ConfigureAwait(false);
    }

    /// <summary>Deletes Jellyfin's downloaded copies of XMLTV guides, so the next refresh downloads them afresh.</summary>
    public void ForgetDownloadedGuides()
    {
        try
        {
            var folder = System.IO.Path.Join(configuration.CommonApplicationPaths.CachePath, "xmltv");
            foreach (var provider in configuration.GetConfiguration<LiveTvOptions>("livetv").ListingProviders ?? [])
            {
                if (!string.Equals(provider.Type, "xmltv", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(provider.Id))
                {
                    continue;
                }

                var copy = System.IO.Path.Join(folder, provider.Id + ".xml");
                if (System.IO.File.Exists(copy))
                {
                    System.IO.File.Delete(copy);
                }
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Stingray: couldn't clear Jellyfin's downloaded guide; the refresh may use an older copy");
        }
    }

    /// <summary>A fingerprint of the active guide sources' last updates: it changes when any of them is updated.</summary>
    /// <param name="sources">Dispatcharr's guide sources.</param>
    /// <returns>The fingerprint.</returns>
    public static string Fingerprint(System.Collections.Generic.IEnumerable<JsonElement> sources)
    {
        var parts = sources
            .Where(s => s.TryGetProperty("is_active", out var a) && a.ValueKind == JsonValueKind.True)
            .Where(s => !(s.TryGetProperty("source_type", out var t) && t.GetString() == "dummy"))
            .Select(s => $"{(s.TryGetProperty("id", out var id) ? id.ToString() : string.Empty)}={(s.TryGetProperty("updated_at", out var u) ? u.ToString() : string.Empty)}")
            .OrderBy(p => p, StringComparer.Ordinal);
        return string.Join(';', parts);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        var nextCheck = DateTime.UtcNow.AddMinutes(1);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                var now = DateTime.UtcNow;
                if (now >= nextCheck)
                {
                    nextCheck = now + CheckEvery;
                    await CheckSourcesAsync(stoppingToken).ConfigureAwait(false);
                }

                string? reason = null;
                lock (_lock)
                {
                    if (_due is { } due && now >= due)
                    {
                        _due = null;
                        reason = "new channels or programmes in Dispatcharr";
                    }
                    else if (_due is null && _followUp is { } follow && now >= follow)
                    {
                        _followUp = null;
                        reason = "new channels or programmes in Dispatcharr (second look)";
                    }
                }

                if (reason is not null)
                {
                    await RunAsync(reason).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Stingray: guide refresh check failed");
            }
        }
    }

    private async Task CheckSourcesAsync(CancellationToken ct)
    {
        if (!Config.GuideFollowDispatcharr || !dispatcharr.IsConfigured)
        {
            return;
        }

        var fingerprint = Fingerprint(await dispatcharr.GetAllAsync("/api/epg/sources/", ct).ConfigureAwait(false));
        if (_lastSeen.Length == 0)
        {
            _lastSeen = fingerprint; // the first look after starting only notes where things stand
            return;
        }

        if (fingerprint == _lastSeen)
        {
            return;
        }

        if (DateTime.UtcNow - _lastRefresh < AutomaticGap)
        {
            return; // looked at again after the gap: the change is still there to be seen
        }

        _lastSeen = fingerprint;
        lock (_lock)
        {
            _due ??= DateTime.UtcNow.AddMinutes(4);
        }
    }

    private async Task<bool> RunAsync(string reason)
    {
        var refresh = tasks.ScheduledTasks.FirstOrDefault(t => string.Equals(t.ScheduledTask.Key, "RefreshGuide", StringComparison.OrdinalIgnoreCase));
        if (refresh is null || refresh.State != TaskState.Idle)
        {
            return false;
        }

        ForgetDownloadedGuides();
        _lastRefresh = DateTime.UtcNow;
        LastResult = $"{DateTime.UtcNow:u}: {reason}";
        logger.LogInformation("Stingray: refreshing Jellyfin's guide ({Reason})", reason);
        await tasks.Execute(refresh, new TaskOptions()).ConfigureAwait(false);
        return true;
    }
}
