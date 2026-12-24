using System;
using System.IO;
using System.Linq;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.ImmichSync.Remote;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// The phone remote. The TV pairs (signed in as its user); the phone uses the pairing's secret token, so it needs no
/// Jellyfin sign-in, and can only search what that TV's user may see and send things to that one TV.
/// </summary>
[ApiController]
[Route("Stingray/Remote")]
public class RemoteController(RemoteService remote, IUserManager users, ILibraryManager library) : ControllerBase
{
    /// <summary>Called by a TV: a new pairing, with the phone page's address (also as QR code rows) and a code.</summary>
    /// <param name="server">The server address as the TV uses it, which phones on the same network can use too.</param>
    /// <returns>Url, Code, Rows, Minutes.</returns>
    [HttpPost("Pair")]
    [Authorize]
    public ActionResult Pair([FromQuery] string server)
    {
        if (Plugin.Instance?.Configuration.RemoteEnabled == false)
        {
            return StatusCode(403, new { Message = "The phone remote is turned off in Stingray Server's settings." });
        }

        if (!Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var userId) || DeviceId is not { } device)
        {
            return BadRequest(new { Message = "Unknown TV." });
        }

        var pairing = remote.Pair(userId, device, User.FindFirst("Jellyfin-Device")?.Value ?? "TV");
        var baseUrl = RemoteService.PhoneBase(Plugin.Instance?.Configuration.RemotePhoneUrl, server);
        var url = $"{baseUrl}/Stingray/Remote/Page?t={pairing.Token}";
        return Ok(new
        {
            Url = url,
            Short = $"{baseUrl}/Stingray/Remote/Page",
            pairing.Code,
            Rows = QrCode.Rows(QrCode.Encode(url)),
            Minutes = (int)RemoteService.Lifetime.TotalMinutes
        });
    }

    /// <summary>Called by a TV every few seconds while paired: what the phone sent.</summary>
    /// <returns>Paired, and the commands.</returns>
    [HttpGet("Commands")]
    [Authorize]
    public ActionResult Commands()
    {
        if (DeviceId is not { } device)
        {
            return Ok(new { Paired = false, Commands = Array.Empty<RemoteCommand>() });
        }

        return Ok(new { Paired = remote.IsPaired(device), Commands = remote.Take(device) });

    }

    /// <summary>Called by a TV: end its pairing.</summary>
    /// <returns>Nothing.</returns>
    [HttpPost("Unpair")]
    [Authorize]
    public ActionResult Unpair()
    {
        if (DeviceId is { } device)
        {
            remote.Unpair(device);
        }

        return NoContent();
    }

    /// <summary>The phone's page (no Jellyfin sign-in: the token in its address is the key).</summary>
    /// <returns>HTML.</returns>
    [HttpGet("Page")]
    [AllowAnonymous]
    public ActionResult Page()
    {
        var stream = GetType().Assembly.GetManifestResourceStream($"{typeof(Plugin).Namespace}.Configuration.remote.html");
        if (stream is null)
        {
            return NotFound();
        }

        using var reader = new StreamReader(stream);
        Response.Headers.CacheControl = "no-store";
        return Content(reader.ReadToEnd(), "text/html; charset=utf-8");
    }

    /// <summary>A phone typed the TV's 6-digit code instead of scanning: the token for it.</summary>
    /// <returns>Token and TV name, or 404.</returns>
    [HttpPost("Join")]
    [AllowAnonymous]
    public ActionResult Join([FromQuery] string code)
    {
        var pairing = remote.ByCode(code);
        return pairing is null ? NotFound(new { Message = "No TV shows that code. Open Phone Remote on the TV for a new one." }) : Ok(new { pairing.Token, Tv = pairing.DeviceName });
    }

    /// <summary>Which TV this phone is paired with.</summary>
    /// <returns>Tv, User and minutes left.</returns>
    [HttpGet("Hello")]
    [AllowAnonymous]
    public ActionResult Hello([FromQuery] string t)
    {
        var pairing = remote.ByToken(t);
        if (pairing is null)
        {
            return NotFound(new { Message = "This pairing has ended. Open Phone Remote on the TV and scan again." });
        }

        return Ok(new { Tv = pairing.DeviceName, User = users.GetUserById(pairing.UserId)?.Username, Minutes = (int)(pairing.Expires - DateTimeOffset.UtcNow).TotalMinutes });
    }

    /// <summary>Searches what the TV's user may see: films, shows, episodes, channels and music.</summary>
    /// <returns>Up to 40 items.</returns>
    [HttpGet("Search")]
    [AllowAnonymous]
    public ActionResult Search([FromQuery] string t, [FromQuery] string q)
    {
        var pairing = remote.ByToken(t);
        var user = pairing is null ? null : users.GetUserById(pairing.UserId);
        if (user is null)
        {
            return NotFound(new { Message = "This pairing has ended. Open Phone Remote on the TV and scan again." });
        }

        if (string.IsNullOrWhiteSpace(q))
        {
            return Ok(Array.Empty<object>());
        }

        var items = library.GetItemList(new InternalItemsQuery(user)
        {
            SearchTerm = q.Trim(),
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Episode, BaseItemKind.TvChannel, BaseItemKind.MusicAlbum, BaseItemKind.Audio],
            Recursive = true,
            Limit = 40
        });
        return Ok(items.Select(i => new
        {
            Id = i.Id.ToString("N"),
            i.Name,
            Type = i.GetBaseItemKind().ToString(),
            Year = i.ProductionYear,
            Detail = i is Episode e ? $"{e.SeriesName} · S{e.ParentIndexNumber}E{e.IndexNumber}" : null,
            Image = $"/Items/{i.Id:N}/Images/Primary?maxHeight=240&quality=80"
        }));
    }

    /// <summary>Sends something to the TV: "play" it, or "open" its page.</summary>
    /// <returns>Nothing, or 404 when the pairing has ended.</returns>
    [HttpPost("Send")]
    [AllowAnonymous]
    public ActionResult Send([FromQuery] string t, [FromQuery] string itemId, [FromQuery] string action = "play")
    {
        var pairing = remote.ByToken(t);
        var user = pairing is null ? null : users.GetUserById(pairing.UserId);
        if (pairing is null || user is null)
        {
            return NotFound(new { Message = "This pairing has ended. Open Phone Remote on the TV and scan again." });
        }

        // Only what that user may see
        if (!Guid.TryParse(itemId, out var id) || library.GetItemById(id) is not { } item || !item.IsVisible(user))
        {
            return NotFound(new { Message = "Not found." });
        }

        remote.Send(pairing, new RemoteCommand(action == "open" ? "open" : "play", id.ToString("N"), item.GetBaseItemKind().ToString(), item.Name));
        return NoContent();
    }

    private string? DeviceId => User.FindFirst("Jellyfin-DeviceId")?.Value is { Length: > 0 } d ? d : null;
}
