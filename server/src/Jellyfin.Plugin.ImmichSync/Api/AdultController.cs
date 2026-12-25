using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Live;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>Adult channels, for the settings page: what the last tagging pass did, and tag now.</summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("Stingray/Live/Adult")]
public class AdultController(AdultChannelTagger tagger) : ControllerBase
{
    [HttpGet]
    public ActionResult<object> Status() => Ok(new { Result = tagger.LastResult, Tag = AdultChannelTagger.Tag });

    [HttpPost("Tag")]
    public async Task<ActionResult<object>> TagNow(CancellationToken cancellationToken)
    {
        await tagger.TagAsync(cancellationToken).ConfigureAwait(false);
        return Ok(new { Result = tagger.LastResult });
    }
}
