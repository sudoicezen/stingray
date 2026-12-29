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
public class HandoffController(RemoteService remote, ISessionManager sessions, IUserManager users, ILibraryManager library, Jellyfin.Plugin.ImmichSync.Playback.UserPrefService prefs, MediaBrowser.Common.Net.INetworkManager network) : ControllerBase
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
        var atHome = AtHome();
        return Ok(sessions.Sessions
            .Where(s => IsStingrayTv(s.Client) && s.DeviceId != me && now - s.LastActivityDate < TimeSpan.FromMinutes(10) && MaySendTo(s.UserId, atHome))
            .GroupBy(s => s.DeviceId)
            .Select(g => g.OrderByDescending(s => s.LastActivityDate).First())
            .OrderBy(s => s.DeviceName)
            .Select(s => new { s.DeviceId, s.DeviceName, s.UserName, Playing = s.UserId == UserId || WatchingNowController.Shares(prefs.Get(s.UserId, "settings")) ? s.NowPlayingItem?.Name : null }));
    }

    private Guid UserId => Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id) ? id : Guid.Empty;

    /// <summary>
    /// Whose TVs this person may send to: their own anywhere; other people's (a household's other TVs) only from a
    /// device on the home network, so someone elsewhere can't put things on, or see, the TVs in the house.
    /// </summary>
    private bool MaySendTo(Guid tvUser, bool atHome) => tvUser == UserId || atHome;

    private bool AtHome()
    {
        var address = HttpContext.Connection.RemoteIpAddress;
        if (address is null)
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return network.IsInLocalNetwork(address);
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

        var atHome = AtHome();
        var session = sessions.Sessions.FirstOrDefault(s => IsStingrayTv(s.Client) && s.DeviceId == target && MaySendTo(s.UserId, atHome));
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
