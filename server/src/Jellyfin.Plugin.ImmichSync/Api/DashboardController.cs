using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Live;
using Jellyfin.Plugin.ImmichSync.Multiview;
using Jellyfin.Plugin.ImmichSync.Seerr;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// The Stingray page in Jellyfin's dashboard: what every TV is doing, the live channels open on the server, the TV
/// service's streams (Dispatcharr), recordings under way and requests waiting in Seerr. Administrators only.
/// </summary>
[ApiController]
[Route("Stingray/Dashboard")]
[Authorize(Policy = "RequiresElevation")]
public class DashboardController(
    ISessionManager sessions,
    LiveMultiviewService live,
    DispatcharrClient dispatcharr,
    SeerrClient seerr) : ControllerBase
{
    /// <summary>Everything the dashboard page shows, in one go; the page asks every 10 seconds.</summary>
    /// <returns>TVs, channels, streams, recordings and requests.</returns>
    [HttpGet]
    public async Task<ActionResult> Get()
    {
        var now = DateTimeOffset.UtcNow;
        var ct = HttpContext.RequestAborted;

        // Every app signed in to Jellyfin in the last 10 minutes, Stingray TVs first
        var tvs = sessions.Sessions
            .Where(s => now - s.LastActivityDate < TimeSpan.FromMinutes(10))
            .OrderByDescending(s => s.Client == "Stingray")
            .ThenBy(s => s.DeviceName)
            .Select(s => new
            {
                s.DeviceName,
                s.Client,
                s.ApplicationVersion,
                s.UserName,
                Playing = s.NowPlayingItem is { } item
                    ? (item.SeriesName is { Length: > 0 } series ? $"{series}: {item.Name}" : item.Name)
                    : null,
                Paused = s.PlayState?.IsPaused == true,
                Position = s.PlayState?.PositionTicks is { } ticks ? TimeSpan.FromTicks(ticks).ToString(@"h\:mm\:ss") : null,
                Transcoding = s.TranscodingInfo is not null,
                IdleMinutes = (int)(now - s.LastActivityDate).TotalMinutes
            })
            .ToList();

        var channels = live.Pool.Channels
            .Where(c => !c.Ffmpeg.HasExited)
            .OrderByDescending(c => c.Holders.Count)
            .Select(c => new
            {
                c.Name,
                OpenMinutes = (int)(now - c.StartedAt).TotalMinutes,
                Watchers = c.Holders.Values.Where(h => h.Who is not null).Select(h => $"{h.Who!.UserName} on {h.Who.DeviceName}").Distinct().ToList(),
                Multiviews = c.Holders.Keys.Count(k => k.StartsWith("mv:", StringComparison.Ordinal)),
                c.IsRecording,
                RecordingMinutes = c.IsRecording ? (int)(now - c.RecordingSince).TotalMinutes : 0,
                ClosesInSeconds = c.CloseAt is { } at ? Math.Max(0, (int)(at - now).TotalSeconds) : (int?)null
            })
            .ToList();

        object? streams = null;
        if (dispatcharr.IsConfigured)
        {
            var status = await dispatcharr.GetStatusAsync(ct).ConfigureAwait(false);
            streams = status is null
                ? new { Connected = false, Limit = (int?)null, InUse = 0 }
                : new { Connected = true, status.Limit, status.InUse };
        }

        object? requests = null;
        if (seerr.IsConfigured)
        {
            var reply = await seerr.GetAsync("/request?take=20&skip=0&filter=pending&sort=added", null, ct).ConfigureAwait(false);
            if (reply.Ok && reply.Json?["results"] is JsonArray results)
            {
                var waiting = await Task.WhenAll(results.OfType<JsonNode>().Select(async node =>
                {
                    var media = node["media"];
                    var type = SeerrShapes.Text(media?["mediaType"]);
                    var id = SeerrShapes.Int(media?["tmdbId"]) ?? 0;
                    var details = id > 0 && type is "movie" or "tv" ? await seerr.GetDetailsAsync(type, id, null, ct).ConfigureAwait(false) : null;
                    var shaped = SeerrShapes.Request(node, details);
                    return new { shaped.Title, shaped.Year, shaped.Who, shaped.Type, shaped.Added };
                })).ConfigureAwait(false);
                requests = new { Connected = true, Total = SeerrShapes.Int(reply.Json?["pageInfo"]?["results"]) ?? waiting.Length, Waiting = waiting };
            }
            else
            {
                requests = new { Connected = false, Total = 0, Waiting = Array.Empty<object>() };
            }
        }

        return Ok(new { Time = now, Tvs = tvs, Channels = channels, Streams = streams, Requests = requests });
    }
}
