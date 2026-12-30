using System;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Live;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.LiveTv;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>What Stingray's DVR screen needs beyond Jellyfin's own timers: space left for recordings and the TV service's stream limit.</summary>
[ApiController]
[Route("Stingray/Recordings")]
[Authorize]
public class RecordingsController(IConfigurationManager configuration, DispatcharrClient dispatcharr, MediaBrowser.Controller.IServerApplicationHost host, Updates.UpdateService updates, EpisodeGuard guard, EpisodeLookup lookup, SafeRestart safeRestart, EpisodeArrivals arrivals, Wizarr.WizarrClient wizarr, MediaBrowser.Controller.Library.IUserManager userManager, WatcherAlerts watcherAlerts, NightPlan nightPlan) : ControllerBase
{
    /// <summary>Recordings holding under 80% of what that show's airings run in the guide.</summary>
    /// <returns>Item ids with the minutes recorded and expected.</returns>
    [HttpGet("Incomplete")]
    public ActionResult Incomplete() => Ok(lookup.FindIncomplete());

    /// <summary>A guide entry's episode: whether the library has it (or only an incomplete copy), and its airings from now on, with what's set to record.</summary>
    /// <param name="programId">The guide entry.</param>
    /// <returns>The episode, or 404.</returns>
    [HttpGet("Episode/{programId}")]
    public async Task<ActionResult> Episode([FromRoute] Guid programId)
    {
        var info = await lookup.GetEpisodeAsync(programId, HttpContext.RequestAborted).ConfigureAwait(false);
        return info is null ? NotFound() : Ok(info);
    }

    /// <summary>
    /// The recording history, TiVo style: airings of series recordings that won't record and why (another airing of
    /// the episode is recorded, it's already in the library), and ones brought back. Newest first.
    /// </summary>
    /// <param name="limit">At most this many.</param>
    /// <returns>The guard's last result and its history.</returns>
    [HttpGet("History")]
    public ActionResult History([FromQuery] int limit = 100)
    {
        return Ok(new { guard.LastResult, Enabled = Plugin.Instance?.Configuration.EpisodeGuardEnabled != false, Items = guard.History.Take(Math.Clamp(limit, 1, 300)) });
    }

    /// <summary>Runs the episode guard now (after changing a series recording).</summary>
    /// <returns>No content.</returns>
    [HttpPost("Guard/Run")]
    public async Task<ActionResult> RunGuard()
    {
        await guard.RunAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        return Ok(new { guard.LastResult });
    }

    /// <summary>
    /// Things worth a note on the TVs: the recordings folder nearly full, the TV service (Dispatcharr) not answering,
    /// Jellyfin waiting to restart after an update. Each comes with a key, so a TV shows it once until it changes.
    /// </summary>
    /// <returns>Notices.</returns>
    [HttpGet("/Stingray/Server/Notices")]
    public async Task<ActionResult> ServerNotices()
    {
        var notices = new System.Collections.Generic.List<object>();
        var config = Plugin.Instance?.Configuration;
        if (config?.ServerNoticesEnabled == false)
        {
            return Ok(notices);
        }

        var (free, _) = Space();
        var lowGb = Math.Max(1, config?.DvrLowSpaceGb ?? 50);
        if (free is { } f && f < lowGb * 1024L * 1024 * 1024)
        {
            var left = f / 1073741824;
            notices.Add(new { Key = $"space-{left / 10}", Kind = "space", Text = $"The recordings folder is nearly full: {left} GB left. New recordings may fail." });
        }

        if (dispatcharr.IsConfigured && await dispatcharr.GetStatusAsync(HttpContext.RequestAborted).ConfigureAwait(false) is null)
        {
            notices.Add(new { Key = "dispatcharr", Kind = "tv", Text = "The TV service (Dispatcharr) isn't answering, so live channels may not start." });
        }

        if (host.HasPendingRestart)
        {
            // An administrator restarting now would cut a recording in two: say so
            var recording = await safeRestart.RecordingAsync(HttpContext.RequestAborted).ConfigureAwait(false);
            if (recording.Count > 0 && User.IsInRole("Administrator"))
            {
                var last = recording.Max(r => r.End);
                var minutes = Math.Max(1, (int)Math.Ceiling((last - DateTime.UtcNow).TotalMinutes));
                notices.Add(new { Key = $"restart-rec-{last:HHmm}", Kind = "restart", Text = $"Jellyfin is waiting to restart for an update, and {recording.Count} recording{(recording.Count == 1 ? " is" : "s are")} under way for another {minutes} min. Restarting now cuts {(recording.Count == 1 ? "it" : "them")} in two: use Restart when it's safe on the Stingray Server page." });
            }
            else
            {
                notices.Add(new { Key = "restart", Kind = "restart", Text = "Jellyfin will restart soon to finish an update. Playback may stop for a minute." });
            }
        }

        // The night plan's morning summary: administrators, once, for twelve hours after it's written
        if (NightPlan.Enabled && User.IsInRole("Administrator") && nightPlan.Last is { } night && DateTime.UtcNow - night.At < TimeSpan.FromHours(12))
        {
            notices.Add(new { Key = "night-" + night.At.ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture), Kind = "tv", Heading = "Overnight", Hint = "The control room has the details", Text = night.Summary });
        }

        // Dispatcharr's watchers (Guide Watchdog, Stream Guard): administrators only
        if (WatcherAlerts.Enabled && User.IsInRole("Administrator"))
        {
            foreach (var alert in watcherAlerts.Open())
            {
                notices.Add(new { Key = "watch-" + alert.Key, Kind = "tv", Heading = alert.Source, Hint = "From Dispatcharr", Text = alert.Text });
            }
        }

        // New episodes of the shows this person watches (told once, on the first of their TVs that asks)
        if (config?.EpisodeNoticesEnabled != false && Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var userId))
        {
            foreach (var news in arrivals.TakeFor(userId))
            {
                notices.Add(new { Key = "ep-" + Guid.NewGuid().ToString("N"), Kind = "episode", Heading = "New episode", Hint = "In your library now", Text = EpisodeArrivals.Text(news) });
            }
        }

        // Access ending soon (Wizarr manages it): told once a day until it's extended or ends
        if (config?.WizarrExpiryNotices == true && wizarr.IsConfigured && Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var me) && userManager.GetUserById(me) is { } person)
        {
            var expires = Wizarr.WizarrClient.ExpiryFor(await wizarr.UsersAsync(HttpContext.RequestAborted).ConfigureAwait(false), person.Username);
            var serverName = string.IsNullOrWhiteSpace(host.FriendlyName) ? "this server" : host.FriendlyName;
            if (expires is { } e && Wizarr.WizarrClient.ExpiryText(e, DateTime.UtcNow, config.WizarrNoticeDays, serverName) is { } text)
            {
                notices.Add(new { Key = $"access-{e:yyyyMMdd}-{DateTime.UtcNow:yyyyMMdd}", Kind = "access", Heading = "Your access", Text = text });
            }
        }

        // Administrators hear about a newer Stingray (this TV's app, or the server plugin)
        if (User.IsInRole("Administrator"))
        {
            var newestApp = new[] { updates.Latest?.App, updates.Dropped()?.Version }.Where(v => v is not null).Max();
            var thisTv = Updates.ReleaseInfo.Parse(User.FindFirst("Jellyfin-Version")?.Value);
            if (Updates.ReleaseInfo.IsNewer(thisTv, newestApp))
            {
                notices.Add(new { Key = $"app-{newestApp}", Kind = "update", Text = $"Stingray {newestApp!.ToString(3)} is out (this TV has {thisTv!.ToString(3)}). Install it from Dashboard > Plugins > Stingray Server > TVs." });
            }

            var server = Updates.ReleaseInfo.Parse(Plugin.Instance?.Version.ToString());
            if (Updates.ReleaseInfo.IsNewer(server, updates.Latest?.Server))
            {
                notices.Add(new { Key = $"server-{updates.Latest!.Server}", Kind = "update", Text = $"Stingray Server {updates.Latest.Server!.ToString(3)} is out (the server has {server!.ToString(3)}). Update it from Dashboard > Plugins (with the Stingray repository added), or download StingrayServer.zip from GitHub." });
            }
        }

        return Ok(notices);
    }

    /// <summary>Restarting: an update waiting, whether a safe restart is asked for, and what it waits for.</summary>
    /// <returns>The state.</returns>
    [HttpGet("/Stingray/Server/Restart")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> RestartState() => Ok(await safeRestart.GetStateAsync(HttpContext.RequestAborted).ConfigureAwait(false));

    /// <summary>Restart Jellyfin as soon as nothing is recording or playing (checked every minute).</summary>
    /// <returns>The state.</returns>
    [HttpPost("/Stingray/Server/Restart")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> RequestRestart()
    {
        safeRestart.Requested = true;
        return Ok(await safeRestart.GetStateAsync(HttpContext.RequestAborted).ConfigureAwait(false));
    }

    /// <summary>Don't restart after all.</summary>
    /// <returns>The state.</returns>
    [HttpDelete("/Stingray/Server/Restart")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> CancelRestart()
    {
        safeRestart.Requested = false;
        return Ok(await safeRestart.GetStateAsync(HttpContext.RequestAborted).ConfigureAwait(false));
    }

    private (long? Free, long? Total) Space()
    {
        var path = (configuration.GetConfiguration("livetv") as LiveTvOptions)?.RecordingPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            path = Path.Combine(configuration.CommonApplicationPaths.DataPath, "livetv", "recordings");
        }

        try
        {
            var drive = new DriveInfo(Path.GetFullPath(path));
            return (drive.AvailableFreeSpace, drive.TotalSize);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    /// <summary>The recordings folder's free and total space, and how many streams the TV service allows (Dispatcharr).</summary>
    /// <returns>FreeBytes, TotalBytes, LowSpace, StreamLimit (null when unknown).</returns>
    [HttpGet("Status")]
    public async Task<ActionResult> Status()
    {
        var (free, total) = Space();

        int? limit = null;
        if (dispatcharr.IsConfigured)
        {
            limit = (await dispatcharr.GetStatusAsync(HttpContext.RequestAborted).ConfigureAwait(false))?.Limit;
        }

        var lowGb = Math.Max(1, Plugin.Instance?.Configuration.DvrLowSpaceGb ?? 50);
        return Ok(new
        {
            FreeBytes = free,
            TotalBytes = total,
            LowSpace = free is { } f && f < lowGb * 1024L * 1024 * 1024,
            StreamLimit = limit
        });
    }
}
