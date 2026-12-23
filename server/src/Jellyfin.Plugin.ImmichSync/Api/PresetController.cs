using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.ImmichSync.Multiview;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>Saved Multiview line-ups for the signed-in user.</summary>
[ApiController]
[Route("Stingray/Multiview/Presets")]
[Authorize]
public class PresetController(PresetService presets) : ControllerBase
{
    /// <summary>A line-up to save: name, channels (id and title), layout and whose sound.</summary>
    public sealed record PresetBody(string Name, List<PresetChannel> Channels, string Layout, int Audio);

    /// <summary>This user's presets.</summary>
    /// <returns>Presets.</returns>
    [HttpGet]
    public ActionResult Get() => UserId is { } user ? Ok(presets.List(user)) : Unauthorized();

    /// <summary>Saves a preset (one with the same name is replaced).</summary>
    /// <returns>The preset, or why not.</returns>
    [HttpPost]
    public ActionResult Save([FromBody] PresetBody body)
    {
        if (UserId is not { } user)
        {
            return Unauthorized();
        }

        var saved = presets.Save(user, body.Name, body.Channels ?? [], body.Layout ?? "sbs", body.Audio);
        return saved is null
            ? BadRequest(new { Message = $"A preset needs a name (up to 40 letters) and two to four channels, and there can be {PresetService.MaxPresets} at most." })
            : Ok(saved);
    }

    /// <summary>Deletes a preset.</summary>
    /// <returns>Nothing.</returns>
    [HttpDelete("{id}")]
    public ActionResult Delete(string id)
    {
        if (UserId is not { } user)
        {
            return Unauthorized();
        }

        presets.Delete(user, id);
        return NoContent();
    }

    private Guid? UserId => Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id) ? id : null;
}
