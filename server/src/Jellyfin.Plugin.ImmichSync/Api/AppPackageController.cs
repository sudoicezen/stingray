using System;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Updates;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// Stingray on the TVs updates itself from here: it asks which version is newest, downloads the package, and installs
/// it with the TV's own developer installer. Works for TVs anywhere that reach Jellyfin, which the server's own
/// installer (on the home network only) can't. Any signed-in user.
/// </summary>
[ApiController]
[Route("Stingray/App")]
[Authorize]
public class AppPackageController(UpdateService updates) : ControllerBase
{
    /// <summary>The newest Stingray this server hands out, and whether TVs may update themselves.</summary>
    /// <returns>Version (or null) and Allowed.</returns>
    [HttpGet("Latest")]
    public ActionResult Latest()
    {
        var allowed = Plugin.Instance?.Configuration.TvSelfUpdate != false;
        return Ok(new { Version = allowed ? updates.NewestApp()?.ToString(3) : null, Allowed = allowed });
    }

    /// <summary>The newest Stingray package (stingray.zip).</summary>
    /// <returns>The zip, or 404.</returns>
    [HttpGet("Package")]
    public async Task<ActionResult> Package()
    {
        if (Plugin.Instance?.Configuration.TvSelfUpdate == false)
        {
            return NotFound();
        }

        var app = await updates.AppZipAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        if (app is not { } a)
        {
            return NotFound();
        }

        Response.Headers["X-Stingray-Version"] = a.Version.ToString(3);
        return File(a.Zip, "application/zip", "stingray.zip");
    }
}
