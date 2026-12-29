using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Live;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>Jellyfin's guide refresh, from the plugin page: with a fresh download of every guide (administrator).</summary>
[ApiController]
[Route("Stingray/Guide")]
[Authorize(Policy = "RequiresElevation")]
public class GuideController(GuideRefresher guide, WatcherAlerts alerts) : ControllerBase
{
    /// <summary>When Stingray last refreshed the guide, and why.</summary>
    /// <returns>LastResult.</returns>
    [HttpGet]
    public ActionResult Get() => Ok(new { guide.LastResult, guide.HookStatus, AlertStatus = WatcherAlerts.Enabled ? alerts.Status : string.Empty });

    /// <summary>Refreshes Jellyfin's guide now, downloading every guide afresh.</summary>
    /// <returns>Started (false when a refresh is already running).</returns>
    [HttpPost("Refresh")]
    public async Task<ActionResult> Refresh() => Ok(new { Started = await guide.RefreshNowAsync().ConfigureAwait(false) });
}
