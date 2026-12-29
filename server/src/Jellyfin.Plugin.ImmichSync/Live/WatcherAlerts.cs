using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// Alerts from Dispatcharr's watcher plugins, shown to administrators on their TVs (server notices). Guide Watchdog
/// posts to Stingray/Dispatcharr/Alert (Stingray Server puts that address in its Notification URLs); Stream Guard,
/// which can only send Telegram or email, is asked for its last report every half hour. Off unless the administrator
/// ticks it; each alert shows once and is forgotten after a day.
/// </summary>
public sealed class WatcherAlerts(DispatcharrClient dispatcharr, GuideRefresher guide, ILogger<WatcherAlerts> logger) : BackgroundService
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(1);
    private readonly ConcurrentDictionary<string, Alert> _open = new();
    private readonly SemaphoreSlim _wake = new(0, 1);

    /// <summary>One alert.</summary>
    /// <param name="Key">Stable key (same alert, same key).</param>
    /// <param name="Source">Which watcher.</param>
    /// <param name="Text">What it said.</param>
    /// <param name="At">When it arrived.</param>
    public sealed record Alert(string Key, string Source, string Text, DateTime At);

    /// <summary>Gets a value indicating whether the administrator wants the watchers' alerts on the TVs.</summary>
    public static bool Enabled => Plugin.Instance?.Configuration.DispatcharrAlertsToTvs == true;

    /// <summary>Gets what the last set-up pass did, for the plugin page.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>Notes an alert (repeats of the same one are kept once).</summary>
    /// <param name="source">Which watcher.</param>
    /// <param name="title">Its subject, if any.</param>
    /// <param name="body">Its text.</param>
    public void Add(string source, string? title, string? body)
    {
        var text = Clean(string.IsNullOrWhiteSpace(body) ? title : body);
        if (text.Length == 0)
        {
            return;
        }

        var key = source + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12].ToLowerInvariant();
        _open.TryAdd(key, new Alert(key, source, text, DateTime.UtcNow));
        foreach (var old in _open.Values.Where(a => DateTime.UtcNow - a.At > KeepFor).ToList())
        {
            _open.TryRemove(old.Key, out _);
        }
    }

    /// <summary>The alerts of the last day, newest first.</summary>
    /// <returns>Alerts.</returns>
    public IReadOnlyList<Alert> Open() =>
        _open.Values.Where(a => DateTime.UtcNow - a.At <= KeepFor).OrderByDescending(a => a.At).ToList();

    /// <summary>A watcher's text made fit for a notice: plain lines, at most 400 characters.</summary>
    /// <param name="text">Text.</param>
    /// <returns>Cleaned text.</returns>
    public static string Clean(string? text)
    {
        var lines = (text ?? string.Empty).Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n')
            .Select(l => l.Trim()).Where(l => l.Length > 0);
        var joined = string.Join(" · ", lines);
        return joined.Length > 400 ? joined[..397] + "..." : joined;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Saving the plugin page (ticking the box, say) sets things up straight away
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationChanged += OnSaved;
        }

        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                if (Enabled && dispatcharr.IsConfigured)
                {
                    await PassAsync(stoppingToken).ConfigureAwait(false);
                }

                await _wake.WaitAsync(TimeSpan.FromMinutes(30), stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (Plugin.Instance is { } p)
            {
                p.ConfigurationChanged -= OnSaved;
            }
        }
    }

    private void OnSaved(object? sender, MediaBrowser.Model.Plugins.BasePluginConfiguration e)
    {
        if (_wake.CurrentCount == 0)
        {
            try
            {
                _wake.Release();
            }
            catch (SemaphoreFullException)
            {
            }
        }
    }

    private async Task PassAsync(CancellationToken ct)
    {
        try
        {
            var plugins = await PluginsAsync(ct).ConfigureAwait(false);
            var notes = new List<string>();
            if (plugins.TryGetValue("guide_watchdog", out var watchdog))
            {
                notes.Add(await KeepWatchdogAsync(watchdog, ct).ConfigureAwait(false));
            }

            if (plugins.TryGetValue("stream_guard", out var streamGuard) && streamGuard.TryGetProperty("enabled", out var on) && on.ValueKind == JsonValueKind.True)
            {
                using var reply = await dispatcharr.SendJsonAsync(HttpMethod.Post, "/api/plugins/plugins/stream_guard/run/", new { action = "show_report", @params = new { } }, ct).ConfigureAwait(false);
                var result = reply.RootElement.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.Object ? r : reply.RootElement;
                var status = result.TryGetProperty("status", out var s) ? s.GetString() : null;
                var message = result.TryGetProperty("message", out var m) ? m.GetString() : null;
                if (string.Equals(status, "warning", StringComparison.OrdinalIgnoreCase))
                {
                    Add("Stream Guard", "Stream Guard", message);
                }

                notes.Add("Stream Guard's reports are read every half hour.");
            }

            Status = notes.Count == 0 ? "Neither Guide Watchdog nor Stream Guard is installed in Dispatcharr." : string.Join(" ", notes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Status = "Couldn't reach Dispatcharr's watcher plugins: " + ex.Message;
            logger.LogInformation("Stingray: watcher alerts pass failed: {Message}", ex.Message);
        }
    }

    // Guide Watchdog posts JSON ({ title, body }) to a json:// address; make sure ours is among its Notification URLs
    private async Task<string> KeepWatchdogAsync(JsonElement watchdog, CancellationToken ct)
    {
        var url = guide.AlertUrl();
        if (url is null)
        {
            return "Couldn't work out an address Dispatcharr can reach this server at (Dispatcharr section).";
        }

        var settings = watchdog.TryGetProperty("settings", out var st) && st.ValueKind == JsonValueKind.Object
            ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(st.GetRawText()) ?? []
            : [];
        var current = settings.TryGetValue("notify_urls", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? string.Empty : string.Empty;
        var others = current.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(u => !u.Contains("/Stingray/Dispatcharr/Alert", StringComparison.OrdinalIgnoreCase));
        var wanted = string.Join(' ', others.Append(url));
        if (wanted != current)
        {
            var merged = settings.ToDictionary(k => k.Key, k => (object?)k.Value);
            merged["notify_urls"] = wanted;
            using var _ = await dispatcharr.SendJsonAsync(HttpMethod.Post, "/api/plugins/plugins/guide_watchdog/settings/", new { settings = merged }, ct).ConfigureAwait(false);
            logger.LogInformation("Stingray: Guide Watchdog now sends its alerts to this server too");
        }

        return "Guide Watchdog sends its alerts here.";
    }

    private async Task<Dictionary<string, JsonElement>> PluginsAsync(CancellationToken ct)
    {
        using var reply = await dispatcharr.SendJsonAsync(HttpMethod.Get, "/api/plugins/plugins/", null, ct).ConfigureAwait(false);
        var list = reply.RootElement.ValueKind == JsonValueKind.Array ? reply.RootElement
            : reply.RootElement.TryGetProperty("plugins", out var p) ? p : default;
        var found = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        if (list.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in list.EnumerateArray())
            {
                if (x.TryGetProperty("key", out var k) && k.GetString() is { } key)
                {
                    found[key] = x.Clone();
                }
            }
        }

        return found;
    }
}
