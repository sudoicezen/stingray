using Jellyfin.Plugin.ImmichSync.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>The Stingray look for Jellyfin's web app. Open to all: the sign-in page uses it too.</summary>
[ApiController]
[Route("Stingray/Web")]
[AllowAnonymous]
public class WebThemeController : ControllerBase
{
    /// <summary>The stylesheet for the theme chosen in the plugin's settings.</summary>
    /// <returns>CSS.</returns>
    [HttpGet("theme.css")]
    public ActionResult Theme([FromQuery] string? theme = null)
    {
        var config = Plugin.Instance!.Configuration;
        // ?theme=ember previews another theme (for the settings page and testing); the saved one otherwise
        if (theme is not null && WebTheme.Themes.ContainsKey(theme))
        {
            return Content(WebTheme.Css(WebTheme.Colours(theme, config.WebThemeAccent)), "text/css; charset=utf-8");
        }

        Response.Headers.CacheControl = "public, max-age=86400";
        return Content(WebTheme.Css(WebTheme.Colours(config.WebTheme, config.WebThemeAccent)), "text/css; charset=utf-8");
    }
}
