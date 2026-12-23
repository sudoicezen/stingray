using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Seerr;

/// <summary>A short message for one person's TV: something they asked for arrived, or a new request waits for them.</summary>
public sealed record SeerrNotice(string Kind, string Title, string Text, string Poster, string Type, int TmdbId, int RequestId, string? JellyfinId);

/// <summary>
/// Works out notices by comparing each person's requests in Seerr with what was seen last time their TV asked.
/// The first look at a person only takes note, so nobody gets a flood of old news. What was seen is kept on disk,
/// so a restart doesn't repeat or lose notices.
/// </summary>
public sealed class SeerrNotices
{
    private readonly SeerrClient _seerr;
    private readonly ILogger<SeerrNotices> _logger;
    private readonly string _file;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastLook = new();
    private Dictionary<string, PersonState> _people;

    public SeerrNotices(SeerrClient seerr, IApplicationPaths paths, ILogger<SeerrNotices> logger)
    {
        _seerr = seerr;
        _logger = logger;
        _file = Path.Combine(paths.PluginConfigurationsPath, "Stingray", "seerr-seen.json");
        _people = Load();
    }

    /// <summary>What each request looked like ("request status/media status"), and which pending ones an approver has heard of.</summary>
    public sealed class PersonState
    {
        public Dictionary<int, string> Mine { get; set; } = new();

        public HashSet<int> PendingSeen { get; set; } = new();

        public bool PendingBaseline { get; set; }
    }

    /// <summary>New notices for a Jellyfin user; empty when Seerr isn't linked, they aren't in it, or it's too soon to look again.</summary>
    public async Task<List<SeerrNotice>> CheckAsync(Guid jellyfinUser, CancellationToken cancellationToken)
    {
        var notices = new List<SeerrNotice>();
        var config = Plugin.Instance?.Configuration;
        if (config is null || !_seerr.IsConfigured || !(config.SeerrNotifyReady || config.SeerrNotifyNewRequests))
        {
            return notices;
        }

        var key = jellyfinUser.ToString("N");
        var gap = TimeSpan.FromSeconds(Math.Max(30, config.SeerrNoticeSeconds) / 2.0);
        if (_lastLook.TryGetValue(key, out var last) && DateTimeOffset.UtcNow - last < gap)
        {
            return notices;
        }

        _lastLook[key] = DateTimeOffset.UtcNow;
        var user = await _seerr.FindUserAsync(jellyfinUser, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return notices;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_people.TryGetValue(key, out var person))
            {
                person = new PersonState();
                _people[key] = person;
            }

            var changed = false;
            if (config.SeerrNotifyReady)
            {
                changed |= await CheckMineAsync(user, person, notices, cancellationToken).ConfigureAwait(false);
            }

            if (config.SeerrNotifyNewRequests && user.CanManage)
            {
                changed |= await CheckPendingAsync(user, person, notices, cancellationToken).ConfigureAwait(false);
            }

            if (changed)
            {
                Save();
            }
        }
        finally
        {
            _lock.Release();
        }

        return notices;
    }

    /// <summary>Notices for this person's own requests: arrived (all or part), or declined.</summary>
    public static List<(JsonNode Node, string Kind)> Changes(JsonArray requests, Dictionary<int, string> seen, bool firstLook)
    {
        var changes = new List<(JsonNode, string)>();
        foreach (var node in requests.OfType<JsonNode>())
        {
            var id = SeerrShapes.Int(node["id"]) ?? 0;
            if (id == 0)
            {
                continue;
            }

            var requestStatus = SeerrShapes.Int(node["status"]) ?? 0;
            var mediaStatus = SeerrShapes.Int(node["media"]?["status"]) ?? 0;
            var now = $"{requestStatus}/{mediaStatus}";
            var known = seen.TryGetValue(id, out var before);
            seen[id] = now;
            if (firstLook || (known && before == now))
            {
                continue;
            }

            var beforeMedia = known && int.TryParse(before!.Split('/')[1], out var b) ? b : 0;
            var beforeRequest = known && int.TryParse(before!.Split('/')[0], out var r) ? r : 0;
            if (mediaStatus == 5 && beforeMedia != 5)
            {
                changes.Add((node, "ready"));
            }
            else if (mediaStatus == 4 && beforeMedia is not (4 or 5))
            {
                changes.Add((node, "partly"));
            }
            else if (requestStatus == 3 && beforeRequest != 3)
            {
                changes.Add((node, "declined"));
            }
        }

        return changes;
    }

    private async Task<bool> CheckMineAsync(SeerrUser user, PersonState person, List<SeerrNotice> notices, CancellationToken cancellationToken)
    {
        var reply = await _seerr.GetAsync($"/request?take=50&skip=0&filter=all&sort=modified&requestedBy={user.Id}", user.Id, cancellationToken).ConfigureAwait(false);
        if (!reply.Ok || reply.Json?["results"] is not JsonArray results)
        {
            return false;
        }

        var firstLook = person.Mine.Count == 0;
        foreach (var (node, kind) in Changes(results, person.Mine, firstLook))
        {
            var shaped = await Shape(node, user.Id, cancellationToken).ConfigureAwait(false);
            var text = kind switch
            {
                "ready" => "is ready to watch",
                "partly" => "is partly here: some episodes are ready",
                _ => "was declined"
            };
            notices.Add(new SeerrNotice(kind, shaped.Title, $"{shaped.Title} {text}", shaped.Poster, shaped.Type, shaped.TmdbId, shaped.Id, shaped.JellyfinId));
        }

        return true;
    }

    private async Task<bool> CheckPendingAsync(SeerrUser user, PersonState person, List<SeerrNotice> notices, CancellationToken cancellationToken)
    {
        var reply = await _seerr.GetAsync("/request?take=50&skip=0&filter=pending&sort=added", user.Id, cancellationToken).ConfigureAwait(false);
        if (!reply.Ok || reply.Json?["results"] is not JsonArray results)
        {
            return false;
        }

        var ids = new HashSet<int>();
        foreach (var node in results.OfType<JsonNode>())
        {
            var id = SeerrShapes.Int(node["id"]) ?? 0;
            ids.Add(id);
            var byThemselves = SeerrShapes.Int(node["requestedBy"]?["id"]) == user.Id;
            if (!person.PendingBaseline || person.PendingSeen.Contains(id) || byThemselves)
            {
                continue;
            }

            var shaped = await Shape(node, user.Id, cancellationToken).ConfigureAwait(false);
            notices.Add(new SeerrNotice("request", shaped.Title, $"{shaped.Who} asked for {shaped.Title}", shaped.Poster, shaped.Type, shaped.TmdbId, shaped.Id, shaped.JellyfinId));
        }

        person.PendingSeen = ids;
        person.PendingBaseline = true;
        return true;
    }

    private async Task<SeerrRequest> Shape(JsonNode node, int asUser, CancellationToken cancellationToken)
    {
        var media = node["media"];
        var type = SeerrShapes.Text(media?["mediaType"]);
        var id = SeerrShapes.Int(media?["tmdbId"]) ?? 0;
        var details = id > 0 && type is "movie" or "tv" ? await _seerr.GetDetailsAsync(type, id, asUser, cancellationToken).ConfigureAwait(false) : null;
        return SeerrShapes.Request(node, details);
    }

    private Dictionary<string, PersonState> Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                return JsonSerializer.Deserialize<Dictionary<string, PersonState>>(File.ReadAllText(_file)) ?? new();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not read {File}; starting afresh", _file);
        }

        return new();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_people));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save {File}", _file);
        }
    }
}
