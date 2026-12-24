using System;
using System.IO;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Playback;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>The signed-in person's Stingray data on the server: "settings" and "hiddenChannels".</summary>
[ApiController]
[Route("Stingray/UserPrefs")]
[Authorize]
public class UserPrefController(UserPrefService prefs) : ControllerBase
{
    /// <summary>One part (null when nothing is kept yet).</summary>
    /// <returns>The JSON kept.</returns>
    [HttpGet("{part}")]
    public ActionResult Get(string part)
    {
        if (UserId is not { } user)
        {
            return Unauthorized();
        }

        if (!UserPrefService.Parts.ContainsKey(part))
        {
            return NotFound();
        }

        return Content(prefs.Get(user, part)?.ToJsonString() ?? "null", "application/json");
    }

    /// <summary>Saves one part (the request body is its JSON).</summary>
    /// <returns>Nothing, or why not.</returns>
    [HttpPost("{part}")]
    public async Task<ActionResult> Set(string part)
    {
        if (UserId is not { } user)
        {
            return Unauthorized();
        }

        using var reader = new StreamReader(Request.Body);
        var text = await reader.ReadToEndAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        if (UserPrefService.Check(part, text) is not { } value)
        {
            return BadRequest(new { Message = "Not something Stingray keeps, or too big." });
        }

        prefs.Set(user, part, value);
        return NoContent();
    }

    private Guid? UserId => Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id) ? id : null;
}
