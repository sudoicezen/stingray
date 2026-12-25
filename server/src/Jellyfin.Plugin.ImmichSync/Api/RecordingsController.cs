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
public class RecordingsController(IConfigurationManager configuration, DispatcharrClient dispatcharr, MediaBrowser.Controller.IServerApplicationHost host, Updates.UpdateService updates, EpisodeGuard guard, EpisodeLookup lookup) : ControllerBase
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
            notices.Add(new { Key = "restart", Kind = "restart", Text = "Jellyfin will restart soon to finish an update. Playback may stop for a minute." });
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
