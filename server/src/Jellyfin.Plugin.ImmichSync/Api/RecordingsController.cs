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
public class RecordingsController(IConfigurationManager configuration, DispatcharrClient dispatcharr) : ControllerBase
{
    /// <summary>The recordings folder's free and total space, and how many streams the TV service allows (Dispatcharr).</summary>
    /// <returns>FreeBytes, TotalBytes, LowSpace, StreamLimit (null when unknown).</returns>
    [HttpGet("Status")]
    public async Task<ActionResult> Status()
    {
        long? free = null, total = null;
        var path = (configuration.GetConfiguration("livetv") as LiveTvOptions)?.RecordingPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            path = Path.Combine(configuration.CommonApplicationPaths.DataPath, "livetv", "recordings");
        }

        try
        {
            var drive = new DriveInfo(Path.GetFullPath(path));
            free = drive.AvailableFreeSpace;
            total = drive.TotalSize;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Unknown: the screen just leaves the space out
        }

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
