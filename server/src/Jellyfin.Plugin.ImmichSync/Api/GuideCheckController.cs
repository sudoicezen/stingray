using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Live;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>"Is this guide right?": viewers report, administrators compare and pick (see <see cref="GuideCheck"/>).</summary>
[ApiController]
[Route("Stingray/GuideCheck")]
[Authorize]
public class GuideCheckController(GuideCheck check, ILibraryManager library) : ControllerBase
{
    /// <summary>A viewer says the guide of the channel they're watching is wrong.</summary>
    /// <param name="channel">The Jellyfin channel id.</param>
    /// <returns>Message.</returns>
    [HttpPost("Report")]
    public ActionResult Report([FromQuery] Guid channel)
    {
        if (library.GetItemById(channel) is not LiveTvChannel)
        {
            return NotFound();
        }

        check.AddReport(channel, User.Identity?.Name ?? "someone");
        return Ok(new { Message = "Thanks: the server's owner will check this channel's guide." });
    }

    /// <summary>The reported channels (administrator).</summary>
    /// <returns>Available, and the reports.</returns>
    [HttpGet("Reports")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult Reports() => Ok(new { check.Available, Reports = check.Reports() });

    /// <summary>Forgets a channel's reports (administrator).</summary>
    /// <param name="channel">The Jellyfin channel id.</param>
    /// <returns>Nothing.</returns>
    [HttpDelete("Reports/{channel}")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult Dismiss(Guid channel)
    {
        check.Dismiss(channel);
        return NoContent();
    }

    /// <summary>The candidate guides for a channel, with what each says is on now (administrator).</summary>
    /// <param name="channel">The Jellyfin channel id.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>Channel, Network, Candidates; or Error.</returns>
    [HttpGet("{channel}")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> Candidates(Guid channel, CancellationToken ct)
    {
        var uuid = check.DispatcharrUuid(channel);
        if (uuid is null)
        {
            return Ok(new { Error = "This channel doesn't come from Dispatcharr, so its guide can't be checked here." });
        }

        var result = await check.CandidatesAsync(uuid, ct).ConfigureAwait(false);
        if (!result.TryGetProperty("status", out var s) || s.GetString() != "ok")
        {
            return Ok(new { Error = result.TryGetProperty("message", out var m) ? m.GetString() : "The guide check failed." });
        }

        return Ok(result);
    }

    /// <summary>A still from the channel's stream (administrator); never for adult channels.</summary>
    /// <param name="channel">The Jellyfin channel id.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>A JPEG, or 404.</returns>
    [HttpGet("{channel}/Still")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> Still(Guid channel, CancellationToken ct)
    {
        if (library.GetItemById(channel) is not LiveTvChannel ch
            || (ch.Tags ?? []).Any(t => string.Equals(t, ChannelTagPlan.Adult, StringComparison.OrdinalIgnoreCase)))
        {
            return NotFound();
        }

        var file = await check.StillAsync(channel, ct).ConfigureAwait(false);
        return file is null ? NotFound() : PhysicalFile(file, "image/jpeg");
    }

    /// <summary>Gives the channel the chosen guide (administrator).</summary>
    /// <param name="channel">The Jellyfin channel id.</param>
    /// <param name="guide">The Dispatcharr guide entry id.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>Message, or Error.</returns>
    [HttpPost("{channel}/Use")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> Use(Guid channel, [FromQuery] int guide, CancellationToken ct)
    {
        var uuid = check.DispatcharrUuid(channel);
        if (uuid is null || guide <= 0)
        {
            return BadRequest(new { Error = "Unknown channel or guide." });
        }

        var result = await check.UseAsync(channel, uuid, guide, ct).ConfigureAwait(false);
        var message = result.TryGetProperty("message", out var m) ? m.GetString() : null;
        return result.TryGetProperty("status", out var s) && s.GetString() == "ok"
            ? Ok(new { Message = (message ?? "Done.") + " The guide follows within a few minutes." })
            : Ok(new { Error = message ?? "Couldn't change the guide." });
    }
}
