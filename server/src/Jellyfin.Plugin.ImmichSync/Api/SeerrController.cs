using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.ImmichSync.Seerr;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// Seerr for the Stingray app: browse, search, request, and (for those Seerr lets manage requests) approve.
/// Every call acts as the Seerr user linked to the signed-in Jellyfin user, so Seerr's own permissions apply.
/// </summary>
[ApiController]
[Route("Stingray/Seerr")]
[Authorize]
public class SeerrController(SeerrClient seerr, SeerrNotices notices, Live.OnDemandLibraries onDemand) : ControllerBase
{
    private static readonly Dictionary<string, string> Lists = new(StringComparer.OrdinalIgnoreCase)
    {
        ["trending"] = "/discover/trending",
        ["movies"] = "/discover/movies",
        ["tv"] = "/discover/tv",
        ["upcoming-movies"] = "/discover/movies/upcoming",
        ["upcoming-tv"] = "/discover/tv/upcoming"
    };

    /// <summary>Who this TV's user is in Seerr, and what they may do.</summary>
    /// <returns>Linked, name and permissions, or why not.</returns>
    [HttpGet("Me")]
    public async Task<ActionResult> Me()
    {
        if (!seerr.IsConfigured)
        {
            return Ok(new { Linked = false, Message = "Seerr isn't linked to this server." });
        }

        var user = await CurrentUser().ConfigureAwait(false);
        if (user is null)
        {
            return Ok(new { Linked = false, Message = "You aren't in Seerr yet. Ask an administrator to import you from Jellyfin (Seerr: Users > Import Jellyfin Users)." });
        }

        return Ok(new
        {
            Linked = true,
            user.Name,
            user.CanRequestMovies,
            user.CanRequestShows,
            user.CanManage,
            Message = string.Empty
        });
    }

    /// <summary>A Seerr discover list: trending, movies, tv, upcoming-movies, upcoming-tv.</summary>
    /// <returns>Films and shows.</returns>
    [HttpGet("Discover/{list}")]
    public async Task<ActionResult> Discover([FromRoute] string list, [FromQuery] int page = 1)
    {
        if (!Lists.TryGetValue(list, out var path))
        {
            return NotFound(new { Message = "No such list." });
        }

        var user = await CurrentUser().ConfigureAwait(false);
        if (user is null)
        {
            // Never browse as Seerr's owner for someone Seerr doesn't know
            return Ok(Array.Empty<SeerrTitle>());
        }

        var reply = await seerr.GetAsync($"{path}?page={Math.Max(1, page)}", user.Id, HttpContext.RequestAborted).ConfigureAwait(false);
        return reply.Ok ? Ok(SeerrShapes.Titles(reply.Json)) : Problem(reply);
    }

    /// <summary>Searches Seerr (all of TMDB, not only what Jellyfin has).</summary>
    /// <returns>Films and shows.</returns>
    [HttpGet("Search")]
    public async Task<ActionResult> Search([FromQuery] string query, [FromQuery] int page = 1)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Ok(Array.Empty<SeerrTitle>());
        }

        var user = await CurrentUser().ConfigureAwait(false);
        if (user is null)
        {
            return Ok(Array.Empty<SeerrTitle>());
        }

        var reply = await seerr.GetAsync($"/search?query={SeerrClient.EscapeQuery(query.Trim())}&page={Math.Max(1, page)}", user.Id, HttpContext.RequestAborted).ConfigureAwait(false);
        return reply.Ok ? Ok(SeerrShapes.Titles(reply.Json)) : Problem(reply);
    }

    /// <summary>One film or show, with its seasons (each with its own status) for shows.</summary>
    /// <returns>Details, seasons and whether this user may request it.</returns>
    [HttpGet("Title/{type}/{tmdbId:int}")]
    public async Task<ActionResult> Title([FromRoute] string type, [FromRoute] int tmdbId)
    {
        if (type is not ("movie" or "tv"))
        {
            return NotFound(new { Message = "No such title." });
        }

        var user = await CurrentUser().ConfigureAwait(false);
        if (user is null)
        {
            return StatusCode(403, new { Message = "You aren't in Seerr yet. Ask an administrator to import you from Jellyfin (Seerr: Users > Import Jellyfin Users)." });
        }

        var reply = await seerr.GetAsync($"/{type}/{tmdbId}", user.Id, HttpContext.RequestAborted).ConfigureAwait(false);
        if (!reply.Ok || reply.Json is null)
        {
            return Problem(reply);
        }

        seerr.RememberDetails(type, tmdbId, reply.Json);
        var title = SeerrShapes.Title(reply.Json, type)!;
        var media = reply.Json["mediaInfo"];
        var seasonStatus = new Dictionary<int, int>();
        if (media?["seasons"] is JsonArray mediaSeasons)
        {
            foreach (var s in mediaSeasons)
            {
                if (SeerrShapes.Int(s?["seasonNumber"]) is { } n)
                {
                    seasonStatus[n] = SeerrShapes.Int(s?["status"]) ?? 1;
                }
            }
        }

        // Seasons already asked for (pending or approved requests) count as requested
        if (media?["requests"] is JsonArray requests)
        {
            foreach (var r in requests)
            {
                if (SeerrShapes.Int(r?["status"]) is 1 or 2 && r?["seasons"] is JsonArray asked)
                {
                    foreach (var s in asked)
                    {
                        if (SeerrShapes.Int(s?["seasonNumber"]) is { } n && seasonStatus.GetValueOrDefault(n, 1) < 2)
                        {
                            seasonStatus[n] = 2;
                        }
                    }
                }
            }
        }

        var seasons = new List<object>();
        if (reply.Json["seasons"] is JsonArray all)
        {
            foreach (var s in all)
            {
                var number = SeerrShapes.Int(s?["seasonNumber"]) ?? 0;
                if (number == 0)
                {
                    continue; // Specials can't be requested
                }

                seasons.Add(new
                {
                    Number = number,
                    Name = SeerrShapes.Text(s?["name"]),
                    Episodes = SeerrShapes.Int(s?["episodeCount"]) ?? 0,
                    Status = SeerrShapes.MediaStatus(seasonStatus.GetValueOrDefault(number, 1))
                });
            }
        }

        var genres = reply.Json["genres"] is JsonArray g ? string.Join(", ", g.Select(x => SeerrShapes.Text(x?["name"])).Where(x => x.Length > 0)) : string.Empty;
        var runtime = SeerrShapes.Int(reply.Json["runtime"]) ?? 0;
        var allowed = user is not null && (type == "movie" ? user.CanRequestMovies : user.CanRequestShows);
        var open = type == "movie"
            ? title.Status is "" or "Deleted"
            : seasons.Count > 0 && seasonStatus.Count(kv => kv.Key > 0 && kv.Value >= 2) < seasons.Count;
        return Ok(new
        {
            Title = title,
            Genres = genres,
            Runtime = runtime,
            Seasons = seasons,
            CanRequest = allowed && open,
            // The TV service has it on demand: watch it now instead of (or before) requesting it
            OnDemandId = onDemand.Get().Count > 0 ? onDemand.ByTmdb(tmdbId.ToString(CultureInfo.InvariantCulture), type == "tv").OnDemand?.Id.ToString("N") : null,
            Message = user is null ? "You aren't in Seerr yet." : allowed ? string.Empty : "Seerr doesn't let you request these."
        });
    }

    /// <summary>Requests a film, or a show's seasons ("all" or "1,2,3").</summary>
    /// <returns>The new request's status, or Seerr's reason it was refused.</returns>
    [HttpPost("Request")]
    public async Task<ActionResult> MakeRequest([FromQuery] string type, [FromQuery] int tmdbId, [FromQuery] string? seasons = null)
    {
        var user = await CurrentUser().ConfigureAwait(false);
        if (user is null)
        {
            return BadRequest(new { Message = "You aren't in Seerr yet. Ask an administrator to import you from Jellyfin." });
        }

        object body;
        if (type == "tv")
        {
            object chosen = "all";
            if (!string.IsNullOrWhiteSpace(seasons) && seasons != "all")
            {
                chosen = seasons.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0)
                    .Where(n => n > 0)
                    .ToArray();
            }

            body = new { mediaType = "tv", mediaId = tmdbId, seasons = chosen };
        }
        else
        {
            body = new { mediaType = "movie", mediaId = tmdbId };
        }

        var reply = await seerr.SendAsync(HttpMethod.Post, "/request", user.Id, body, HttpContext.RequestAborted).ConfigureAwait(false);
        if (!reply.Ok)
        {
            return Problem(reply);
        }

        return Ok(new { Status = SeerrShapes.RequestStatus(SeerrShapes.Int(reply.Json?["status"])) });
    }

    /// <summary>Requests: "mine" (this user's) or "pending" (waiting for approval; everyone's for those who manage requests).</summary>
    /// <returns>Requests, newest first, with titles and posters.</returns>
    [HttpGet("Requests")]
    public async Task<ActionResult> Requests([FromQuery] string filter = "mine", [FromQuery] int take = 30)
    {
        var user = await CurrentUser().ConfigureAwait(false);
        if (user is null)
        {
            return Ok(Array.Empty<SeerrRequest>());
        }

        var query = filter == "pending"
            ? $"/request?take={Math.Clamp(take, 1, 100)}&skip=0&filter=pending&sort=added"
            : $"/request?take={Math.Clamp(take, 1, 100)}&skip=0&filter=all&sort=added&requestedBy={user.Id}";
        var reply = await seerr.GetAsync(query, user.Id, HttpContext.RequestAborted).ConfigureAwait(false);
        if (!reply.Ok)
        {
            return Problem(reply);
        }

        var nodes = reply.Json?["results"] is JsonArray results ? results.OfType<JsonNode>().ToList() : [];
        var shaped = await Task.WhenAll(nodes.Select(async node =>
        {
            var media = node["media"];
            var type = SeerrShapes.Text(media?["mediaType"]);
            var id = SeerrShapes.Int(media?["tmdbId"]) ?? 0;
            var details = id > 0 && type is "movie" or "tv" ? await DetailsOf(type, id, user.Id).ConfigureAwait(false) : null;
            return SeerrShapes.Request(node, details);
        })).ConfigureAwait(false);
        return Ok(shaped);
    }

    /// <summary>
    /// What this person's TV should tell them now: something they asked for arrived or was declined, or (for those who
    /// approve) a new request. Also says how often to ask again. TVs ask every few minutes.
    /// </summary>
    /// <returns>{ Seconds, Notices }.</returns>
    [HttpGet("Notices")]
    public async Task<ActionResult> Notices()
    {
        var config = Plugin.Instance!.Configuration;
        var seconds = Math.Max(30, config.SeerrNoticeSeconds);
        if (!Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id))
        {
            return Ok(new { Seconds = seconds, Notices = Array.Empty<SeerrNotice>() });
        }

        var found = await notices.CheckAsync(id, HttpContext.RequestAborted).ConfigureAwait(false);
        return Ok(new { Seconds = seconds, Notices = found });
    }

    /// <summary>Approves or declines a pending request. Seerr allows it only for users who manage requests.</summary>
    /// <returns>Nothing, or Seerr's reason.</returns>
    [HttpPost("Requests/{id:int}/{decision}")]
    public async Task<ActionResult> Decide([FromRoute] int id, [FromRoute] string decision)
    {
        // Not {action}: ASP.NET Core reserves that route name, and the route never matches
        if (decision is not ("approve" or "decline"))
        {
            return NotFound(new { Message = "No such decision." });
        }

        var user = await CurrentUser().ConfigureAwait(false);
        if (user is null || !user.CanManage)
        {
            return StatusCode(403, new { Message = "Seerr doesn't let you approve requests." });
        }

        var reply = await seerr.SendAsync(HttpMethod.Post, $"/request/{id}/{decision}", user.Id, null, HttpContext.RequestAborted).ConfigureAwait(false);
        return reply.Ok ? NoContent() : Problem(reply);
    }

    /// <summary>Checks the link, for the settings page's Test button (administrators only).</summary>
    /// <returns>A one-line result.</returns>
    [HttpGet("Status")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> Status()
    {
        var message = await seerr.CheckAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        return Ok(new { Connected = message.Contains(": linked", StringComparison.Ordinal), Message = message });
    }

    private async Task<SeerrUser?> CurrentUser()
    {
        if (!seerr.IsConfigured || !Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id))
        {
            return null;
        }

        return await seerr.FindUserAsync(id, HttpContext.RequestAborted).ConfigureAwait(false);
    }

    private Task<JsonNode?> DetailsOf(string type, int tmdbId, int asUser) =>
        seerr.GetDetailsAsync(type, tmdbId, asUser, HttpContext.RequestAborted);

    private ObjectResult Problem(SeerrReply reply) =>
        StatusCode(reply.Status is 0 or 503 ? 503 : reply.Status >= 500 ? 502 : reply.Status, new { Message = reply.Error ?? "Seerr didn't answer." });
}
