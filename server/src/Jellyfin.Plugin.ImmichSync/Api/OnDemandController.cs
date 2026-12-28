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
public class OnDemandController(OnDemandLibraries onDemand, IUserManager userManager, DispatcharrClient dispatcharr, StreamTakeover takeover) : ControllerBase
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

    /// <summary>
    /// Before an item plays: if it's on demand and every stream the TV service allows is in use, the streams in use
    /// (some may be taken over), as for a live channel. 204 when it can play.
    /// </summary>
    /// <param name="itemId">The item about to play.</param>
    /// <returns>204, or 409 with Error, Confirm and Streams.</returns>
    [HttpGet("Check")]
    public async Task<ActionResult> Check([FromQuery] Guid itemId)
    {
        if (!onDemand.IsOnDemand(itemId) || !dispatcharr.IsConfigured)
        {
            return NoContent();
        }

        var status = await dispatcharr.GetStatusAsync(HttpContext.RequestAborted, fresh: true).ConfigureAwait(false);
        if (status?.Free is not 0)
        {
            return NoContent();
        }

        var streams = StreamTakeover.Enabled ? await takeover.ListAsync(HttpContext.RequestAborted).ConfigureAwait(false) : [];
        return Conflict(new
        {
            Error = $"All {status.Limit} of your TV service's streams are in use, and this plays from it.",
            Confirm = Plugin.Instance?.Configuration.TakeoverConfirm != false,
            Streams = streams
        });
    }
}
