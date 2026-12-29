using Jellyfin.Plugin.ImmichSync.Live;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// Dispatcharr's Connect webhook: Dispatcharr calls this when it has refreshed its guide or playlist, and Stingray
/// Server refreshes Jellyfin's guide shortly after. No Jellyfin sign-in (Dispatcharr has none): the secret Stingray
/// Server gave the webhook comes in a header, and all a caller can do is bring the next guide refresh forward, never
/// closer than fifteen minutes to the last.
/// </summary>
[ApiController]
[Route("Stingray/Dispatcharr")]
public class DispatcharrHookController(GuideRefresher guide) : ControllerBase
{
    /// <summary>Dispatcharr refreshed its guide or playlist.</summary>
    /// <returns>Nothing (204), or 404 when the webhook isn't turned on or the secret is wrong.</returns>
    [HttpPost("Hook")]
    [AllowAnonymous]
    public ActionResult Hook()
    {
        var config = Plugin.Instance?.Configuration;
        if (config is null || !config.DispatcharrPushChanges || !config.GuideFollowDispatcharr
            || !DispatcharrSync.SecretMatches(Request.Headers[DispatcharrSync.HookHeader].ToString(), config.DispatcharrHookSecret))
        {
            return NotFound();
        }

        guide.HeardFromDispatcharr("refreshed its guide or playlist");
        return NoContent();
    }
}
