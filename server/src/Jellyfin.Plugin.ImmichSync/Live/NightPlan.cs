using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// The night plan (off unless the administrator ticks it): the nightly jobs in order. IPTV Checker keeps its own
/// window (it resumes where it stopped from one night to the next); while it runs, Stingray Server stops it if viewers
/// and recordings leave no spare provider line (see <see cref="NightPlanRules.TooBusy"/>). When the check ends,
/// Stingray Line-up sorts each channel's copies by the fresh results, Jellyfin's guide is refreshed, and a morning
/// summary goes to the control room and, as a notice, to administrators' TVs.
/// </summary>
public sealed class NightPlan(DispatcharrClient dispatcharr, GuideRefresher guide, IApplicationPaths paths, ILogger<NightPlan> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(2);
    private readonly string _file = Path.Combine(paths.PluginConfigurationsPath, "Stingray", "night-plan.json");
    private DateTime? _runningSince;
    private bool _stoppedEarly;
    private Report? _last;

    /// <summary>The morning summary of one night.</summary>
    /// <param name="At">When it was written (UTC).</param>
    /// <param name="Summary">One line.</param>
    /// <param name="Details">The details.</param>
    public sealed record Report(DateTime At, string Summary, List<string> Details);

    /// <summary>Gets a value indicating whether the administrator turned the night plan on.</summary>
    public static bool Enabled => Plugin.Instance?.Configuration.NightPlanEnabled == true;

    /// <summary>Gets what the night plan is doing now, in words.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>Gets the last morning summary, if any.</summary>
    public Report? Last => _last ??= Load();

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                if (Enabled && dispatcharr.IsConfigured)
                {
                    await PassAsync(stoppingToken).ConfigureAwait(false);
                }
                else
                {
                    Status = Enabled ? "Needs the Dispatcharr link." : string.Empty;
                }

                await Task.Delay(Tick, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task PassAsync(CancellationToken ct)
    {
        try
        {
            var (state, message) = await RunAsync("iptv_checker", "check_scheduler_status", ct).ConfigureAwait(false);
            if (state == "missing")
            {
                Status = "IPTV Checker isn't installed in Dispatcharr: nothing to run at night.";
                return;
            }

            var running = NightPlanRules.CheckRunning(message);
            if (running)
            {
                _runningSince ??= DateTime.UtcNow;
                var busy = await dispatcharr.GetStatusAsync(ct).ConfigureAwait(false);
                if (busy is not null && NightPlanRules.TooBusy(busy.Limit, busy.InUse))
                {
                    await RunAsync("iptv_checker", "cancel_check", ct).ConfigureAwait(false);
                    _stoppedEarly = true;
                    Status = $"Stopped tonight's copy check: {busy.InUse} of {busy.Limit} lines in use. It carries on tomorrow night.";
                    logger.LogInformation("Stingray: night plan stopped IPTV Checker ({InUse} of {Limit} lines in use)", busy.InUse, busy.Limit);
                }
                else
                {
                    Status = $"Copy check running since {_runningSince.Value.ToLocalTime():t}.";
                }

                return;
            }

            if (_runningSince is null)
            {
                Status = Last is { } l ? $"Waiting for tonight's copy check. Last night: {l.Summary}" : "Waiting for tonight's copy check.";
                return;
            }

            // The check has just ended (finished, its window closed, or stopped): the rest of the night, once
            _runningSince = null;
            await AfterCheckAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Status = "Couldn't reach Dispatcharr: " + ex.Message;
            logger.LogInformation("Stingray: night plan pass failed: {Message}", ex.Message);
        }
    }

    private async Task AfterCheckAsync(CancellationToken ct)
    {
        Status = "Sorting copies and refreshing the guide.";
        var (_, sort) = await RunAsync("stingray_lineup", "sort_copies", ct).ConfigureAwait(false);
        var refreshed = await guide.RefreshNowAsync().ConfigureAwait(false);
        var (_, checker) = await RunAsync("iptv_checker", "view_status", ct).ConfigureAwait(false);
        var (guardState, guard) = await RunAsync("stream_guard", "show_report", ct).ConfigureAwait(false);
        var (summary, details) = NightPlanRules.Summarise(checker, sort, refreshed, guardState, guard == "missing" ? null : guard, _stoppedEarly);
        _stoppedEarly = false;
        _last = new Report(DateTime.UtcNow, summary, details);
        Save(_last);
        Status = "Last night: " + summary;
        logger.LogInformation("Stingray: night plan done: {Summary}", summary);
    }

    // A Dispatcharr plugin action: its status and message ("missing" when the plugin isn't there)
    private async Task<(string Status, string Message)> RunAsync(string key, string action, CancellationToken ct)
    {
        try
        {
            using var reply = await dispatcharr.SendJsonAsync(HttpMethod.Post, $"/api/plugins/plugins/{key}/run/", new { action, @params = new { } }, ct, TimeSpan.FromMinutes(5)).ConfigureAwait(false);
            var root = reply.RootElement;
            var result = root.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.Object ? r : root;
            var status = result.TryGetProperty("status", out var s) ? s.GetString() ?? string.Empty : string.Empty;
            var message = result.TryGetProperty("message", out var m) ? m.GetString() ?? string.Empty : string.Empty;
            return (status, message);
        }
        catch (HttpRequestException ex) when (ex.Message.Contains(" answered 4", StringComparison.Ordinal))
        {
            // Not installed, or turned off
            return ("missing", "missing");
        }
    }

    private Report? Load()
    {
        try
        {
            return File.Exists(_file) ? JsonSerializer.Deserialize<Report>(File.ReadAllText(_file)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    private void Save(Report report)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(report));
        }
        catch (IOException ex)
        {
            logger.LogWarning("Stingray: couldn't save the night plan's summary: {Message}", ex.Message);
        }
    }
}
