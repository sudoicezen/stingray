using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Stations;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// Stations: TV channels made from the library (see <see cref="StationService"/>). People see the stations they may
/// watch, with what is on and from which minute; administrators manage them. Nothing answers while stations are off.
/// </summary>
[ApiController]
[Route("Stingray/Stations")]
[Authorize]
public class StationsController(StationService stations, StationStream streamer, IUserManager users) : ControllerBase
{
    /// <summary>The stations tuner's channel list, for Jellyfin's Live TV (the address carries the tuner's secret).</summary>
    /// <param name="key">The tuner's secret.</param>
    /// <returns>M3U.</returns>
    [HttpGet("Tuner/{key}/stations.m3u")]
    [AllowAnonymous]
    public ActionResult TunerPlaylist([FromRoute] string key)
    {
        if (!TunerKeyOk(key))
        {
            return NotFound();
        }

        var baseUrl = $"{Request.Scheme}://{Request.Host}{Request.PathBase}{StationTuner.PathPrefix}{key}";
        return Content(StationTuner.Playlist(stations.GuideChannels(), baseUrl, StationService.Group), "audio/x-mpegurl");
    }

    /// <summary>The stations tuner's programme guide (XMLTV).</summary>
    /// <param name="key">The tuner's secret.</param>
    /// <returns>XMLTV.</returns>
    [HttpGet("Tuner/{key}/guide.xml")]
    [AllowAnonymous]
    public ActionResult TunerGuide([FromRoute] string key)
    {
        if (!TunerKeyOk(key))
        {
            return NotFound();
        }

        var from = DateTime.UtcNow.AddHours(-6);
        return Content(StationTuner.Guide(stations.GuideChannels(), id => stations.Slots(id).Where(s => s.End > from), stations.ProgrammeInfo), "application/xml");
    }

    /// <summary>A station as a live stream (MPEG-TS), for Jellyfin's Live TV.</summary>
    /// <param name="key">The tuner's secret.</param>
    /// <param name="id">The station.</param>
    /// <returns>An endless stream.</returns>
    [HttpGet("Tuner/{key}/{id}/stream.ts")]
    [AllowAnonymous]
    public async Task TunerStream([FromRoute] string key, [FromRoute] string id)
    {
        if (!TunerKeyOk(key) || !stations.GuideChannels().Any(c => c.Id == id))
        {
            Response.StatusCode = 404;
            return;
        }

        Response.StatusCode = 200;
        Response.ContentType = "video/mp2t";
        Response.Headers.CacheControl = "no-cache";
        await Response.StartAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        await streamer.RunAsync(id, Response.Body, HttpContext.RequestAborted).ConfigureAwait(false);
    }

    private static bool TunerKeyOk(string key) =>
        StationService.Enabled && key.Length > 0 && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(key), System.Text.Encoding.UTF8.GetBytes(StationService.TunerKey));

    private Guid UserId => Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var id) ? id : Guid.Empty;

    /// <summary>The stations this person may watch, with what is on now and next.</summary>
    /// <returns>Stations in guide order.</returns>
    [HttpGet]
    public ActionResult List()
    {
        if (!StationService.Enabled)
        {
            return NotFound();
        }

        if (users.GetUserById(UserId) is not { } user)
        {
            return Unauthorized();
        }

        var now = DateTime.UtcNow;
        var list = stations.Channels()
            .Where(c => StationService.OnAir(c, now) && stations.VisibleTo(c.Id, user, now))
            .OrderBy(c => c.Number)
            .Select(c =>
            {
                var (on, next) = stations.At(c.Id, now);
                return new { c.Id, c.Name, c.Number, Now = Programme(on, now), Next = Programme(next, now) };
            });
        return Ok(list);
    }

    /// <summary>What is on one station now: the film or episode and the second to start it from.</summary>
    /// <param name="id">The station id.</param>
    /// <returns>The programme on and the next one.</returns>
    [HttpGet("{id}/Now")]
    public ActionResult Now([FromRoute] string id)
    {
        if (Allowed(id) is { } refusal)
        {
            return refusal;
        }

        var now = DateTime.UtcNow;
        var (on, next) = stations.At(id, now);
        return on is null ? NotFound() : Ok(new { Now = Programme(on, now), Next = Programme(next, now) });
    }

    /// <summary>A station's programmes from now.</summary>
    /// <param name="id">The station id.</param>
    /// <param name="hours">How far ahead (1 to 72, default 24).</param>
    /// <returns>Programmes in order.</returns>
    [HttpGet("{id}/Schedule")]
    public ActionResult Schedule([FromRoute] string id, [FromQuery] int hours = 24)
    {
        if (Allowed(id) is { } refusal)
        {
            return refusal;
        }

        var now = DateTime.UtcNow;
        var until = now.AddHours(Math.Clamp(hours, 1, 72));
        return Ok(stations.Slots(id).Where(s => s.End > now && s.Start < until).Select(s => Programme(s, now)));
    }

    /// <summary>Administrators: the stations, their settings and what the planner last did.</summary>
    /// <returns>The station list with each station's hours of content and how far it is planned.</returns>
    [HttpGet("Admin")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult Admin()
    {
        var list = stations.List();
        return Ok(new
        {
            StationService.Enabled,
            stations.Status,
            Zone = StationService.Zone.DisplayName,
            Channels = stations.Channels().OrderBy(c => c.Number).Select(c => new
            {
                Channel = c,
                BuiltIn = c.Id.StartsWith(StationService.BuiltInPrefix, StringComparison.Ordinal),
                Hours = Math.Round(stations.Hours(c)),
                PlannedUntil = stations.Slots(c.Id).LastOrDefault()?.End,
                OnAir = StationService.OnAir(c, DateTime.UtcNow)
            }),
            list.SeasonalAdd,
            list.SeasonalRemove
        });
    }

    /// <summary>Administrators: station numbers against the live line-up (clear, or a free block to use).</summary>
    /// <returns>Start, Clear, Suggested, LiveCount, LiveLowest, LiveHighest, Clashes.</returns>
    [HttpGet("Admin/Numbers")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult Numbers() => Ok(stations.Numbers());

    /// <summary>Administrators: starter stations for this library (not saved).</summary>
    /// <returns>The proposals with their hours of content.</returns>
    [HttpPost("Admin/Propose")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult Propose() => Ok(stations.Propose());

    /// <summary>Administrators: saves the station list (stations added, changed or removed) and plans them.</summary>
    /// <param name="list">The whole list.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>No content.</returns>
    [HttpPost("Admin/Channels")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> Save([FromBody] StationList list, CancellationToken cancellationToken)
    {
        if (list.Channels.GroupBy(c => c.Number).Any(g => g.Count() > 1))
        {
            return BadRequest("Two stations have the same number.");
        }

        foreach (var c in list.Channels.Where(c => string.IsNullOrWhiteSpace(c.Id)))
        {
            c.Id = Guid.NewGuid().ToString("N");
        }

        await stations.SaveListAsync(list, cancellationToken).ConfigureAwait(false);
        return NoContent();
    }

    /// <summary>Administrators: plans every station again from the end of what is on now.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>What the planner did.</returns>
    [HttpPost("Admin/Replan")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> Replan(CancellationToken cancellationToken)
    {
        await stations.PlanAsync(true, cancellationToken).ConfigureAwait(false);
        return Ok(new { stations.Status });
    }

    /// <summary>Administrators: one station's day, for a preview (today, or a later planned day).</summary>
    /// <param name="id">The station id.</param>
    /// <param name="day">0 for today, 1 for tomorrow, up to the days planned.</param>
    /// <returns>That day's programmes with local start times.</returns>
    [HttpGet("Admin/{id}/Preview")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult Preview([FromRoute] string id, [FromQuery] int day = 0)
    {
        var zone = StationService.Zone;
        var today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone).Date.AddDays(Math.Clamp(day, 0, 7));
        var start = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(today, DateTimeKind.Unspecified), zone);
        var end = start.AddDays(1);
        return Ok(stations.Slots(id).Where(s => s.End > start && s.Start < end).Select(s => new
        {
            Time = TimeZoneInfo.ConvertTimeFromUtc(s.Start, zone).ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture),
            s.Title,
            s.Subtitle,
            Minutes = (int)(s.End - s.Start).TotalMinutes,
            s.Seasonal
        }));
    }

    private ActionResult? Allowed(string id)
    {
        if (!StationService.Enabled)
        {
            return NotFound();
        }

        if (users.GetUserById(UserId) is not { } user)
        {
            return Unauthorized();
        }

        var now = DateTime.UtcNow;
        var channel = stations.Channels().FirstOrDefault(c => c.Id == id);
        return channel is null || !StationService.OnAir(channel, now) || !stations.VisibleTo(id, user, now) ? NotFound() : null;
    }

    // A programme for the TVs: the item, its times, and the second to start from now
    private static object? Programme(StationSlot? slot, DateTime now) => slot is null ? null : new
    {
        slot.ItemId,
        slot.Title,
        slot.Subtitle,
        slot.Start,
        slot.End,
        OffsetSeconds = Math.Max(0, (int)(now - slot.Start).TotalSeconds),
        slot.Seasonal
    };
}
