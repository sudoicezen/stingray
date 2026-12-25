using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Live;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>Channel tags by tuner, for the settings page: what the last pass did, and tag now.</summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("Stingray/Live/Tags")]
public class ChannelTagsController(ChannelTagger tagger) : ControllerBase
{
    [HttpGet]
    public ActionResult<object> Status() => Ok(new { Result = tagger.LastResult });

    [HttpPost("Apply")]
    public async Task<ActionResult<object>> TagNow(CancellationToken cancellationToken)
    {
        await tagger.TagAsync(cancellationToken).ConfigureAwait(false);
        return Ok(new { Result = tagger.LastResult });
    }
}
