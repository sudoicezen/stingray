using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using Jellyfin.Plugin.ImmichSync.Live;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// My Local Channels: a person's ZIP code (kept with their alerts), the local stations near it and which channels
/// carry them, adding the missing ones to Dispatcharr when the administrator allows it, putting them in the person's
/// favourites, and the channel list for the guide's Local filter.
/// </summary>
[ApiController]
[Route("Stingray/Locals")]
[Authorize]
public class LocalsController(ReminderService reminders, LocalChannels locals, LocalUpkeep upkeep, IUserManager users, IUserDataManager userData) : ControllerBase
{
    /// <summary>What a person saves.</summary>
    /// <param name="Zip">Their ZIP code (five digits), or empty to forget it.</param>
    public sealed record ZipBody(string? Zip);

    private Guid UserId => Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var id) ? id : Guid.Empty;

    /// <summary>The person's ZIP code and their local stations.</summary>
    /// <returns>Zip, CanAdd, Status, Stations.</returns>
    [HttpGet]
    public ActionResult Get() => users.GetUserById(UserId) is { } user ? Ok(Describe(user, reminders.For(UserId).Zip)) : Unauthorized();

    /// <summary>Saves the person's ZIP code; missing stations are added to Dispatcharr when allowed.</summary>
    /// <param name="body">The ZIP code.</param>
    /// <returns>As <see cref="Get"/>.</returns>
    [HttpPost]
    public ActionResult Save([FromBody] ZipBody body)
    {
        if (users.GetUserById(UserId) is not { } user)
        {
            return Unauthorized();
        }

        var zip = (body.Zip ?? string.Empty).Trim();
        if (zip.Length > 0 && !LocalStations.KnownZip(zip))
        {
            return BadRequest(new { Error = "That isn't a US ZIP code we know." });
        }

        reminders.SetZip(UserId, zip);
        if (zip.Length > 0)
        {
            var missing = locals.Match(zip, null).Where(m => m.Channel is null && m.Station.Kind != "low").Select(m => m.Station).ToList();
            locals.StartAdding(zip, missing);
        }

        return Ok(Describe(user, zip));
    }

    /// <summary>Adds the person's local channels to their favourites (or takes them out).</summary>
    /// <param name="remove">Take them out instead.</param>
    /// <returns>How many changed.</returns>
    [HttpPost("Favorites")]
    public ActionResult Favorites([FromQuery] bool remove = false)
    {
        if (users.GetUserById(UserId) is not { } user)
        {
            return Unauthorized();
        }

        var zip = reminders.For(UserId).Zip;
        var changed = 0;
        foreach (var match in locals.Match(zip, user).Where(m => m.Channel is not null))
        {
            var data = userData.GetUserData(user, match.Channel!);
            if (data is not null && data.IsFavorite == remove)
            {
                data.IsFavorite = !remove;
                userData.SaveUserData(user, match.Channel!, data, MediaBrowser.Model.Entities.UserDataSaveReason.UpdateUserRating, CancellationToken.None);
                changed++;
            }
        }

        return Ok(new { Changed = changed });
    }

    /// <summary>The ids of the person's local channels, for the guide's Local filter.</summary>
    /// <returns>Channel ids.</returns>
    [HttpGet("Channels")]
    public ActionResult Channels()
    {
        if (users.GetUserById(UserId) is not { } user)
        {
            return Unauthorized();
        }

        var zip = reminders.For(UserId).Zip;
        return Ok(zip.Length == 0 ? [] : locals.Match(zip, user).Where(m => m.Channel is not null).Select(m => m.Channel!.Id.ToString("N")).ToList());
    }

    /// <summary>What to remove.</summary>
    /// <param name="Ids">Dispatcharr channel ids, or none for every unused station.</param>
    public sealed record RemoveBody(int[]? Ids);

    /// <summary>Other areas' local channels, which Stingray leaves out of this person's guide unless they choose to see them.</summary>
    /// <returns>Channel ids (no dashes).</returns>
    [HttpGet("Hidden")]
    public ActionResult Hidden() => Ok(upkeep.HiddenFor(UserId));

    /// <summary>Local stations nobody needs any more (administrator).</summary>
    /// <param name="ct">Cancellation.</param>
    /// <returns>Stations, AutoRemove, LastResult.</returns>
    [HttpGet("Unused")]
    [Authorize(Policy = "RequiresElevation")]
    public async System.Threading.Tasks.Task<ActionResult> Unused(CancellationToken ct)
    {
        try
        {
            return Ok(new { Stations = await upkeep.UnusedAsync(ct).ConfigureAwait(false), AutoRemove = Plugin.Instance?.Configuration.LocalsRemoveUnused == true, upkeep.LastResult });
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or System.Threading.Tasks.TaskCanceledException)
        {
            return Ok(new { Stations = Array.Empty<UnusedStation>(), AutoRemove = false, LastResult = "Couldn't ask Dispatcharr: " + ex.Message });
        }
    }

    /// <summary>Removes unused local stations from Dispatcharr now (administrator).</summary>
    /// <param name="body">Which, or all.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>Removed.</returns>
    [HttpPost("Unused")]
    [Authorize(Policy = "RequiresElevation")]
    public async System.Threading.Tasks.Task<ActionResult> RemoveUnused([FromBody] RemoveBody? body, CancellationToken ct) =>
        Ok(new { Removed = await upkeep.RemoveUnusedAsync(body?.Ids is { Length: > 0 } ids ? ids : null, ct).ConfigureAwait(false) });

    /// <summary>An area's local stations for the administrator: which are in the line-up, which are missing.</summary>
    /// <param name="zip">The ZIP code.</param>
    /// <returns>As <see cref="Get"/>, for every channel.</returns>
    [HttpGet("Area")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult Area([FromQuery] string zip) =>
        LocalStations.KnownZip(zip) ? Ok(Describe(null, zip)) : BadRequest(new { Error = "That isn't a US ZIP code we know." });

    /// <summary>Adds an area's missing stations to Dispatcharr now (administrator).</summary>
    /// <param name="zip">The ZIP code.</param>
    /// <returns>As <see cref="Get"/>.</returns>
    [HttpPost("Area")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult AddArea([FromQuery] string zip)
    {
        if (!LocalStations.KnownZip(zip))
        {
            return BadRequest(new { Error = "That isn't a US ZIP code we know." });
        }

        var missing = locals.Match(zip, null).Where(m => m.Channel is null).Select(m => m.Station).ToList();
        if (!locals.StartAdding(zip, missing) && locals.CanAdd)
        {
            // Nothing to add: still correct the local stations' guides
            _ = System.Threading.Tasks.Task.Run(() => locals.AssignGuidesAsync(CancellationToken.None));
        }

        return Ok(Describe(null, zip));
    }

    private object Describe(Jellyfin.Database.Implementations.Entities.User? user, string zip)
    {
        var matches = zip.Length == 0 ? [] : locals.Match(zip, user);
        return new
        {
            Zip = zip,
            locals.CanAdd,
            Status = zip.Length == 0 ? null : locals.Status(zip),
            Stations = matches.Select(m => new
            {
                m.Station.Call,
                Network = LocalStations.Network(m.Station),
                Virtual = m.Station.Virtual,
                City = m.Station.City,
                State = m.Station.State,
                m.Miles,
                Power = m.Station.Kind,
                InLineup = m.Channel is not null,
                ChannelId = m.Channel?.Id.ToString("N"),
                ChannelName = m.Channel?.Name,
                ChannelNumber = m.Channel?.Number,
                Favorite = m.Channel is not null && user is not null && userData.GetUserData(user, m.Channel)?.IsFavorite == true
            })
        };
    }
}
