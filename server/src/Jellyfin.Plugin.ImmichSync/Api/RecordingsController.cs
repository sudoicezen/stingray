using System;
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
public class RecordingsController(IConfigurationManager configuration, DispatcharrClient dispatcharr, MediaBrowser.Controller.IServerApplicationHost host) : ControllerBase
{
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
