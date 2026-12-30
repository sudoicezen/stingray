using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Live;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>The control room (Stingray Web, administrators): every part of the TV system at a glance (see <see cref="ControlRoom"/>).</summary>
[ApiController]
[Route("Stingray/ControlRoom")]
[Authorize(Policy = "RequiresElevation")]
public class ControlRoomController(ControlRoom room) : ControllerBase
{
    /// <summary>Every tile, and what needs attention.</summary>
    /// <returns>The control room.</returns>
    [HttpGet]
    public async Task<ActionResult> Get() => Ok(await room.GetAsync(HttpContext.RequestAborted).ConfigureAwait(false));

    /// <summary>Runs one of the tiles' actions (refresh the guide, sort copies, check Stream Guard now...).</summary>
    /// <param name="id">The action.</param>
    /// <returns>What happened.</returns>
    [HttpPost("Action")]
    public async Task<ActionResult> Action([FromQuery] string id) =>
        Ok(new { Message = await room.ActionAsync(id ?? string.Empty, HttpContext.RequestAborted).ConfigureAwait(false) });
}
