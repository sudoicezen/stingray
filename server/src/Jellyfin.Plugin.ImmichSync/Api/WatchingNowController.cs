using System;
using System.Linq;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.ImmichSync.Playback;
using Jellyfin.Plugin.ImmichSync.Remote;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// Watching now: what other people in the house are watching, so one can join them, starting at the same point
/// (each on their own; the other person's playback is never touched), or ask to watch together (Watch Together),
/// which the other person accepts on their TV. Jellyfin shows sessions only to administrators, so this hands each
/// person a filtered list: only people who let others see (Settings > Profile & Notices), and only titles the
/// asking person's own account may see.
/// </summary>
[ApiController]
[Route("Stingray/WatchingNow")]
[Authorize]
public class WatchingNowController(ISessionManager sessions, IUserManager users, ILibraryManager library, UserPrefService prefs, RemoteService remote) : ControllerBase
{
    private Guid UserId => Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var id) ? id : Guid.Empty;

    private static bool Enabled => Plugin.Instance?.Configuration.WatchingNowEnabled != false;

    /// <summary>Whether a person lets others see what they watch (their Stingray setting; on unless turned off).</summary>
    /// <param name="settings">Their Stingray settings, as kept on the server.</param>
    /// <returns>Whether they're shown.</returns>
    public static bool Shares(JsonNode? settings)
    {
        var value = settings?["stingray.shareWatching"];
        if (value is null)
        {
            return true;
        }

        var text = value.ToString().Trim();
        return !string.Equals(text, "false", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Who else is watching what, with how far in.</summary>
    /// <returns>Sessions: id, person, TV, title, position, whether Watch Together can be offered.</returns>
    [HttpGet]
    public ActionResult Get()
    {
        if (!Enabled)
        {
            return Ok(Array.Empty<object>());
        }

        var me = users.GetUserById(UserId);
        var myDevice = User.FindFirstValue("Jellyfin-DeviceId");
        if (me is null)
        {
            return Ok(Array.Empty<object>());
        }

        var list = sessions.Sessions
            .Where(s => s.NowPlayingItem is not null && s.DeviceId != myDevice && s.UserId != Guid.Empty)
            .Where(s => Shares(prefs.Get(s.UserId, "settings")))
            .Select(s => (Session: s, Item: library.GetItemById(s.NowPlayingItem!.Id)))
            .Where(x => x.Item is not null && x.Item.IsVisible(me))
            .Select(x => new
            {
                SessionId = x.Session.Id,
                x.Session.UserName,
                x.Session.DeviceName,
                ItemId = x.Item!.Id.ToString("N"),
                ItemType = x.Item.GetBaseItemKind().ToString(),
                x.Item.Name,
                SeriesName = (x.Item as MediaBrowser.Controller.Entities.TV.Episode)?.SeriesName,
                Season = x.Item.ParentIndexNumber,
                Episode = x.Item.IndexNumber,
                PositionTicks = x.Session.PlayState?.PositionTicks ?? 0,
                RunTimeTicks = x.Item.RunTimeTicks ?? 0,
                Paused = x.Session.PlayState?.IsPaused == true,
                Live = x.Item is MediaBrowser.Controller.LiveTv.LiveTvChannel,
                // Watch Together needs the other TV to be a Stingray TV (it asks there), and not a live channel
                CanTogether = x.Session.Client == "Stingray" && x.Item is not MediaBrowser.Controller.LiveTv.LiveTvChannel
            })
            .OrderBy(x => x.UserName)
            .ToList();
        return Ok(list);
    }

    /// <summary>Asks the person in a session to watch together: their TV shows the question, and opens a Watch Together group if they accept.</summary>
    /// <param name="sessionId">Their session.</param>
    /// <returns>The group name to look for, or why not.</returns>
    [HttpPost("Together")]
    public ActionResult Together([FromQuery] string sessionId)
    {
        if (!Enabled)
        {
            return StatusCode(403, new { Message = "Watching now is turned off in Stingray Server's settings." });
        }

        var me = users.GetUserById(UserId);
        var session = sessions.Sessions.FirstOrDefault(s => s.Id == sessionId);
        if (me is null || session?.NowPlayingItem is null || session.Client != "Stingray" || !Shares(prefs.Get(session.UserId, "settings")))
        {
            return NotFound(new { Message = "That TV isn't playing anything it can share right now." });
        }

        if (library.GetItemById(session.NowPlayingItem.Id) is not { } item || !item.IsVisible(me))
        {
            return NotFound(new { Message = "You can't see what's playing there." });
        }

        var group = $"{session.UserName} & {me.Username}";
        remote.SendToDevice(session.DeviceId, new RemoteCommand("together", item.Id.ToString("N"), item.GetBaseItemKind().ToString(), group, session.PlayState?.PositionTicks ?? 0, me.Username));
        return Ok(new { GroupName = group });
    }
}
