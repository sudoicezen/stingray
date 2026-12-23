using Jellyfin.Plugin.ImmichSync.Immich;
using Jellyfin.Plugin.ImmichSync.Sync;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

[ApiController]
[Route("ImmichSync")]
public class ImmichSyncController(ImmichClient immich) : ControllerBase
{
    [HttpGet("Info")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public ActionResult GetInfo() => Ok(new { Folder = Plugin.Instance!.SyncRoot });

    /// <summary>Checks every saved link, in order, so the settings page can show what each one is.</summary>
    [HttpGet("Links")]
    [Authorize(Policy = Policies.RequiresElevation)]
    public async Task<ActionResult> CheckLinks(CancellationToken cancellationToken)
    {
        var results = await Task.WhenAll(Plugin.Instance!.Configuration.ShareLinks.Select(async text =>
        {
            try
            {
                var album = await immich.GetAlbumAsync(ShareLink.Parse(text), cancellationToken).ConfigureAwait(false);
                return new { AlbumName = (string?)album.AlbumName, album.AssetCount, Error = (string?)null };
            }
            catch (ShareLinkException ex)
            {
                return new { AlbumName = (string?)null, AssetCount = 0, Error = (string?)ex.Message };
            }
        })).ConfigureAwait(false);
        return Ok(results);
    }

    /// <summary>Anonymous because ffmpeg and TV players open it directly; the signature is the credential.</summary>
    [HttpGet("Videos/{linkId}/{assetId:guid}/{signature}/video.mp4")]
    [HttpHead("Videos/{linkId}/{assetId:guid}/{signature}/video.mp4")]
    [AllowAnonymous]
    public async Task<IActionResult> GetVideo(string linkId, Guid assetId, string signature)
    {
        var config = Plugin.Instance!.Configuration;
        var link = ShareLink.ParseValid(config.ShareLinks).FirstOrDefault(l => l.Id == linkId);
        if (link is null || !StreamLinks.IsValid(config.StreamSecret, linkId, assetId, signature))
        {
            return NotFound();
        }

        var cancellationToken = HttpContext.RequestAborted;
        using var upstream = await immich.GetVideoAsync(
            HttpMethod.Parse(Request.Method), link, assetId, Request.Headers.Range, cancellationToken).ConfigureAwait(false);

        Response.StatusCode = (int)upstream.StatusCode;
        Response.ContentType = upstream.Content.Headers.ContentType?.ToString();
        Response.ContentLength = upstream.Content.Headers.ContentLength;
        if (upstream.Content.Headers.ContentRange is { } contentRange)
        {
            Response.Headers.ContentRange = contentRange.ToString();
        }

        if (upstream.Headers.AcceptRanges.Count > 0)
        {
            Response.Headers.AcceptRanges = upstream.Headers.AcceptRanges.ToString();
        }

        if (!HttpMethods.IsHead(Request.Method))
        {
            await upstream.Content.CopyToAsync(Response.Body, cancellationToken).ConfigureAwait(false);
        }

        return new EmptyResult();
    }
}
