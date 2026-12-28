using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Live;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// On-demand films and series from the TV service (.strm libraries): which libraries they are, keeping them out of
/// a person's new-arrivals rows (in every Jellyfin app), and checking for a free stream before one plays.
/// </summary>
[ApiController]
[Route("Stingray/OnDemand")]
[Authorize]
public class OnDemandController(OnDemandLibraries onDemand, IUserManager userManager, DispatcharrClient dispatcharr, StreamTakeover takeover, OnDemandHealth health) : ControllerBase
{
    private Guid UserId => Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var id) ? id : Guid.Empty;

    /// <summary>The on-demand libraries, and whether they're hidden from this person's new arrivals.</summary>
    /// <returns>Library ids and names, and Hidden.</returns>
    [HttpGet]
    public ActionResult Get()
    {
        var libraries = onDemand.Get();
        var user = userManager.GetUserById(UserId);
        var excludes = user is null ? [] : userManager.GetUserDto(user).Configuration.LatestItemsExcludes.Select(g => g.ToString()).ToArray();
        var hidden = libraries.Count > 0 && libraries.All(l => excludes.Any(e => Guid.TryParse(e, out var g) && g == l.Id));
        return Ok(new { Libraries = libraries.Select(l => new { Id = l.Id.ToString("N"), l.Name }), Hidden = hidden });
    }

    /// <summary>Keeps the on-demand libraries out of this person's new-arrivals rows, or puts them back.</summary>
    /// <param name="hide">Whether to hide them.</param>
    /// <returns>No content.</returns>
    [HttpPost("Latest")]
    public async Task<ActionResult> SetLatest([FromQuery] bool hide)
    {
        var user = userManager.GetUserById(UserId);
        if (user is null)
        {
            return NotFound();
        }

        var libraries = onDemand.Get();
        if (libraries.Count == 0)
        {
            return NoContent();
        }

        var config = userManager.GetUserDto(user).Configuration;
        var list = OnDemandLibraries.LatestExcludes(config.LatestItemsExcludes.Select(g => g.ToString("N")), libraries.Select(l => l.Id), hide);
        config.LatestItemsExcludes = list.Select(Guid.Parse).ToArray();
        await userManager.UpdateConfigurationAsync(user.Id, config).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>A film or series' other copy: the library's own for an on-demand one, or the on-demand one.</summary>
    /// <param name="itemId">The film or series.</param>
    /// <returns>TwinId and whether the item itself is on demand; 204 when there's no other copy.</returns>
    [HttpGet("Twin")]
    public ActionResult Twin([FromQuery] Guid itemId)
    {
        if (onDemand.Get().Count == 0 || onDemand.Twin(itemId) is not { } t)
        {
            return NoContent();
        }

        return Ok(new { TwinId = t.Twin.Id.ToString("N"), IsOnDemand = t.IsOnDemand });
    }

    /// <summary>Which of these films and series are on-demand copies of something in the library: search shows one.</summary>
    /// <param name="body">Ids.</param>
    /// <returns>The ids to leave out.</returns>
    [HttpPost("Duplicates")]
    public ActionResult Duplicates([FromBody] IdsBody body)
    {
        if (body.Ids is null || onDemand.Get().Count == 0)
        {
            return Ok(new { Hide = Array.Empty<string>() });
        }

        // Also titles found unavailable this week
        var hide = body.Ids.Take(200)
            .Where(id => Guid.TryParse(id, out var g) && (health.KnownUnavailable(g) || onDemand.Twin(g) is { IsOnDemand: true }))
            .ToArray();
        return Ok(new { Hide = hide });
    }

    // Asks the title's versions for their first bytes: 204 to play as usual, 200 with another version to play, 410 when
    // the TV service serves none of them
    private async Task<ActionResult> PlayableAsync(Guid itemId)
    {
        var verdict = await health.CheckAsync(itemId, HttpContext.RequestAborted).ConfigureAwait(false);
        if (!verdict.Playable)
        {
            return StatusCode(410, new { Error = "This title isn't available from your TV service right now (it lists it, but doesn't serve it). It's left out of search for a week, then tried again." });
        }

        return verdict.MediaSourceId is null ? NoContent() : Ok(new { MediaSourceId = verdict.MediaSourceId });
    }

    /// <summary>A list of item ids.</summary>
    /// <param name="Ids">The ids.</param>
    public sealed record IdsBody(string[]? Ids);

    /// <summary>
    /// Before an item plays: if it's on demand and every stream the TV service allows is in use, the streams in use
    /// (some may be taken over), as for a live channel. 204 when it can play.
    /// </summary>
    /// <param name="itemId">The item about to play.</param>
    /// <returns>204, or 409 with Error, Confirm and Streams.</returns>
    [HttpGet("Check")]
    public async Task<ActionResult> Check([FromQuery] Guid itemId)
    {
        if (!onDemand.IsOnDemand(itemId))
        {
            return NoContent();
        }

        // Every stream in use first: then every title would look unavailable
        var status = dispatcharr.IsConfigured ? await dispatcharr.GetStatusAsync(HttpContext.RequestAborted, fresh: true).ConfigureAwait(false) : null;
        var atHome = takeover.IsHome(HttpContext.Connection.RemoteIpAddress?.ToString());
        if (status is null || StreamPriority.CanStart(status.Free, atHome, StreamPriority.Reserved))
        {
            return await PlayableAsync(itemId).ConfigureAwait(false);
        }

        var streams = StreamTakeover.Enabled ? await takeover.ListAsync(HttpContext.RequestAborted).ConfigureAwait(false) : [];

        // Household first: someone at home takes an outside viewer's stream at once
        if (StreamPriority.OutsideToTake(streams, atHome, StreamPriority.HomeFirst) is { } take)
        {
            var who = takeover.ViewerOf(UserId, User.FindFirstValue(ClaimTypes.Name), User.FindFirstValue("Jellyfin-Device"), HttpContext.Connection.RemoteIpAddress?.ToString());
            if (await takeover.TakeOverAsync(take.Id, who, HttpContext.RequestAborted).ConfigureAwait(false) is null)
            {
                await Task.Delay(TimeSpan.FromSeconds(3), HttpContext.RequestAborted).ConfigureAwait(false);
                return await PlayableAsync(itemId).ConfigureAwait(false);
            }
        }

        return Conflict(new
        {
            Error = atHome || StreamPriority.Reserved == 0
                ? $"All {status.Limit} of your TV service's streams are in use, and this plays from it."
                : StreamPriority.OutOfStreamsMessage("this", false, StreamPriority.Reserved),
            Confirm = Plugin.Instance?.Configuration.TakeoverConfirm != false,
            Streams = streams
        });
    }
}
