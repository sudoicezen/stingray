using System;
using System.Linq;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Wizarr;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// Wizarr: when the signed-in person's access ends, and (for administrators) Wizarr's state and making invitations
/// from Stingray Web.
/// </summary>
[ApiController]
[Route("Stingray/Wizarr")]
[Authorize]
public class WizarrController(WizarrClient wizarr, IUserManager userManager, IServerApplicationHost host) : ControllerBase
{
    /// <summary>The body for making an invitation.</summary>
    /// <param name="LinkDays">How long the link works: 1, 7 or 30 days; anything else is never.</param>
    /// <param name="AccessDays">How long the account lasts in days; 0 or less is unlimited.</param>
    /// <param name="People">How many people may use the link; 0 or less is unlimited.</param>
    /// <param name="LibraryIds">Wizarr library ids; empty means Wizarr's default.</param>
    /// <param name="Label">A note for yourself, shown in Wizarr.</param>
    /// <param name="LiveTv">Whether the account may use Live TV.</param>
    public sealed record InviteBody(int LinkDays = 7, int AccessDays = 0, int People = 1, int[]? LibraryIds = null, string? Label = null, bool LiveTv = true);

    /// <summary>When the signed-in person's access ends, if Wizarr manages it.</summary>
    /// <returns>Expires (UTC) or null, and the notice text when it's close.</returns>
    [HttpGet("Me")]
    public async Task<ActionResult> Me()
    {
        var config = Plugin.Instance?.Configuration;
        if (!Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var id) || userManager.GetUserById(id) is not { } user || !wizarr.IsConfigured || config?.WizarrExpiryNotices != true)
        {
            return Ok(new { Expires = (DateTime?)null, Text = (string?)null });
        }

        var expires = WizarrClient.ExpiryFor(await wizarr.UsersAsync(HttpContext.RequestAborted).ConfigureAwait(false), user.Username);
        var text = expires is { } e ? WizarrClient.ExpiryText(e, DateTime.UtcNow, config.WizarrNoticeDays, ServerName) : null;
        return Ok(new { Expires = expires, Text = text });
    }

    /// <summary>Wizarr's state for administrators: whether it answers, its servers and libraries.</summary>
    /// <returns>The state.</returns>
    [HttpGet("Status")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> Status()
    {
        if (!wizarr.IsConfigured)
        {
            return Ok(new { Configured = false, Message = "Wizarr isn't set up: add its address and an API key on Stingray Server's page." });
        }

        var servers = await wizarr.SendAsync(HttpMethod.Get, "/servers", null, HttpContext.RequestAborted).ConfigureAwait(false);
        if (!servers.Ok)
        {
            return Ok(new { Configured = true, Ok = false, Message = servers.Error });
        }

        var libraries = await wizarr.SendAsync(HttpMethod.Get, "/libraries", null, HttpContext.RequestAborted).ConfigureAwait(false);
        return Ok(new
        {
            Configured = true,
            Ok = true,
            Servers = ListOf(servers.Json, "servers").Select(s => new { Id = (int?)s["id"], Name = s["name"]?.ToString(), Type = s["server_type"]?.ToString() }),
            Libraries = ListOf(libraries.Json, "libraries").Select(l => new { Id = (int?)l["id"], Name = l["name"]?.ToString(), Server = l["server_id"]?.ToString() ?? l["server"]?.ToString() })
        });
    }

    /// <summary>Makes a Wizarr invitation for this Jellyfin server.</summary>
    /// <param name="body">The invitation.</param>
    /// <returns>The link to share, or why not.</returns>
    [HttpPost("Invite")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> Invite([FromBody] InviteBody body)
    {
        var servers = await wizarr.SendAsync(HttpMethod.Get, "/servers", null, HttpContext.RequestAborted).ConfigureAwait(false);
        if (!servers.Ok)
        {
            return StatusCode(502, new { Message = servers.Error });
        }

        var jellyfin = ListOf(servers.Json, "servers").FirstOrDefault(s => string.Equals(s["server_type"]?.ToString(), "jellyfin", StringComparison.OrdinalIgnoreCase));
        if (jellyfin?["id"] is not { } serverId)
        {
            return BadRequest(new { Message = "Wizarr has no Jellyfin server set up." });
        }

        var request = new JsonObject
        {
            ["server_ids"] = new JsonArray((int)serverId),
            ["expires_in_days"] = body.LinkDays is 1 or 7 or 30 ? body.LinkDays : null,
            ["duration"] = body.AccessDays > 0 ? body.AccessDays.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unlimited",
            ["allow_live_tv"] = body.LiveTv
        };
        if (body.People > 0)
        {
            request["max_people"] = body.People;
            request["unlimited"] = false;
        }
        else
        {
            request["unlimited"] = true;
        }

        if (body.LibraryIds is { Length: > 0 } libraries)
        {
            request["library_ids"] = new JsonArray(libraries.Select(l => (JsonNode)l).ToArray());
        }

        if (!string.IsNullOrWhiteSpace(body.Label))
        {
            request["label"] = body.Label.Trim();
        }

        var reply = await wizarr.SendAsync(HttpMethod.Post, "/invitations", request, HttpContext.RequestAborted).ConfigureAwait(false);
        if (!reply.Ok || reply.Json?["invitation"] is not JsonObject invitation)
        {
            return StatusCode(502, new { Message = reply.Error ?? "Wizarr didn't make the invitation." });
        }

        var code = invitation["code"]?.ToString() ?? string.Empty;
        var link = WizarrClient.InviteLink(invitation["url"]?.ToString() is { Length: > 0 } u ? u : "/j/" + code);
        wizarr.Forget();
        // The TVs show the link as a QR code (rows of 1s and 0s) to scan with a phone and send on
        return Ok(new { Code = code, Link = link, Expires = invitation["expires"]?.ToString(), Duration = invitation["duration"]?.ToString(), QrRows = Remote.QrCode.Rows(Remote.QrCode.Encode(link)) });
    }

    private string ServerName => string.IsNullOrWhiteSpace(host.FriendlyName) ? "this server" : host.FriendlyName;

    private static System.Collections.Generic.IEnumerable<JsonObject> ListOf(JsonNode? json, string name) =>
        (json is JsonArray direct ? direct : json?[name] as JsonArray)?.OfType<JsonObject>() ?? [];
}
