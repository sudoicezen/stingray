using System.Text.RegularExpressions;
using Jellyfin.Plugin.ImmichSync.Multiview;
using Jellyfin.Plugin.ImmichSync.Sync;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>What Stingray Server adds for the Stingray app.</summary>
[ApiController]
[Route("Stingray")]
public partial class StingrayController(LiveMultiviewService live) : ControllerBase
{
    /// <summary>The extras this server offers. Stingray hides the ones it doesn't list.</summary>
    /// <returns>Version and feature names.</returns>
    [HttpGet("Info")]
    [Authorize]
    public ActionResult GetInfo() => Ok(new
    {
        Version = typeof(Plugin).Assembly.GetName().Version?.ToString(),
        Features = new[] { "immich", "multiview", "multiview-live", "multiview-record" }
    });

    /// <summary>Starts a live Multiview, or changes one that is running (id given).</summary>
    /// <returns>The grid and per-channel stream addresses.</returns>
    [HttpPost("Multiview/Sessions")]
    [Authorize]
    public async Task<ActionResult> StartSession(
        [FromQuery] string channels,
        [FromQuery] Guid? id = null,
        [FromQuery] string layout = "sbs",
        [FromQuery] int audio = 0)
    {
        try
        {
            var list = channels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Guid.Parse).ToList();
            var session = await live.StartOrUpdateAsync(
                id,
                list,
                layout switch { "pip" => MultiviewLayout.PictureInPicture, "quad" => MultiviewLayout.Quad, _ => MultiviewLayout.SideBySide },
                audio,
                HttpContext.RequestAborted).ConfigureAwait(false);
            return Ok(Describe(session));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            return BadRequest(new { Error = ex.Message });
        }
    }

    /// <summary>Stops a live Multiview (and saves any recording).</summary>
    /// <returns>Nothing.</returns>
    [HttpDelete("Multiview/Sessions/{id:guid}")]
    [Authorize]
    public ActionResult StopSession(Guid id)
    {
        live.Stop(id);
        return NoContent();
    }

    /// <summary>Records one channel of a live Multiview, from the start of its buffer.</summary>
    /// <returns>The file being written.</returns>
    [HttpPost("Multiview/Sessions/{id:guid}/Record")]
    [Authorize]
    public ActionResult StartRecording(Guid id, [FromQuery] Guid channel)
    {
        var session = live.Get(id);
        if (session is null)
        {
            return NotFound();
        }

        try
        {
            var file = live.StartRecording(session, channel);
            return Ok(new { File = Path.GetFileName(file), Folder = Path.GetDirectoryName(file) });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return BadRequest(new { Error = ex.Message });
        }
    }

    /// <summary>Stops recording a channel; the file appears in Jellyfin after the next library scan.</summary>
    /// <returns>Nothing.</returns>
    [HttpDelete("Multiview/Sessions/{id:guid}/Record")]
    [Authorize]
    public ActionResult StopRecording(Guid id, [FromQuery] Guid channel)
    {
        var session = live.Get(id);
        if (session is not null)
        {
            live.StopRecording(session, channel);
        }

        return NoContent();
    }

    /// <summary>The stream files of a live Multiview. The signed link is the credential, as for the TV's player.</summary>
    /// <returns>A playlist or segment.</returns>
    [HttpGet("Multiview/{id:guid}/{signature}/{folder}/{file}")]
    [AllowAnonymous]
    public ActionResult GetFile(Guid id, string signature, string folder, string file)
    {
        var session = live.Get(id);
        var secret = Plugin.Instance!.Configuration.StreamSecret;
        if (session is null || !StreamLinks.IsValid(secret, "live", id, signature) || !SafeFolder().IsMatch(folder) || !SafeFile().IsMatch(file))
        {
            return NotFound();
        }

        session.LastRequest = DateTimeOffset.UtcNow;
        var path = Path.Combine(session.Folder, folder, file);
        if (!System.IO.File.Exists(path))
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-cache";
        if (file.EndsWith(".m3u8", StringComparison.Ordinal))
        {
            // ?from=N: the playlist starts at segment N. The TV starts near the beginning of a live playlist,
            // so this is how Stingray starts at the right point (at live, or as far behind as before a switch)
            // without losing the ability to pause and rewind back to that point.
            var text = System.IO.File.ReadAllText(path);
            if (int.TryParse(Request.Query["from"], out var from) && from > 0)
            {
                text = TrimPlaylist(text, from);
            }

            return Content(text, "application/vnd.apple.mpegurl");
        }

        return PhysicalFile(path, "video/mp2t");
    }

    private object Describe(LiveSession session)
    {
        var baseUrl = $"/Stingray/Multiview/{session.Id:N}/{StreamLinks.Sign(Plugin.Instance!.Configuration.StreamSecret, "live", session.Id)}/";
        return new
        {
            session.Id,
            Grid = baseUrl + live.GridPath(session),
            session.Warning,
            session.Audio,
            Channels = session.Channels.Select(c => new
            {
                Id = c,
                Url = baseUrl + LiveMultiviewService.TapPath(c),
                Recording = session.Taps.TryGetValue(c, out var tap) && tap.Recorder is { HasExited: false }
            })
        };
    }

    /// <summary>Drops segments numbered below <paramref name="from"/> (segNNNNNN.ts) and sets the media sequence to match.</summary>
    /// <param name="playlist">The HLS playlist.</param>
    /// <param name="from">The first segment number to keep.</param>
    /// <returns>The trimmed playlist.</returns>
    public static string TrimPlaylist(string playlist, int from)
    {
        var lines = playlist.Split('\n');
        var header = new List<string>();
        var body = new List<string>();
        var first = -1;
        string? pendingInfo = null;
        foreach (var line in lines)
        {
            if (line.StartsWith("#EXTINF", StringComparison.Ordinal))
            {
                pendingInfo = line;
            }
            else if (line.StartsWith("seg", StringComparison.Ordinal) && line.EndsWith(".ts", StringComparison.Ordinal))
            {
                if (int.TryParse(line.AsSpan(3, line.Length - 6), out var number) && number >= from)
                {
                    if (first < 0)
                    {
                        first = number;
                    }

                    if (pendingInfo is not null)
                    {
                        body.Add(pendingInfo);
                    }

                    body.Add(line);
                }

                pendingInfo = null;
            }
            else if (body.Count == 0 && line.Length > 0)
            {
                header.Add(line);
            }
            else if (line.Length > 0)
            {
                body.Add(line);
            }
        }

        if (first < 0)
        {
            return playlist;
        }

        for (var i = 0; i < header.Count; i++)
        {
            if (header[i].StartsWith("#EXT-X-MEDIA-SEQUENCE:", StringComparison.Ordinal))
            {
                header[i] = "#EXT-X-MEDIA-SEQUENCE:" + first.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return string.Join('\n', header.Concat(body)) + "\n";
    }

    [GeneratedRegex("^(grid[0-9]+|c[0-9a-f]{32})$")]
    private static partial Regex SafeFolder();

    [GeneratedRegex("^(index\\.m3u8|seg[0-9]{6}\\.ts)$")]
    private static partial Regex SafeFile();
}
