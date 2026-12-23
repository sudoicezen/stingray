using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Rokus;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>Other apps on the Roku asking (its Apps screen), and the Rokus Stingray runs on (for the home-screen setting).</summary>
[ApiController]
[Route("Stingray")]
public class RokuController(RokuEcp ecp, ISessionManager sessions, HomeScreenService homeScreen) : ControllerBase
{
    /// <summary>The apps and TV inputs installed on the Roku that asks, from the Roku itself.</summary>
    /// <returns>Apps with icon addresses, or 404 when the Roku can't be reached (the TV then uses its own list).</returns>
    [HttpGet("Apps")]
    [Authorize]
    public async Task<ActionResult> Apps()
    {
        var ip = Requester();
        if (ip is null)
        {
            return NotFound(new { Message = "Can't tell which Roku this is." });
        }

        var apps = await ecp.AppsAsync(ip, HttpContext.RequestAborted).ConfigureAwait(false);
        if (apps.Count == 0)
        {
            return NotFound(new { Message = "The Roku didn't answer. Settings > System > Advanced system settings > Control by mobile apps must allow network access." });
        }

        var self = Plugin.Instance?.Configuration.HomeScreenAppId ?? "dev";
        return Ok(apps
            .Where(a => a.Id != self && a.Id != "dev" && a.Type is "appl" or "tvin")
            // Screensavers aren't apps to open
            .Where(a => !a.Name.Contains("screensaver", StringComparison.OrdinalIgnoreCase) && !a.Name.Contains("screen saver", StringComparison.OrdinalIgnoreCase))
            // Apps first, then the TV's inputs
            .OrderBy(a => a.Type == "tvin")
            .Select(a => new
            {
                a.Id,
                a.Name,
                Input = a.Type == "tvin",
                Icon = $"/Stingray/Apps/Icon?tv={ip}&app={Uri.EscapeDataString(a.Id)}&k={Sign(ip, a.Id)}"
            }));
    }

    /// <summary>An app's icon, from the Roku (signed links only, so this can't be used to reach anything else).</summary>
    /// <returns>The image.</returns>
    [HttpGet("Apps/Icon")]
    [AllowAnonymous]
    public async Task<ActionResult> Icon([FromQuery] string tv, [FromQuery] string app, [FromQuery] string k)
    {
        if (!RokuEcp.IsAddress(tv) || string.IsNullOrEmpty(app) || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(tv, app)), Encoding.ASCII.GetBytes(k ?? string.Empty)))
        {
            return NotFound();
        }

        var icon = await ecp.IconAsync(tv, app, HttpContext.RequestAborted).ConfigureAwait(false);
        if (icon is not { } found)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "public, max-age=86400";
        return File(found.Bytes, found.Type);
    }

    /// <summary>Opens an app (or switches to a TV input) on the Roku that asks.</summary>
    /// <returns>Nothing, or why not.</returns>
    [HttpPost("Apps/Launch")]
    [Authorize]
    public async Task<ActionResult> Launch([FromQuery] string app)
    {
        var ip = Requester();
        if (ip is null || string.IsNullOrWhiteSpace(app))
        {
            return BadRequest(new { Message = "Can't tell which Roku this is." });
        }

        return await ecp.LaunchAsync(ip, app, HttpContext.RequestAborted).ConfigureAwait(false)
            ? NoContent()
            : StatusCode(502, new { Message = "The Roku didn't open it." });
    }

    /// <summary>For the settings page: the Rokus Stingray has been used on lately, whether the server can reach them, and what the home-screen setting last did.</summary>
    /// <returns>Rokus.</returns>
    [HttpGet("Rokus")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> Rokus()
    {
        var ticked = Plugin.Instance?.Configuration.HomeScreenRokus ?? [];
        var seen = sessions.Sessions
            .Where(s => s.Client == "Stingray" && RokuEcp.IsAddress(s.RemoteEndPoint))
            .GroupBy(s => s.RemoteEndPoint)
            .Select(g => (Ip: g.Key, Device: g.OrderByDescending(s => s.LastActivityDate).First().DeviceName))
            .ToList();
        foreach (var ip in ticked.Where(t => seen.All(s => s.Ip != t)))
        {
            seen.Add((ip, string.Empty));
        }

        var rows = await Task.WhenAll(seen.Select(async s =>
        {
            var name = await ecp.NameAsync(s.Ip, HttpContext.RequestAborted).ConfigureAwait(false);
            return new
            {
                s.Ip,
                Name = name ?? s.Device,
                Reachable = name is not null,
                Ticked = ticked.Contains(s.Ip),
                Last = homeScreen.LastAction.TryGetValue(s.Ip, out var last) ? last : null
            };
        })).ConfigureAwait(false);
        return Ok(rows.OrderBy(r => r.Name));
    }

    private static string Sign(string tv, string app)
    {
        var secret = Plugin.Instance?.Configuration.StreamSecret ?? string.Empty;
        return Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"icon|{tv}|{app}")))[..16];
    }

    private string? Requester()
    {
        var ip = HttpContext.Connection.RemoteIpAddress;
        if (ip is null)
        {
            return null;
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        var text = ip.ToString();
        return RokuEcp.IsAddress(text) ? text : null;
    }
}
