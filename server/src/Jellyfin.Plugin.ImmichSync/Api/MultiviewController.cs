using Jellyfin.Plugin.ImmichSync.Multiview;
using Jellyfin.Plugin.ImmichSync.Sync;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>Two live channels in one picture (side by side, or picture in picture), for Stingray.</summary>
[ApiController]
[Route("ImmichSync/Multiview")]
public class MultiviewController(MultiviewService multiview) : ControllerBase
{
    /// <summary>Starts combining two channels and returns the stream to play (relative to the server).</summary>
    [HttpPost]
    [Authorize]
    public async Task<ActionResult> Start(
        [FromQuery] Guid main,
        [FromQuery] Guid second,
        [FromQuery] Guid? third = null,
        [FromQuery] Guid? fourth = null,
        [FromQuery] string layout = "sbs",
        [FromQuery] string audio = "main")
    {
        if (HomeOnly.Refused(HttpContext))
        {
            return BadRequest(new { Error = HomeOnly.Message, HomeOnly = true });
        }

        try
        {
            var channels = new List<Guid> { main, second };
            if (third is { } t && t != Guid.Empty)
            {
                channels.Add(t);
            }

            if (fourth is { } f && f != Guid.Empty)
            {
                channels.Add(f);
            }

            // audio: "main" or "second" (as in version 0.3), or the channel's position 0-3
            var audioFrom = audio switch
            {
                "main" => 0,
                "second" => 1,
                _ => int.TryParse(audio, out var n) ? n : 0
            };
            var session = await multiview.StartAsync(
                channels,
                MultiviewLayouts.Parse(layout),
                audioFrom,
                HttpContext.RequestAborted).ConfigureAwait(false);
            return Ok(new { session.Id, Url = $"/ImmichSync/Multiview/{session.Id:N}/{Sign(session.Id)}/main.m3u8" });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return BadRequest(new { Error = ex.Message });
        }
    }

    [HttpDelete("{id:guid}")]
    [Authorize]
    public ActionResult Stop(Guid id)
    {
        multiview.Stop(id);
        return NoContent();
    }

    /// <summary>The playlist and segments. Anonymous like the video links: the signature is the credential.</summary>
    [HttpGet("{id:guid}/{signature}/{file}")]
    [AllowAnonymous]
    public ActionResult GetFile(Guid id, string signature, string file)
    {
        var session = multiview.Get(id);
        var secret = Plugin.Instance!.Configuration.StreamSecret;
        if (session is null || !StreamLinks.IsValid(secret, "multiview", id, signature)
            || file.Contains('/', StringComparison.Ordinal) || file.Contains("..", StringComparison.Ordinal)
            || !(file.EndsWith(".m3u8", StringComparison.Ordinal) || file.EndsWith(".ts", StringComparison.Ordinal)))
        {
            return NotFound();
        }

        session.LastRequest = DateTimeOffset.UtcNow;
        var path = Path.Combine(session.Folder, file);
        if (!System.IO.File.Exists(path))
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-cache";
        var type = file.EndsWith(".m3u8", StringComparison.Ordinal) ? "application/vnd.apple.mpegurl" : "video/mp2t";
        return PhysicalFile(path, type);
    }

    private static string Sign(Guid id) => StreamLinks.Sign(Plugin.Instance!.Configuration.StreamSecret, "multiview", id);
}
