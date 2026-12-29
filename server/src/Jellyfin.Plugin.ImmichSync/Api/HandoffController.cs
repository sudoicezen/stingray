using System;
using System.Linq;
using Jellyfin.Plugin.ImmichSync.Remote;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// Hand-off: send what's playing on one TV to another Stingray TV, which picks it up at the same point (or on the same
/// channel). The other TV collects it with the phone remote's command queue, within a few seconds.
/// </summary>
[ApiController]
[Route("Stingray/Handoff")]
[Authorize]
public class HandoffController(RemoteService remote, ISessionManager sessions, IUserManager users, ILibraryManager library) : ControllerBase
{
    /// <summary>Whether a Jellyfin client is a Stingray TV app that collects hand-offs: Stingray for Roku ("Stingray")
    /// or Stingray for Android TV ("Stingray Android TV", with " (debug)" on test builds). Not Stingray Web.</summary>
    /// <param name="client">The session's client name.</param>
    /// <returns>Whether it is.</returns>
    public static bool IsStingrayTv(string? client) =>
        client == "Stingray" || (client?.StartsWith("Stingray Android TV", StringComparison.Ordinal) ?? false);

    /// <summary>The other Stingray TVs in use in the last 10 minutes.</summary>
    /// <returns>TVs: device id, name, who is signed in, what's playing.</returns>
    [HttpGet("Targets")]
    public ActionResult Targets()
    {
        var me = User.FindFirst("Jellyfin-DeviceId")?.Value;
        var now = DateTime.UtcNow;
        return Ok(sessions.Sessions
            .Where(s => IsStingrayTv(s.Client) && s.DeviceId != me && now - s.LastActivityDate < TimeSpan.FromMinutes(10))
            .GroupBy(s => s.DeviceId)
            .Select(g => g.OrderByDescending(s => s.LastActivityDate).First())
            .OrderBy(s => s.DeviceName)
            .Select(s => new { s.DeviceId, s.DeviceName, s.UserName, Playing = s.NowPlayingItem?.Name }));
    }

    /// <summary>Sends an item (film, episode, recording or channel) to another TV, to play from the given point.</summary>
    /// <returns>Nothing, or why not.</returns>
    [HttpPost]
    public ActionResult Send([FromQuery] string target, [FromQuery] string itemId, [FromQuery] long ticks = 0)
    {
        if (Plugin.Instance?.Configuration.HandoffEnabled == false)
        {
            return StatusCode(403, new { Message = "Hand-off is turned off in Stingray Server's settings." });
        }

        var session = sessions.Sessions.FirstOrDefault(s => IsStingrayTv(s.Client) && s.DeviceId == target);
        if (session is null)
        {
            return NotFound(new { Message = "That TV isn't using Stingray right now." });
        }

        // Only what the other TV's user may see
        var viewer = users.GetUserById(session.UserId);
        if (!Guid.TryParse(itemId, out var id) || library.GetItemById(id) is not { } item || viewer is null || !item.IsVisible(viewer))
        {
            return NotFound(new { Message = "The person on that TV can't see this." });
        }

        var from = User.FindFirst("Jellyfin-Device")?.Value ?? "another TV";
        remote.SendToDevice(target, new RemoteCommand("play", id.ToString("N"), item.GetBaseItemKind().ToString(), item.Name, Math.Max(0, ticks), from));
        return NoContent();
    }
}
