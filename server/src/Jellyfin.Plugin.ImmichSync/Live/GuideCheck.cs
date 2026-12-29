using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// "Is this guide right?": viewers report a channel whose guide doesn't match what's on, and the administrator
/// compares a still from the stream with what each candidate guide says is on now, and picks one. The candidates and
/// the change come from the Stingray Line-up plugin in Dispatcharr (only it can read Dispatcharr's downloaded guides);
/// the still comes from Jellyfin's own ffmpeg. Reports are kept on disk.
/// </summary>
public sealed class GuideCheck
{
    private const string Plugin_ = "stingray_lineup";
    private readonly DispatcharrClient _dispatcharr;
    private readonly ILibraryManager _library;
    private readonly IMediaEncoder _encoder;
    private readonly GuideRefresher _guide;
    private readonly ILogger<GuideCheck> _logger;
    private readonly string _file;
    private readonly string _stills;
    private readonly object _lock = new();
    private Dictionary<string, Report> _reports;

    public GuideCheck(DispatcharrClient dispatcharr, ILibraryManager library, IMediaEncoder encoder, GuideRefresher guide, IApplicationPaths paths, ILogger<GuideCheck> logger)
    {
        _dispatcharr = dispatcharr;
        _library = library;
        _encoder = encoder;
        _guide = guide;
        _logger = logger;
        _file = Path.Combine(paths.PluginConfigurationsPath, "Stingray", "guide-reports.json");
        _stills = Path.Combine(paths.CachePath, "stingray-stills");
        _reports = Load();
    }

    /// <summary>One channel's reports.</summary>
    public sealed class Report
    {
        public int Count { get; set; }

        public DateTime Last { get; set; }

        public List<string> Users { get; set; } = [];
    }

    /// <summary>Gets a value indicating whether guide checks can work: Dispatcharr is linked.</summary>
    public bool Available => _dispatcharr.IsConfigured;

    /// <summary>A viewer says this channel's guide is wrong.</summary>
    public void AddReport(Guid channelId, string userName)
    {
        var key = channelId.ToString("N");
        lock (_lock)
        {
            if (!_reports.TryGetValue(key, out var r))
            {
                // Keep the list short: the oldest go first
                if (_reports.Count >= 200)
                {
                    _reports.Remove(_reports.OrderBy(kv => kv.Value.Last).First().Key);
                }

                _reports[key] = r = new Report();
            }

            r.Count++;
            r.Last = DateTime.UtcNow;
            if (!r.Users.Contains(userName, StringComparer.OrdinalIgnoreCase) && r.Users.Count < 10)
            {
                r.Users.Add(userName);
            }

            Save();
        }
    }

    /// <summary>The reported channels, most recent first, with their names and numbers.</summary>
    public List<object> Reports()
    {
        lock (_lock)
        {
            return _reports.OrderByDescending(kv => kv.Value.Last)
                .Select(kv => (Item: _library.GetItemById(Guid.Parse(kv.Key)) as LiveTvChannel, kv.Key, kv.Value))
                .Where(x => x.Item is not null)
                .Select(x => (object)new { ChannelId = x.Key, x.Item!.Name, x.Item.Number, x.Value.Count, x.Value.Last, x.Value.Users })
                .ToList();
        }
    }

    /// <summary>Forgets a channel's reports.</summary>
    public void Dismiss(Guid channelId)
    {
        lock (_lock)
        {
            if (_reports.Remove(channelId.ToString("N")))
            {
                Save();
            }
        }
    }

    /// <summary>The Dispatcharr channel behind a Jellyfin channel (its stream address), or null.</summary>
    public string? DispatcharrUuid(Guid channelId) =>
        _library.GetItemById(channelId) is LiveTvChannel ch ? DispatcharrClient.ChannelIdOf(ch.Path) : null;

    /// <summary>The candidate guides for a channel, as the Stingray Line-up plugin gives them.</summary>
    public async Task<JsonElement> CandidatesAsync(string uuid, CancellationToken ct) =>
        await RunAsync("guide_candidates", new { channel_uuid = uuid }, ct).ConfigureAwait(false);

    /// <summary>Gives the channel the chosen guide, then refreshes Jellyfin's guide shortly.</summary>
    public async Task<JsonElement> UseAsync(Guid channelId, string uuid, int guideId, CancellationToken ct)
    {
        var result = await RunAsync("set_guide", new { channel_uuid = uuid, epg_data_id = guideId }, ct).ConfigureAwait(false);
        if (result.TryGetProperty("status", out var s) && s.GetString() == "ok")
        {
            Dismiss(channelId);
            _guide.RequestSoon();
        }

        return result;
    }

    private async Task<JsonElement> RunAsync(string action, object parameters, CancellationToken ct)
    {
        try
        {
            using var doc = await _dispatcharr.SendJsonAsync(HttpMethod.Post, $"/api/plugins/plugins/{Plugin_}/run/", new { action, @params = parameters }, ct, TimeSpan.FromSeconds(120)).ConfigureAwait(false);
            var root = doc.RootElement;
            var result = root.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.Object ? r : root;
            return result.Clone();
        }
        catch (HttpRequestException ex)
        {
            var missing = ex.Message.Contains("404", StringComparison.Ordinal) || ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("disabled", StringComparison.OrdinalIgnoreCase);
            var text = missing
                ? "Install and turn on the Stingray Line-up plugin in Dispatcharr (StingrayLineup.zip on the Stingray release) to check guides."
                : "Dispatcharr didn't answer: " + ex.Message;
            return JsonSerializer.SerializeToElement(new { status = "error", message = text });
        }
    }

    /// <summary>
    /// A still from the channel's stream (a JPEG, 640 wide), taken with Jellyfin's ffmpeg; kept for two minutes. Null
    /// when the stream gives no picture in time. It uses one of the provider's connections for a few seconds.
    /// </summary>
    public async Task<string?> StillAsync(Guid channelId, CancellationToken ct)
    {
        if (_library.GetItemById(channelId) is not LiveTvChannel ch || string.IsNullOrEmpty(ch.Path))
        {
            return null;
        }

        Directory.CreateDirectory(_stills);
        var file = Path.Combine(_stills, channelId.ToString("N") + ".jpg");
        if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromMinutes(2))
        {
            return file;
        }

        var start = new ProcessStartInfo(_encoder.EncoderPath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[] { "-hide_banner", "-loglevel", "error", "-y", "-rw_timeout", "20000000", "-i", ch.Path, "-frames:v", "1", "-vf", "scale=640:-2", "-q:v", "5", file })
        {
            start.ArgumentList.Add(a);
        }

        using var process = new Process { StartInfo = start };
        process.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(true);
            }
            catch (InvalidOperationException)
            {
            }

            _logger.LogInformation("Stingray: no picture from {Channel} within a minute for the guide check", ch.Name);
            return null;
        }

        return process.ExitCode == 0 && File.Exists(file) ? file : null;
    }

    private Dictionary<string, Report> Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                return JsonSerializer.Deserialize<Dictionary<string, Report>>(File.ReadAllText(_file)) ?? new();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _logger.LogWarning(ex, "Stingray: couldn't read the guide reports");
        }

        return new();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_reports));
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Stingray: couldn't save the guide reports");
        }
    }
}
