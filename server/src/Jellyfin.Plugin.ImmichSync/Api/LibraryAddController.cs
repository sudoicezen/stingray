using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.ImmichSync.LibraryAdd;
using Jellyfin.Plugin.ImmichSync.Seerr;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// Add On Demand titles to the library (when the administrator has switched it on): a film's or episode's state and
/// the Add button for the TVs, and the list, cancelling and a setup check for the plugin page.
/// </summary>
[ApiController]
[Route("Stingray/LibraryAdd")]
[Authorize]
public class LibraryAddController(ProviderDownloads downloads, SeerrClient seerr, Live.OnDemandLibraries onDemand, ILibraryManager library, IUserManager users) : ControllerBase
{
    private Guid UserId => Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var id) ? id : Guid.Empty;

    /// <summary>Whether this person can add a film or episode, and how it's going if it was asked for.</summary>
    /// <param name="itemId">The film or episode.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>CanAdd, Why, State, Message.</returns>
    [HttpGet("Item")]
    public async Task<ActionResult> Item([FromQuery] Guid itemId, CancellationToken ct)
    {
        if (!ProviderDownloads.IsReady || library.GetItemById(itemId) is not { } item)
        {
            return Ok(new { CanAdd = false, Why = "Adding to the library isn't switched on.", State = string.Empty, Message = string.Empty });
        }

        var (job, why) = downloads.JobForItem(item);
        if (job is not null && onDemand.Twin(itemId) is { IsOnDemand: true })
        {
            (job, why) = (null, "Your library already has its own copy.");
        }

        var existing = job is null ? null : downloads.JobFor(job.Key);
        var allowed = await AllowedAsync(job?.Kind ?? "movie", ct).ConfigureAwait(false);
        return Ok(new
        {
            CanAdd = job is not null && allowed && existing is not { State: not ("failed" or "cancelled") },
            Why = job is null ? why : allowed ? string.Empty : "Your account can't add titles (ask for request rights in Seerr).",
            State = existing?.State ?? string.Empty,
            Message = existing?.Message ?? string.Empty
        });
    }

    /// <summary>Adds a film or episode to the library: queued to download, then Radarr/Sonarr import it.</summary>
    /// <param name="itemId">The film or episode.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>State and Message.</returns>
    [HttpPost("Item")]
    public async Task<ActionResult> Add([FromQuery] Guid itemId, CancellationToken ct)
    {
        if (!ProviderDownloads.IsReady || library.GetItemById(itemId) is not { } item)
        {
            return BadRequest(new { Error = "Adding to the library isn't switched on." });
        }

        var (job, why) = downloads.JobForItem(item);
        if (job is null)
        {
            return BadRequest(new { Error = why });
        }

        if (!await AllowedAsync(job.Kind, ct).ConfigureAwait(false))
        {
            return StatusCode(403, new { Error = "Your account can't add titles (ask for request rights in Seerr)." });
        }

        job.AskedBy = users.GetUserById(UserId)?.Username ?? "someone";
        var queued = downloads.Enqueue(job);
        return Ok(new { queued.State, queued.Message });
    }

    /// <summary>Every title asked for, newest first (administrator).</summary>
    /// <returns>The jobs.</returns>
    [HttpGet("Queue")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult Queue() => Ok(downloads.Jobs().Select(j => new { j.Id, j.Name, j.Kind, j.State, j.Message, j.AskedBy, j.Bytes, j.Total, j.Added, j.Finished }));

    /// <summary>Cancels a title (administrator).</summary>
    /// <param name="id">The job's id.</param>
    /// <returns>Cancelled.</returns>
    [HttpPost("Cancel")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult Cancel([FromQuery] string id) => Ok(new { Cancelled = downloads.Cancel(id) });

    /// <summary>Checks Radarr, Sonarr and the drop folder (administrator).</summary>
    /// <param name="ct">Cancellation.</param>
    /// <returns>Result, in words.</returns>
    [HttpPost("Test")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> Test(CancellationToken ct) => Ok(new { Result = await downloads.TestAsync(ct).ConfigureAwait(false) });

    // Administrators, and people Seerr lets request films (for a film) or series (for an episode)
    private async Task<bool> AllowedAsync(string kind, CancellationToken ct)
    {
        var user = users.GetUserById(UserId);
        if (user is null)
        {
            return false;
        }

        if (user.HasPermission(PermissionKind.IsAdministrator))
        {
            return true;
        }

        if (!seerr.IsConfigured || await seerr.FindUserAsync(UserId, ct).ConfigureAwait(false) is not { } seerrUser)
        {
            return false;
        }

        return kind == "movie" ? seerrUser.CanRequestMovies : seerrUser.CanRequestShows;
    }
}
