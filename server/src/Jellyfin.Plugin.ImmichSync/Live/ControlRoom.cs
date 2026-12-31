using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.LiveTv;
using Microsoft.Extensions.Logging;
using static Jellyfin.Plugin.ImmichSync.Live.ControlRoomRules;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// The control room (Stingray Web, administrators): every moving part of the TV system on one page, each as a tile
/// that says how it is (see <see cref="ControlRoomRules"/>), what needs attention, and a few safe actions. It reads
/// Jellyfin, Stingray Server's own services, Dispatcharr (provider playlists, guide sources, plugins) and the linked
/// services; Dispatcharr plugins are asked for their status at most every five minutes.
/// </summary>
public sealed class ControlRoom(
    DispatcharrClient dispatcharr,
    GuideRefresher guide,
    GuideCheck guideCheck,
    WatcherAlerts watcherAlerts,
    NightPlan nightPlan,
    EpisodeGuard episodeGuard,
    ReminderService reminders,
    Updates.UpdateService updates,
    Seerr.SeerrClient seerr,
    Wizarr.WizarrClient wizarr,
    IServerApplicationHost host,
    IConfigurationManager configuration,
    ISessionManager sessions,
    IHttpClientFactory httpClientFactory,
    ILogger<ControlRoom> logger)
{
    private static readonly TimeSpan PluginStatusFor = TimeSpan.FromMinutes(5);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, (DateTime At, string Status, string Message)> _pluginStatus = new(StringComparer.Ordinal);

    // The Dispatcharr plugins the control room knows: name, what it's for, and the action that reports its state
    private static readonly (string Key, string Name, string About, string? StatusAction)[] KnownPlugins =
    [
        ("stingray_lineup", "Stingray Line-up", "networks, numbers, guides and copies", null),
        ("stingray_events", "Stingray Events", "guide entries for event channels", null),
        ("iptv_checker", "IPTV Checker", "tests every copy at night", "view_status"),
        ("epg-janitor", "EPG Janitor", "heals empty guides, watches guide sources", null),
        ("guide_watchdog", "Guide Watchdog", "warns about stale guide sources", "status"),
        ("stream_guard", "Stream Guard", "warns when a channel's content changes", "show_report"),
        ("title_swapper", "Title Swapper", "puts sports matchups in the guide", null),
        ("reservoarr", "reservoarr", "buffer for streams that stall", null),
        ("underfed", "Underfed", "moves channels off starving sources", "status"),
        ("could-not-dispatch", "Could Not Dispatch", "a card when every stream fails", null),
        ("logo_finder", "Logo Finder", "channel logos", null),
    ];

    /// <summary>Everything, gathered now.</summary>
    /// <param name="ct">Cancellation.</param>
    /// <returns>Tiles, attention list and when.</returns>
    public async Task<object> GetAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var tiles = new List<Tile>();
        tiles.AddRange(HomeServer(now));
        tiles.AddRange(StingrayParts(now));
        if (dispatcharr.IsConfigured)
        {
            tiles.AddRange(await DispatcharrAsync(now, ct).ConfigureAwait(false));
        }
        else
        {
            tiles.Add(new Tile("dispatcharr", "TV service", "Dispatcharr", Off, "Not linked (plugin page, Live TV tab)", [], []));
        }

        tiles.AddRange(await LinkedAsync(ct).ConfigureAwait(false));
        var attention = Attention(tiles);
        return new
        {
            Time = now,
            Overall = Worst(tiles.Select(t => t.Level)),
            Attention = attention.Select(t => new { t.Key, t.Name, t.Level, t.Summary }),
            Tiles = tiles
        };
    }

    /// <summary>Runs one of the tiles' actions.</summary>
    /// <param name="id">Action id.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>What happened, in words.</returns>
    public async Task<string> ActionAsync(string id, CancellationToken ct)
    {
        switch (id)
        {
            case "refresh-guide":
                return await guide.RefreshNowAsync().ConfigureAwait(false) ? "Refreshing Jellyfin's guide now." : "A guide refresh is already running.";
            case "sort-copies":
                return await RunPluginAsync("stingray_lineup", "sort_copies", ct).ConfigureAwait(false);
            case "lineup-preview":
                return await RunPluginAsync("stingray_lineup", "preview", ct).ConfigureAwait(false);
            case "streamguard-check":
                Forget("stream_guard");
                return await RunPluginAsync("stream_guard", "check_now", ct).ConfigureAwait(false);
            case "watchdog-check":
                Forget("guide_watchdog");
                return await RunPluginAsync("guide_watchdog", "check_now", ct).ConfigureAwait(false);
            case "iptv-results":
                return await RunPluginAsync("iptv_checker", "view_status", ct).ConfigureAwait(false);
            case "underfed-status":
                return await RunPluginAsync("underfed", "status", ct).ConfigureAwait(false);
            default:
                return "Unknown action.";
        }
    }

    // ---- Jellyfin and the recordings folder ------------------------------------------------------------------

    private IEnumerable<Tile> HomeServer(DateTime now)
    {
        var details = new List<string> { $"Jellyfin {host.ApplicationVersionString}" };
        var level = Ok;
        var summary = "Running";
        if (host.HasPendingRestart)
        {
            level = Warn;
            summary = "Waiting to restart to finish an update";
        }

        var watching = sessions.Sessions.Count(s => s.NowPlayingItem is not null && now - s.LastActivityDate.ToUniversalTime() < TimeSpan.FromMinutes(5));
        details.Add(watching == 0 ? "Nobody watching" : $"{watching} watching now");
        yield return new Tile("jellyfin", "Home server", "Jellyfin", level, summary, details, []);

        var path = (configuration.GetConfiguration("livetv") as LiveTvOptions)?.RecordingPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            path = Path.Combine(configuration.CommonApplicationPaths.DataPath, "livetv", "recordings");
        }

        string diskLevel = Ok, diskSummary = "Unknown";
        try
        {
            var drive = new DriveInfo(Path.GetFullPath(path));
            var freeGb = drive.AvailableFreeSpace / 1073741824d;
            var lowGb = Math.Max(1, Plugin.Instance?.Configuration.DvrLowSpaceGb ?? 50);
            diskSummary = $"{freeGb:0} GB free of {drive.TotalSize / 1073741824d:0} GB";
            diskLevel = freeGb < lowGb ? Problem : freeGb < lowGb * 2 ? Warn : Ok;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            diskLevel = Warn;
        }

        yield return new Tile("recordings", "Home server", "Recordings folder", diskLevel, diskSummary, [], []);
    }

    // ---- Stingray Server's own services ----------------------------------------------------------------------

    private IEnumerable<Tile> StingrayParts(DateTime now)
    {
        var config = Plugin.Instance?.Configuration;
        var server = Plugin.Instance?.Version;
        var newest = updates.Latest?.Server;
        var behind = server is not null && newest is not null && newest > server;
        yield return new Tile(
            "stingray-server",
            "Stingray",
            "Stingray Server",
            behind ? Warn : Ok,
            behind ? $"{newest!.ToString(3)} is out (this is {server!.ToString(3)})" : $"Up to date ({server?.ToString(3)})",
            updates.Latest?.App is { } app ? [$"Newest TV app: {app.ToString(3)}"] : [],
            []);

        var guideDetails = new List<string>();
        if (!string.IsNullOrWhiteSpace(guide.LastResult))
        {
            guideDetails.Add("Last refresh: " + guide.LastResult);
        }

        if (!string.IsNullOrWhiteSpace(guide.HookStatus))
        {
            guideDetails.Add(guide.HookStatus);
        }

        var hookBroken = guide.HookStatus.StartsWith("Couldn't", StringComparison.Ordinal);
        yield return new Tile(
            "guide-sync",
            "Stingray",
            "Guide sync",
            config?.GuideFollowDispatcharr == false ? Off : hookBroken ? Warn : Ok,
            config?.GuideFollowDispatcharr == false ? "Off: Jellyfin refreshes its guide on its own schedule" : "Jellyfin's guide follows Dispatcharr",
            guideDetails,
            ["refresh-guide"]);

        var reports = guideCheck.Available ? guideCheck.Reports().Count : 0;
        yield return new Tile(
            "guide-check",
            "Stingray",
            "Wrong guide? reports",
            !guideCheck.Available ? Off : reports > 0 ? Warn : Ok,
            !guideCheck.Available ? "Needs the Dispatcharr link" : reports == 0 ? "None waiting" : $"{reports} channel{(reports == 1 ? string.Empty : "s")} reported: open Guide check",
            [],
            []);

        var alerts = watcherAlerts.Open();
        yield return new Tile(
            "watcher-alerts",
            "Stingray",
            "Alerts from Dispatcharr",
            !WatcherAlerts.Enabled ? Off : alerts.Count > 0 ? Warn : Ok,
            !WatcherAlerts.Enabled ? "Off (plugin page, Dispatcharr section)" : alerts.Count == 0 ? "None in the last day" : $"{alerts.Count} in the last day",
            alerts.Take(3).Select(a => $"{a.Source}: {a.Text}").ToList(),
            []);

        var night = nightPlan.Last;
        var nightDetails = new List<string>();
        if (!string.IsNullOrWhiteSpace(nightPlan.Status))
        {
            nightDetails.Add(nightPlan.Status);
        }

        if (night is not null)
        {
            nightDetails.Add($"Last summary {Ago(night.At, now)}:");
            nightDetails.AddRange(night.Details);
        }

        yield return new Tile(
            "night-plan",
            "Stingray",
            "Night plan",
            !NightPlan.Enabled ? Off : night is not null && now - night.At > TimeSpan.FromHours(36) ? Warn : Ok,
            !NightPlan.Enabled ? "Off (plugin page, Dispatcharr section)" : night is null ? "Waiting for the first night" : night.Summary,
            nightDetails,
            []);

        var wishlistPeople = reminders.WishlistPeople();
        yield return new Tile(
            "wishlists",
            "Stingray",
            "Wishlists",
            WishlistRecorder.Enabled ? Ok : Off,
            !WishlistRecorder.Enabled ? "Off (plugin page, Live TV tab)"
                : wishlistPeople.Count == 0 ? "On; nobody has made one yet"
                : $"{wishlistPeople.Sum(p => p.Rules.Count)} Wishlist{(wishlistPeople.Sum(p => p.Rules.Count) == 1 ? string.Empty : "s")} from {wishlistPeople.Count} {(wishlistPeople.Count == 1 ? "person" : "people")}",
            [],
            []);

        yield return new Tile(
            "episode-guard",
            "Stingray",
            "Episode guard",
            config?.EpisodeGuardEnabled == false ? Off : Ok,
            config?.EpisodeGuardEnabled == false ? "Off" : "Records each episode once",
            string.IsNullOrWhiteSpace(episodeGuard.LastResult) ? [] : [episodeGuard.LastResult],
            []);
    }

    // ---- Dispatcharr: the service, provider playlists, guide sources, plugins --------------------------------

    private async Task<List<Tile>> DispatcharrAsync(DateTime now, CancellationToken ct)
    {
        var tiles = new List<Tile>();
        var status = await dispatcharr.GetStatusAsync(ct).ConfigureAwait(false);
        if (status is null)
        {
            tiles.Add(new Tile("dispatcharr", "TV service", "Dispatcharr", Problem, "Not answering: live channels may not start", ["Check it's running, and the address and API key on the plugin page."], []));
            return tiles;
        }

        tiles.Add(new Tile(
            "dispatcharr",
            "TV service",
            "Dispatcharr",
            status.Limit is { } limit && status.InUse >= limit ? Warn : Ok,
            status.Limit is { } l ? $"{status.InUse} of {l} streams in use" : $"{status.InUse} stream(s) in use",
            status.Names.Values.Take(4).Select(n => "Playing: " + n).ToList(),
            []));

        try
        {
            // Provider playlists: refresh state and, for Xtream accounts, when the subscription ends
            foreach (var a in await dispatcharr.GetAllAsync("/api/m3u/accounts/", ct).ConfigureAwait(false))
            {
                var active = a.TryGetProperty("is_active", out var ia) && ia.ValueKind == JsonValueKind.True;
                // Dispatcharr's own locked "custom" account holds streams added by hand and has no playlist to fetch
                var builtIn = a.TryGetProperty("locked", out var lk) && lk.ValueKind == JsonValueKind.True;
                if (!active || builtIn)
                {
                    continue;
                }

                var name = Text(a, "name");
                var updated = Date(Text(a, "updated_at"));
                var level = Source(true, Text(a, "status"), updated, now, 30);
                var (expLevel, expText) = Expiry(Date(Text(a, "exp_date")), now);
                var details = new List<string> { $"Refreshed {Ago(updated, now)}" };
                if (expText.Length > 0)
                {
                    details.Add("Subscription " + expText);
                }

                if (level == Problem)
                {
                    details.Add(Text(a, "last_message"));
                }

                tiles.Add(new Tile(
                    "m3u-" + Text(a, "id"),
                    "TV service",
                    "Provider playlist: " + name,
                    Worst([level, expLevel]),
                    level == Problem ? "Last refresh failed" : expLevel != Ok ? "Subscription " + expText : $"Refreshed {Ago(updated, now)}",
                    details,
                    []));
            }

            // Guide sources (Schedules Direct, the provider's guide, US locals, Stingray Events, Teamarr...)
            var teamarrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in await dispatcharr.GetAllAsync("/api/epg/sources/", ct).ConfigureAwait(false))
            {
                // Teamarr is found through its guide feed in Dispatcharr (.../api/v1/epg/xmltv): nothing to set up
                if (System.Text.RegularExpressions.Regex.Match(Text(s, "url"), "^(https?://[^/]+)/api/v1/epg/") is { Success: true } tm)
                {
                    teamarrs.Add(tm.Groups[1].Value);
                }

                var type = Text(s, "source_type");
                if (type == "dummy")
                {
                    continue;
                }

                var active = s.TryGetProperty("is_active", out var ia) && ia.ValueKind == JsonValueKind.True;
                if (!active)
                {
                    continue;
                }

                var name = Text(s, "name");
                var updated = Date(Text(s, "updated_at"));
                var stale = type == "schedules_direct" ? 72 : 30;
                var level = Source(true, Text(s, "status"), updated, now, stale);
                var message = Text(s, "last_message");
                tiles.Add(new Tile(
                    "epg-" + Text(s, "id"),
                    "Guide sources",
                    type == "schedules_direct" ? "Schedules Direct" : name,
                    level,
                    level == Problem ? "Last refresh failed" : $"Refreshed {Ago(updated, now)}",
                    string.IsNullOrWhiteSpace(message) ? [] : [message.Length > 160 ? message[..157] + "..." : message],
                    []));
            }

            foreach (var teamarr in teamarrs)
            {
                tiles.Add(await TeamarrTileAsync(teamarr, now, ct).ConfigureAwait(false));
            }

            tiles.AddRange(await PluginsAsync(now, ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogInformation("Stingray: control room couldn't read Dispatcharr: {Message}", ex.Message);
            tiles.Add(new Tile("dispatcharr-read", "TV service", "Dispatcharr details", Warn, "Couldn't read Dispatcharr's details", [ex.Message], []));
        }

        return tiles;
    }

    private async Task<List<Tile>> PluginsAsync(DateTime now, CancellationToken ct)
    {
        var tiles = new List<Tile>();
        using var reply = await dispatcharr.SendJsonAsync(HttpMethod.Get, "/api/plugins/plugins/", null, ct).ConfigureAwait(false);
        var list = reply.RootElement.ValueKind == JsonValueKind.Array ? reply.RootElement
            : reply.RootElement.TryGetProperty("plugins", out var p) ? p : default;
        var installed = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (list.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in list.EnumerateArray())
            {
                if (x.TryGetProperty("key", out var k) && k.GetString() is { } key)
                {
                    installed[key] = x.Clone();
                }
            }
        }

        foreach (var (key, name, about, statusAction) in KnownPlugins)
        {
            if (!installed.TryGetValue(key, out var plugin))
            {
                continue;
            }

            var enabled = plugin.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True;
            var version = Text(plugin, "version");
            var details = new List<string> { $"{about} · {version}" };
            var level = enabled ? Ok : Off;
            var summary = enabled ? "On" : "Off";
            var actions = new List<string>();
            if (enabled && statusAction is not null)
            {
                var (st, message) = await PluginStatusAsync(key, statusAction, ct).ConfigureAwait(false);
                var lines = Lines(message, 5);
                details.AddRange(lines);
                summary = lines.FirstOrDefault() ?? summary;
                if (string.Equals(st, "warning", StringComparison.OrdinalIgnoreCase))
                {
                    level = Warn;
                }
                else if (string.Equals(st, "error", StringComparison.OrdinalIgnoreCase))
                {
                    level = Problem;
                }

                // Guide Watchdog lists open problems as "Open: ..."
                if (key == "guide_watchdog" && lines.FirstOrDefault(l => l.StartsWith("Open:", StringComparison.OrdinalIgnoreCase)) is { } open && !open.Contains("none", StringComparison.OrdinalIgnoreCase))
                {
                    level = Warn;
                }
            }

            switch (key)
            {
                case "stingray_lineup":
                    actions.AddRange(["lineup-preview", "sort-copies"]);
                    break;
                case "stream_guard":
                    actions.Add("streamguard-check");
                    break;
                case "guide_watchdog":
                    actions.Add("watchdog-check");
                    break;
                case "iptv_checker":
                    actions.Add("iptv-results");
                    break;
                case "underfed":
                    actions.Add("underfed-status");
                    break;
            }

            tiles.Add(new Tile("plugin-" + key, "Dispatcharr plugins", name, level, summary, details, enabled ? actions : []));
        }

        return tiles;
    }

    private async Task<(string Status, string Message)> PluginStatusAsync(string key, string action, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_pluginStatus.TryGetValue(key, out var cached) && DateTime.UtcNow - cached.At < PluginStatusFor)
            {
                return (cached.Status, cached.Message);
            }
        }
        finally
        {
            _gate.Release();
        }

        var (status, message) = await RunPluginRawAsync(key, action, ct).ConfigureAwait(false);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _pluginStatus[key] = (DateTime.UtcNow, status, message);
        }
        finally
        {
            _gate.Release();
        }

        return (status, message);
    }

    private void Forget(string key)
    {
        _gate.Wait();
        try
        {
            _pluginStatus.Remove(key);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<string> RunPluginAsync(string key, string action, CancellationToken ct)
    {
        if (!dispatcharr.IsConfigured)
        {
            return "Dispatcharr isn't linked.";
        }

        var (_, message) = await RunPluginRawAsync(key, action, ct).ConfigureAwait(false);
        return message;
    }

    private async Task<(string Status, string Message)> RunPluginRawAsync(string key, string action, CancellationToken ct)
    {
        try
        {
            using var reply = await dispatcharr.SendJsonAsync(HttpMethod.Post, $"/api/plugins/plugins/{key}/run/", new { action, @params = new { } }, ct, TimeSpan.FromMinutes(3)).ConfigureAwait(false);
            var root = reply.RootElement;
            var result = root.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.Object ? r : root;
            var status = Text(result, "status");
            var message = Text(result, "message");
            if (message.Length == 0)
            {
                message = Text(root, "error");
            }

            return (status, message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ("error", "Couldn't run it: " + ex.Message);
        }
    }

    // ---- Seerr and Wizarr ------------------------------------------------------------------------------------

    private async Task<List<Tile>> LinkedAsync(CancellationToken ct)
    {
        var tiles = new List<Tile>();
        if (seerr.IsConfigured)
        {
            var ok = false;
            try
            {
                ok = (await seerr.GetAsync("/status", null, ct).ConfigureAwait(false)).Ok;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ok = false;
            }

            tiles.Add(new Tile("seerr", "Linked services", "Seerr (requests)", ok ? Ok : Problem, ok ? "Answering" : "Not answering: requests won't work", [], []));
        }
        else
        {
            tiles.Add(new Tile("seerr", "Linked services", "Seerr (requests)", Off, "Not linked", [], []));
        }

        if (wizarr.IsConfigured)
        {
            int? people = null;
            try
            {
                people = (await wizarr.UsersAsync(ct).ConfigureAwait(false)).Count;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                people = null;
            }

            tiles.Add(new Tile("wizarr", "Linked services", "Wizarr (invitations)", people is null ? Problem : Ok, people is null ? "Not answering: invitations won't work" : $"Answering · {people} account(s)", [], []));
        }
        else
        {
            tiles.Add(new Tile("wizarr", "Linked services", "Wizarr (invitations)", Off, "Not linked", [], []));
        }

        return tiles;
    }

    private async Task<Tile> TeamarrTileAsync(string baseUrl, DateTime now, CancellationToken ct)
    {
        try
        {
            using var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(8);
            using var response = await client.GetAsync(baseUrl + "/api/v1/stats/homepage", ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            return Teamarr(doc.RootElement, now);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return new Tile("teamarr", "Guide sources", "Teamarr (sports game channels)", Problem,
                "Not answering: game channels won't update", [ex.Message], []);
        }
    }

    private static string Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString() ?? string.Empty, JsonValueKind.Null or JsonValueKind.Undefined => string.Empty, _ => v.ToString() }
            : string.Empty;
}
