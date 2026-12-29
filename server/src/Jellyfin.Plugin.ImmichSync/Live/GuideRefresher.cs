using System;
using System.Linq;
using System.Net.Http;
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
/// when asked (new local channels; the plugin page's Refresh guide now); when any active Dispatcharr guide source has
/// changed or the line-up has (channels added, removed, renumbered, renamed, regrouped), looked at every five minutes;
/// and when Dispatcharr says it refreshed its guide or playlist (a webhook it keeps in Dispatcharr's Connect settings,
/// if allowed). Automatic refreshes keep at least fifteen minutes apart.
/// </summary>
public sealed class GuideRefresher(
    DispatcharrClient dispatcharr,
    MediaBrowser.Common.Configuration.IConfigurationManager configuration,
    ITaskManager tasks,
    ILogger<GuideRefresher> logger) : BackgroundService
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AutomaticGap = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan HookCheckEvery = TimeSpan.FromMinutes(30);
    private readonly object _lock = new();
    private DateTime? _due;
    private DateTime? _followUp;
    private string _dueReason = string.Empty;
    private string _lastSeen = string.Empty;
    private System.Collections.Generic.Dictionary<int, DispatcharrSync.Entry>? _lastLineup;
    private DateTime _lastRefresh = DateTime.MinValue;
    private DateTime _nextHookCheck = DateTime.MinValue;
    private string _hookState = string.Empty;
    private string _hookSettings = string.Empty;

    /// <summary>Gets what the Dispatcharr webhook is doing, for the plugin page.</summary>
    public string HookStatus { get; private set; } = string.Empty;

    /// <summary>
    /// Dispatcharr says it refreshed its guide or playlist (its Connect webhook): refresh Jellyfin's guide shortly,
    /// keeping to the gap between automatic refreshes.
    /// </summary>
    /// <param name="what">What Dispatcharr did, for the log.</param>
    public void HeardFromDispatcharr(string what)
    {
        if (!Config.GuideFollowDispatcharr)
        {
            return;
        }

        Schedule(DateTime.UtcNow.AddMinutes(2), "Dispatcharr " + what);
        logger.LogInformation("Stingray: Dispatcharr says it {What}", what);
    }

    private void Schedule(DateTime at, string reason)
    {
        lock (_lock)
        {
            var earliest = _lastRefresh + AutomaticGap;
            var when = at > earliest ? at : earliest;
            if (_due is null || when < _due)
            {
                _due = when;
            }

            if (!_dueReason.Contains(reason, StringComparison.Ordinal))
            {
                _dueReason = _dueReason.Length == 0 ? reason : _dueReason + "; " + reason;
            }
        }
    }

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

                var settings = $"{Config.GuideFollowDispatcharr}|{Config.DispatcharrPushChanges}|{Config.DispatcharrReachesServerAt}|{Config.DispatcharrUrl}";
                if (settings != _hookSettings)
                {
                    _hookSettings = settings;
                    _nextHookCheck = DateTime.MinValue; // settings saved: put the webhook right now
                }

                if (now >= _nextHookCheck)
                {
                    _nextHookCheck = now + HookCheckEvery;
                    await KeepHookAsync(stoppingToken).ConfigureAwait(false);
                }

                string? reason = null;
                lock (_lock)
                {
                    if (_due is { } due && now >= due)
                    {
                        _due = null;
                        reason = _dueReason.Length > 0 ? _dueReason : "new channels or programmes in Dispatcharr";
                        _dueReason = string.Empty;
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
        var lineup = DispatcharrSync.Lineup(
            await dispatcharr.GetAllAsync("/api/channels/channels/", ct).ConfigureAwait(false),
            await dispatcharr.GetAllAsync("/api/channels/profiles/", ct).ConfigureAwait(false));
        if (_lastSeen.Length == 0 || _lastLineup is null)
        {
            // The first look after starting only notes where things stand
            _lastSeen = fingerprint;
            _lastLineup = lineup;
            return;
        }

        var changes = DispatcharrSync.Describe(_lastLineup, lineup);
        if (changes.Length > 0)
        {
            _lastLineup = lineup;
            Schedule(DateTime.UtcNow.AddMinutes(2), "line-up changed: " + changes);
        }

        if (fingerprint != _lastSeen)
        {
            _lastSeen = fingerprint;
            Schedule(DateTime.UtcNow.AddMinutes(4), "Dispatcharr's guide changed");
        }
    }

    /// <summary>
    /// Keeps the webhook in Dispatcharr's Connect settings that tells Stingray Server when Dispatcharr refreshed its
    /// guide or playlist: there, pointing here, when the setting is on; gone when it's off.
    /// </summary>
    private async Task KeepHookAsync(CancellationToken ct)
    {
        var config = Config;
        var want = config.GuideFollowDispatcharr && config.DispatcharrPushChanges && dispatcharr.IsConfigured;
        try
        {
            if (!dispatcharr.IsConfigured)
            {
                HookStatus = string.Empty;
                return;
            }

            var existing = (await dispatcharr.GetAllAsync("/api/connect/integrations/", ct).ConfigureAwait(false))
                .Where(i => i.TryGetProperty("name", out var n) && n.GetString() == DispatcharrSync.HookName)
                .ToList();
            if (!want)
            {
                foreach (var old in existing)
                {
                    using var gone = await dispatcharr.SendJsonAsync(HttpMethod.Delete, $"/api/connect/integrations/{old.GetProperty("id").GetInt32()}/", null, ct).ConfigureAwait(false);
                }

                HookStatus = existing.Count > 0 ? "Removed the webhook from Dispatcharr." : string.Empty;
                _hookState = string.Empty;
                return;
            }

            if (string.IsNullOrEmpty(config.DispatcharrHookSecret))
            {
                config.DispatcharrHookSecret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
                Plugin.Instance!.SaveConfiguration();
            }

            var url = HookUrl(config);
            if (url is null)
            {
                HookStatus = "Couldn't work out an address Dispatcharr can reach this server at: fill in the box below.";
                return;
            }

            var state = url + "|" + config.DispatcharrHookSecret;
            var body = new
            {
                name = DispatcharrSync.HookName,
                type = "webhook",
                enabled = true,
                config = new { url, headers = new System.Collections.Generic.Dictionary<string, string> { [DispatcharrSync.HookHeader] = config.DispatcharrHookSecret } },
            };
            int id;
            if (existing.Count == 0)
            {
                using var made = await dispatcharr.SendJsonAsync(HttpMethod.Post, "/api/connect/integrations/", body, ct).ConfigureAwait(false);
                id = made.RootElement.GetProperty("id").GetInt32();
            }
            else
            {
                id = existing[0].GetProperty("id").GetInt32();
                if (state != _hookState)
                {
                    using var changed = await dispatcharr.SendJsonAsync(HttpMethod.Put, $"/api/connect/integrations/{id}/", body, ct).ConfigureAwait(false);
                }
            }

            var have = existing.Count == 0 ? [] : existing[0].TryGetProperty("subscriptions", out var subs) && subs.ValueKind == JsonValueKind.Array
                ? subs.EnumerateArray().Select(s => s.TryGetProperty("event", out var ev) ? ev.GetString() ?? string.Empty : string.Empty).ToList()
                : new System.Collections.Generic.List<string>();
            foreach (var ev in DispatcharrSync.HookEvents.Where(e => !have.Contains(e)))
            {
                using var sub = await dispatcharr.SendJsonAsync(HttpMethod.Post, "/api/connect/subscriptions/", new { @event = ev, enabled = true, integration = id }, ct).ConfigureAwait(false);
            }

            _hookState = state;
            HookStatus = $"Dispatcharr tells this server when it refreshes its guide or playlist (webhook to {url}).";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            HookStatus = "Couldn't set up the webhook in Dispatcharr: " + ex.Message;
            logger.LogWarning("Stingray: couldn't keep the Dispatcharr webhook: {Message}", ex.Message);
        }
    }

    /// <summary>The address Dispatcharr's Guide Watchdog posts alerts to (json:// for http, jsons:// for https), with the
    /// webhook's secret; null when no address facing Dispatcharr is known.</summary>
    /// <returns>The address, or null.</returns>
    public string? AlertUrl()
    {
        var config = Plugin.Instance?.Configuration;
        if (config is null)
        {
            return null;
        }

        if (string.IsNullOrEmpty(config.DispatcharrHookSecret))
        {
            config.DispatcharrHookSecret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
            Plugin.Instance!.SaveConfiguration();
        }

        var hook = HookUrl(config);
        if (hook is null)
        {
            return null;
        }

        var url = hook.Replace("/Stingray/Dispatcharr/Hook", "/Stingray/Dispatcharr/Alert", StringComparison.OrdinalIgnoreCase) + "?key=" + config.DispatcharrHookSecret;
        return url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "jsons://" + url[8..]
            : url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "json://" + url[7..] : url;
    }

    /// <summary>The address Dispatcharr calls: the one given, else this server's address facing Dispatcharr.</summary>
    private string? HookUrl(Configuration.PluginConfiguration config)
    {
        var given = (config.DispatcharrReachesServerAt ?? string.Empty).Trim().TrimEnd('/');
        string? root = null;
        if (given.Length > 0)
        {
            root = given.Contains("://", StringComparison.Ordinal) ? given : "http://" + given;
        }
        else
        {
            System.Net.IPAddress? target = null;
            try
            {
                var host = new Uri(DispatcharrClient.Normalize(config.DispatcharrUrl)).Host;
                target = System.Net.IPAddress.TryParse(host, out var ip) ? ip
                    : System.Net.Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
            }
            catch (Exception ex) when (ex is System.Net.Sockets.SocketException or UriFormatException or ArgumentException)
            {
            }

            var locals = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(u => (u.Address, (System.Net.IPAddress?)u.IPv4Mask));
            var mine = DispatcharrSync.AddressFacing(target, locals);
            if (mine is null)
            {
                return null;
            }

            var network = configuration.GetConfiguration<MediaBrowser.Common.Net.NetworkConfiguration>("network");
            var port = network.InternalHttpPort;
            var basePath = (network.BaseUrl ?? string.Empty).Trim().Trim('/');
            root = $"http://{mine}:{(port > 0 ? port : 8096)}" + (basePath.Length > 0 ? "/" + basePath : string.Empty);
        }

        return root + "/Stingray/Dispatcharr/Hook";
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
