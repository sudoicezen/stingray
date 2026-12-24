using System;
using Jellyfin.Plugin.ImmichSync.Playback;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>Audio and subtitle languages remembered per show for the signed-in user.</summary>
[ApiController]
[Route("Stingray/TrackPrefs")]
[Authorize]
public class TrackPrefController(TrackPrefService prefs) : ControllerBase
{
    /// <summary>What to save: audio language, subtitle language or "off" (either may be left out).</summary>
    public sealed record TrackPrefBody(string? Audio, string? Subtitle);

    /// <summary>The saved choice for a show.</summary>
    /// <returns>Audio and Subtitle (either may be null).</returns>
    [HttpGet("{seriesId}")]
    public ActionResult Get(Guid seriesId)
    {
        if (UserId is not { } user)
        {
            return Unauthorized();
        }

        if (Plugin.Instance?.Configuration.TrackPrefsEnabled == false)
        {
            return Ok(new TrackPref(null, null));
        }

        return Ok(prefs.Get(user, seriesId) ?? new TrackPref(null, null));
    }

    /// <summary>Saves the choice for a show.</summary>
    /// <returns>What is now saved.</returns>
    [HttpPost("{seriesId}")]
    public ActionResult Set(Guid seriesId, [FromBody] TrackPrefBody body)
    {
        if (UserId is not { } user)
        {
            return Unauthorized();
        }

        if (Plugin.Instance?.Configuration.TrackPrefsEnabled == false)
        {
            return Ok(new TrackPref(null, null));
        }

        return Ok(prefs.Set(user, seriesId, body.Audio, body.Subtitle));
    }

    /// <summary>Forgets the choice for a show.</summary>
    /// <returns>Nothing.</returns>
    [HttpDelete("{seriesId}")]
    public ActionResult Forget(Guid seriesId)
    {
        if (UserId is not { } user)
        {
            return Unauthorized();
        }

        prefs.Forget(user, seriesId);
        return NoContent();
    }

    private Guid? UserId => Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id) ? id : null;
}
