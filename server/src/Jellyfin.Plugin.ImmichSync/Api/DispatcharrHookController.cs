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
public class DispatcharrHookController(GuideRefresher guide, WatcherAlerts alerts) : ControllerBase
{
    /// <summary>An alert from one of Dispatcharr's watcher plugins (Guide Watchdog's JSON: title, body), shown on
    /// administrators' TVs. The webhook's secret comes as ?key=, since Guide Watchdog can't add headers.</summary>
    /// <param name="key">The secret.</param>
    /// <param name="body">The alert.</param>
    /// <returns>Nothing (204), or 404 when alerts aren't turned on or the secret is wrong.</returns>
    [HttpPost("Alert")]
    [AllowAnonymous]
    public ActionResult Alert([FromQuery] string? key, [FromBody] AlertBody? body)
    {
        var config = Plugin.Instance?.Configuration;
        if (config is null || !WatcherAlerts.Enabled || !DispatcharrSync.SecretMatches(key, config.DispatcharrHookSecret))
        {
            return NotFound();
        }

        alerts.Add("Guide Watchdog", body?.Title, body?.Body ?? body?.Message);
        return NoContent();
    }

    /// <summary>An alert's JSON.</summary>
    public sealed class AlertBody
    {
        /// <summary>Gets or sets the subject.</summary>
        public string? Title { get; set; }

        /// <summary>Gets or sets the text.</summary>
        public string? Body { get; set; }

        /// <summary>Gets or sets the text (some senders call it message).</summary>
        public string? Message { get; set; }
    }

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
