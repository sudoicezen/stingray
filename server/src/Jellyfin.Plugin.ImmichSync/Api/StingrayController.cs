using System.Text.RegularExpressions;
using Jellyfin.Plugin.ImmichSync.Live;
using Jellyfin.Plugin.ImmichSync.Multiview;
using Jellyfin.Plugin.ImmichSync.Sync;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>What Stingray Server adds for the Stingray app.</summary>
[ApiController]
[Route("Stingray")]
public partial class StingrayController(LiveMultiviewService live, StreamTakeover takeover) : ControllerBase
{
    /// <summary>The extras this server offers. Stingray hides the ones it doesn't list.</summary>
    /// <returns>Version and feature names.</returns>
    [HttpGet("Info")]
    [Authorize]
    public ActionResult GetInfo([FromServices] MediaBrowser.Common.Configuration.IConfigurationManager configuration) => Ok(new
    {
        Version = typeof(Plugin).Assembly.GetName().Version?.ToString(),
        Features = Features(HomeOnly.Refused(HttpContext)),
        KeepOpenMinutes = ChannelPool.DefaultKeepOpen.TotalMinutes,
        // Night mode on the TV asks for stereo sound; Jellyfin then downmixes with this (NightmodeDialogue evens it out)
        DownMix = (configuration.GetConfiguration("encoding") as MediaBrowser.Model.Configuration.EncodingOptions)?.DownMixStereoAlgorithm.ToString() ?? "None"
    });

    private static string[] Features(bool awayFromHome)
    {
        // Multiview limited to home: devices elsewhere don't offer it
        var features = awayFromHome ? new List<string> { "immich" } : new List<string> { "immich", "multiview", "multiview-live", "multiview-record", "multiview-presets" };
        var config = Plugin.Instance?.Configuration;
        if (config?.LiveSharedChannels != false)
        {
            features.AddRange(["live-shared", "live-open", "bad-channel"]);
            // The guide's live mini-preview (hover a channel to watch it in a corner). The administrator can turn
            // this off for everyone here; each person also has their own switch on the TV.
            if (config?.GuidePreviewEnabled != false)
            {
                features.Add("guide-preview");
            }
        }

        // Stations: TV channels made from the library (Stingray/Stations)
        if (config?.StationsEnabled == true)
        {
            features.Add("stations");
        }

        // Networks page and Wishlists: the guide grouped into shows (Stingray/Shows)
        features.Add("shows");
        // The control room in Stingray Web (administrators)
        features.Add("control-room");
        // The guide's compact programme feed (Stingray/Guide/Programs)
        features.Add("guide-feed");
        if (config?.WishlistsEnabled == true)
        {
            features.Add("record-wishlists");
        }

        // Wrong guide? reports, checked by the administrator in Stingray Web (needs the Dispatcharr link)
        if (!string.IsNullOrWhiteSpace(config?.DispatcharrUrl) && !string.IsNullOrWhiteSpace(config?.DispatcharrApiKey))
        {
            features.Add("guide-check");
        }

        if (!string.IsNullOrWhiteSpace(config?.SeerrUrl) && !string.IsNullOrWhiteSpace(config?.SeerrApiKey))
        {
            features.Add("seerr");
            // My List also keeps Seerr titles not in the library yet (UserPrefs part "wishlist")
            features.Add("wishlist");
        }

        if (config?.OnThisDayEnabled != false && config?.ShareLinks.Any(l => !string.IsNullOrWhiteSpace(l)) == true)
        {
            features.Add("onthisday");
        }

        if (config?.RemoteEnabled != false)
        {
            features.Add("remote");
        }

        // The server can list and open this Roku's other apps (Apps entry)
        features.Add("apps");

        features.Add("dvr-status");
        features.Add("recording-history");
        features.Add("recording-info");
        features.Add("server-notices");

        // My Teams: teams per person, their games first, notices, recording
        features.Add("teams");

        // Sports hub: your teams' games on now and coming up, plus every sport on now (Stingray/Teams/Sports)
        features.Add("sports");

        // Live scores on the Sports screen (ESPN public scoreboard), when the owner leaves them on
        if (config?.EspnScoresEnabled != false)
        {
            features.Add("scores");
        }

        // Close-game alerts: a corner card when a game of your teams is close in the final minutes (needs scores on)
        if (config?.EspnScoresEnabled != false)
        {
            features.Add("close-game");
        }

        // Tonight: what's on across your channels this evening, in category rows (Stingray/Tonight)
        features.Add("tonight");

        // My Local Channels: stations near a ZIP code, favourites, Local filter
        features.Add("locals");
        features.Add("locals-hidden");
        if (LibraryAdd.ProviderDownloads.IsReady)
        {
            features.Add("library-add");
        }

        // Wizarr linked: access-ending notices (when on) and invitations from Stingray Web
        if (!string.IsNullOrWhiteSpace(config?.WizarrUrl) && !string.IsNullOrWhiteSpace(config?.WizarrApiKey))
        {
            features.Add("wizarr");
        }

        // Who else is watching what, to join them
        if (config?.WatchingNowEnabled != false)
        {
            features.Add("watching-now");
        }

        // On-demand films and series: which libraries, hiding them from new arrivals, a stream check before playing
        features.Add("ondemand");

        // Stingray on the TV can update itself from this server
        if (config?.TvSelfUpdate != false)
        {
            features.Add("self-update");
        }

        if (config?.HandoffEnabled != false)
        {
            features.Add("handoff");
        }

        if (config?.TrackPrefsEnabled != false)
        {
            features.Add("trackprefs");
        }

        // Stingray settings and hidden channels kept per person on the server; crash reports from TVs
        features.Add("userprefs");
        features.Add("crash-reports");

        if (config?.RemindersEnabled != false)
        {
            features.Add("reminders");
        }

        if (config?.AlertsEnabled != false)
        {
            features.Add("alerts");
        }

        return [.. features];
    }

    /// <summary>
    /// Watch a live channel through the shared pool: joins it at once if it is open (on any TV), or tunes it.
    /// This TV's previous channel stays open for its keep-open time, so going back is instant.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="keep">Minutes to keep it open after this TV leaves it (0: the server's setting).</param>
    /// <param name="preview">The guide's mini-preview is asking: a channel behind a delay buffer is refused (409).</param>
    /// <returns>The stream address, starting a few seconds behind live.</returns>
    [HttpPost("Live/Watch")]
    [Authorize]
    public async Task<ActionResult> Watch([FromQuery] Guid channel, [FromQuery] int keep = 0, [FromQuery] bool preview = false)
    {
        if (Plugin.Instance?.Configuration.LiveSharedChannels == false)
        {
            return NotFound();
        }

        if (preview)
        {
            // A buffered channel takes ~30 s to start: a hover preview would hold a stream and show nothing
            if (await live.Pool.IsBufferedAsync(channel, HttpContext.RequestAborted).ConfigureAwait(false))
            {
                return Conflict(new { Error = "No preview for this channel: it plays through a delay buffer.", NoPreview = true });
            }

            // Never the last free stream: someone tuning in on another TV (or in another app) comes first
            if (!await live.Pool.PreviewRoomAsync(channel, HttpContext.RequestAborted).ConfigureAwait(false))
            {
                return Conflict(new { Error = "No preview right now: the TV service's streams are nearly all in use.", NoPreview = true });
            }
        }

        var device = Device();
        var holder = "tv:" + device;
        // A preview stays open briefly after the highlight moves on (enough to press OK and start at once), not the
        // full keep-open time: hovering down the guide used to hold a stream per channel for 5 minutes
        var keepOpen = preview ? ChannelPool.PreviewKeepOpen
            : keep > 0 ? TimeSpan.FromMinutes(Math.Min(keep, 240)) : ChannelPool.DefaultKeepOpen;
        try
        {
            // Like a cable box: this TV's previous channel is let go first (it stays open for its keep-open time,
            // unless the stream is needed), so a TV never blocks itself when every stream is in use
            live.Pool.ReleaseAll(holder, except: channel);
            var who = Requester();
            PooledChannel? pooled = null;
            try
            {
                pooled = await live.Pool.AcquireAsync(channel, holder, keepOpen, expires: true, HttpContext.RequestAborted, who).ConfigureAwait(false);
            }
            catch (ChannelUnavailableException ex) when (ex.OutOfStreams && StreamPriority.HomeFirst && who.IsHome && !preview)
            {
                // Household first: someone at home takes an outside viewer's stream at once
                var take = StreamPriority.OutsideToTake(await takeover.ListAsync(HttpContext.RequestAborted).ConfigureAwait(false), true, true);
                if (take is null || await takeover.TakeOverAsync(take.Id, who, HttpContext.RequestAborted).ConfigureAwait(false) is not null)
                {
                    throw;
                }

                await Task.Delay(TimeSpan.FromSeconds(4), HttpContext.RequestAborted).ConfigureAwait(false);
            }

            pooled ??= await live.Pool.AcquireAsync(channel, holder, keepOpen, expires: true, HttpContext.RequestAborted, who).ConfigureAwait(false);
            live.Pool.Remember(device, channel);
            if (!preview)
            {
                _ = live.Pool.PrewarmNextAsync(channel);
            }

            // Start a few seconds behind live (the TV starts near the beginning of a long live playlist)
            var newest = ChannelPool.NewestSegment(pooled.Folder);
            var from = Math.Max(1, newest - 2);
            return Ok(new
            {
                Url = LiveUrl(channel) + "?from=" + from.ToString(System.Globalization.CultureInfo.InvariantCulture),
                pooled.Name,
                Joined = pooled.Holders.Count > 1,
                Recent = live.Pool.Recent(device).Select(c => c.ToString("N"))
            });
        }
        catch (ChannelUnavailableException ex) when (ex.OutOfStreams && StreamTakeover.Enabled && !preview)
        {
            // Every stream is in use: offer the ones that may be taken over
            var streams = await takeover.ListAsync(HttpContext.RequestAborted).ConfigureAwait(false);
            return Conflict(new
            {
                Error = ex.Message,
                Confirm = Plugin.Instance?.Configuration.TakeoverConfirm != false,
                Streams = streams
            });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return BadRequest(new { Error = ex.Message });
        }
    }

    /// <summary>
    /// Start Over: the address to play this channel from when the programme began (or from live), using the segments
    /// the server keeps (as long as the channel has been open, up to the Multiview buffer, 30 minutes by default).
    /// </summary>
    /// <param name="channel">The channel, already open through the shared pool.</param>
    /// <param name="start">When the programme began (UTC, ISO 8601); left out: back to live.</param>
    /// <returns>Url, how many minutes behind live it starts, and whether it reaches the programme's start.</returns>
    [HttpGet("Live/StartOver")]
    [Authorize]
    public ActionResult StartOver([FromQuery] Guid channel, [FromQuery] DateTimeOffset? start = null)
    {
        if (live.Pool.Get(channel) is not { } pooled || pooled.Ffmpeg.HasExited)
        {
            return NotFound(new { Message = "This channel isn't open on the server." });
        }

        live.Pool.Touch(channel, "tv:" + Device());
        var segments = ChannelPool.SegmentTimes(pooled.Folder);
        if (segments.Count == 0)
        {
            return NotFound(new { Message = "Nothing kept for this channel yet." });
        }

        var newest = segments[^1].Number;
        var from = Math.Max(1, newest - 2);
        var reaches = true;
        if (start is { } begin)
        {
            // The first segment that begins at or after the programme's start; the oldest kept if it began before them
            var first = segments.FirstOrDefault(s => s.StartUtc >= begin.UtcDateTime.AddSeconds(-1));
            reaches = segments[0].StartUtc <= begin.UtcDateTime.AddSeconds(ChannelPool.SegmentSeconds);
            // Skip the oldest segment or two: ffmpeg may be deleting them
            from = first.Number > 0 ? first.Number : segments[Math.Min(2, segments.Count - 1)].Number;
            from = Math.Max(from, segments[Math.Min(2, segments.Count - 1)].Number);
        }

        var behind = (int)Math.Round((newest - from) * (double)ChannelPool.SegmentSeconds / 60);
        return Ok(new
        {
            Url = LiveUrl(channel) + "?from=" + from.ToString(System.Globalization.CultureInfo.InvariantCulture),
            MinutesBehind = behind,
            Reaches = reaches
        });
    }

    /// <summary>Takes over a stream in use (from the list a refused channel came with), so a new channel can start.</summary>
    /// <param name="target">The stream's id from that list.</param>
    /// <returns>Nothing, or why not.</returns>
    /// <summary>
    /// "Bad picture" on a TV: asks Dispatcharr to switch the channel to its next feed (when the channel comes from
    /// Dispatcharr and has one), then restarts the server's copy so the TVs watching pick up the new feed.
    /// </summary>
    /// <returns>{ Switched, Message }; 404 when the channel isn't open on the server.</returns>
    [HttpPost("Live/BadChannel")]
    [Authorize]
    public async Task<ActionResult> BadChannel([FromQuery] Guid channel, [FromServices] DispatcharrClient dispatcharr)
    {
        var open = live.Pool.Get(channel);
        if (open is null)
        {
            return NotFound(new { Switched = false, Message = "This channel isn't open on the server." });
        }

        var switched = false;
        string message;
        var dispatcharrId = DispatcharrClient.ChannelIdOf(open.Url);
        if (dispatcharrId is not null && dispatcharr.IsConfigured)
        {
            var (ok, reason) = await dispatcharr.NextStreamAsync(dispatcharrId, HttpContext.RequestAborted).ConfigureAwait(false);
            switched = ok;
            message = ok ? "Switched to another feed." : $"No other feed: {reason?.TrimEnd('.')}. Restarted the channel instead.";
            if (ok)
            {
                // Give Dispatcharr a moment to start the new feed before the copy reconnects
                await Task.Delay(TimeSpan.FromSeconds(2), HttpContext.RequestAborted).ConfigureAwait(false);
            }
        }
        else
        {
            message = "Restarted the channel.";
        }

        await live.Pool.RepairAsync(open, $"bad picture reported by {User.Identity?.Name ?? "a TV"}").ConfigureAwait(false);
        return Ok(new { Switched = switched, Message = message });
    }

    [HttpPost("Live/Takeover")]
    [Authorize]
    public async Task<ActionResult> TakeOver([FromQuery] string target)
    {
        var problem = await takeover.TakeOverAsync(target, Requester(), HttpContext.RequestAborted).ConfigureAwait(false);
        return problem is null ? NoContent() : BadRequest(new { Error = problem });
    }

    /// <summary>Still watching (sent every 20 seconds, paused or not).</summary>
    /// <returns>Nothing; 404 if the channel has closed.</returns>
    [HttpPost("Live/Heartbeat")]
    [Authorize]
    public ActionResult Heartbeat([FromQuery] Guid channel)
    {
        // This TV's channel was taken over by someone else: say so (once)
        if (live.Pool.TakenOver(Device()) is { } message)
        {
            return StatusCode(410, new { Message = message });
        }

        var holder = "tv:" + Device();
        if (live.Pool.Touch(channel, holder))
        {
            return NoContent();
        }

        // The hold lapsed (a long network hiccup) but the channel is still open: hold it again
        if (live.Pool.Get(channel) is { } pooled)
        {
            pooled.Holders[holder] = new ChannelHolder { KeepOpen = ChannelPool.DefaultKeepOpen, Expires = true };
            pooled.CloseAt = null;
            return NoContent();
        }

        return NotFound();
    }

    /// <summary>This TV left Live TV: its channels stay open for their keep-open time, then close.</summary>
    /// <returns>Nothing.</returns>
    [HttpPost("Live/Leave")]
    [Authorize]
    public ActionResult Leave()
    {
        live.Pool.ReleaseAll("tv:" + Device());
        return NoContent();
    }

    /// <summary>The channels this TV watched that are still open, most recent first (for Left/Right).</summary>
    /// <returns>Channel ids.</returns>
    [HttpGet("Live/Recent")]
    [Authorize]
    public ActionResult Recent() => Ok(live.Pool.Recent(Device()).Select(c => c.ToString("N")));

    /// <summary>
    /// Every channel open on the server right now, for the "Tuned In" rows: joining one starts at once, with no new stream.
    /// </summary>
    /// <returns>Channel ids and names, how many TVs are watching, and whether each is recording or waiting to close.</returns>
    [HttpGet("Live/Open")]
    [Authorize]
    public ActionResult Open()
    {
        var now = DateTimeOffset.UtcNow;
        var open = live.Pool.Channels
            .Where(c => !c.Ffmpeg.HasExited)
            .OrderByDescending(c => c.Holders.Count)
            .ThenBy(c => c.CloseAt ?? DateTimeOffset.MaxValue)
            .Select(c => new
            {
                ChannelId = c.ChannelId.ToString("N"),
                c.Name,
                Watching = c.Holders.Keys.Count(k => k.StartsWith("tv:", StringComparison.Ordinal) || k.StartsWith("mv:", StringComparison.Ordinal)),
                Recording = c.IsRecording,
                ClosesInSeconds = c.CloseAt is { } at ? Math.Max(0, (int)(at - now).TotalSeconds) : (int?)null
            });
        return Ok(open);
    }

    /// <summary>What Dispatcharr reports, for the settings page's Test button.</summary>
    /// <returns>Streams allowed and in use, or an error.</returns>
    [HttpGet("Dispatcharr/Status")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> DispatcharrStatus([FromServices] DispatcharrClient dispatcharr)
    {
        if (!dispatcharr.IsConfigured)
        {
            return Ok(new { Connected = false, Message = "Enter Dispatcharr's address and an API key, then save." });
        }

        var message = await dispatcharr.CheckAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        var status = await dispatcharr.GetStatusAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        return Ok(new
        {
            Connected = status is not null,
            Limit = status?.Limit,
            InUse = status?.InUse,
            Message = status is null ? message : $"{message} ({live.Pool.Channels.Count} open through Stingray.)"
        });
    }

    /// <summary>A pooled channel's stream files. The signed link is the credential, as for the TV's player.</summary>
    /// <returns>A playlist or segment.</returns>
    [HttpGet("Live/{channel:guid}/{signature}/{file}")]
    [AllowAnonymous]
    public ActionResult GetChannelFile(Guid channel, string signature, string file)
    {
        var secret = Plugin.Instance!.Configuration.StreamSecret;
        if (!StreamLinks.IsValid(secret, "pool", channel, signature) || !SafeFile().IsMatch(file) || live.Pool.Get(channel) is not { } pooled)
        {
            return NotFound();
        }

        return ServeFile(Path.Combine(pooled.Folder, file), file);
    }

    private static string LiveUrl(Guid channel) =>
        $"/Stingray/Live/{channel:N}/{StreamLinks.Sign(Plugin.Instance!.Configuration.StreamSecret, "pool", channel)}/index.m3u8";

    private Viewer Requester() => takeover.ViewerOf(
        Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id) ? id : Guid.Empty,
        User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value,
        User.FindFirst("Jellyfin-Device")?.Value,
        HttpContext.Connection.RemoteIpAddress?.ToString());

    private string Device() =>
        User.FindFirst("Jellyfin-DeviceId")?.Value ?? HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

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
        if (HomeOnly.Refused(HttpContext))
        {
            return BadRequest(new { Error = HomeOnly.Message, HomeOnly = true });
        }

        try
        {
            var list = channels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Guid.Parse).ToList();
            var session = await live.StartOrUpdateAsync(
                id,
                list,
                MultiviewLayouts.Parse(layout),
                audio,
                HttpContext.RequestAborted,
                Requester()).ConfigureAwait(false);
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
        // A channel's files are the shared pool's
        string path;
        if (folder.StartsWith('c'))
        {
            if (!Guid.TryParseExact(folder[1..], "N", out var channelId) || live.Pool.Get(channelId) is not { } pooled)
            {
                return NotFound();
            }

            path = Path.Combine(pooled.Folder, file);
        }
        else
        {
            path = Path.Combine(session.Folder, folder, file);
        }

        return ServeFile(path, file);
    }

    private ActionResult ServeFile(string path, string file)
    {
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
                text = text.Contains("#EXT-X-STREAM-INF", StringComparison.Ordinal) ? PassFrom(text, from) : TrimPlaylist(text, from);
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
            // The grid carries every channel's sound as its own soundtrack: the TV switches without reloading
            session.AllAudio,
            Channels = session.Channels.Select(c => new
            {
                Id = c,
                Url = baseUrl + $"c{c:N}/index.m3u8",
                Recording = live.IsRecording(c)
            })
        };
    }

    /// <summary>A master playlist whose picture and sound playlists all start at segment <paramref name="from"/>.</summary>
    /// <param name="master">The master playlist.</param>
    /// <param name="from">The first segment number to keep.</param>
    /// <returns>The master playlist with ?from=N on every playlist it names.</returns>
    public static string PassFrom(string master, int from)
    {
        var query = "?from=" + from.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var lines = master.Split('\n').Select(line =>
            line.Length > 0 && !line.StartsWith('#') && line.EndsWith(".m3u8", StringComparison.Ordinal) ? line + query
            : MasterUri().Replace(line, m => m.Groups[1].Value + query + "\""));
        return string.Join('\n', lines);
    }

    [GeneratedRegex("(URI=\"[^\"?]+\\.m3u8)\"")]
    private static partial Regex MasterUri();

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
        var pendingBreak = false;
        foreach (var line in lines)
        {
            // A discontinuity (the copy was restarted) belongs to the segment after it: kept only with that segment
            if (line == "#EXT-X-DISCONTINUITY")
            {
                pendingBreak = true;
            }
            else if (line.StartsWith("#EXTINF", StringComparison.Ordinal))
            {
                pendingInfo = line;
            }
            else if (line.EndsWith(".ts", StringComparison.Ordinal) && !line.StartsWith('#') && line.Length >= 9)
            {
                // seg000123.ts, or v000123.ts / a0000123.ts in a grid with separate soundtracks: the last six digits
                if (int.TryParse(line.AsSpan(line.Length - 9, 6), out var number) && number >= from)
                {
                    if (first < 0)
                    {
                        first = number;
                    }

                    if (pendingBreak)
                    {
                        body.Add("#EXT-X-DISCONTINUITY");
                    }

                    if (pendingInfo is not null)
                    {
                        body.Add(pendingInfo);
                    }

                    body.Add(line);
                }

                pendingInfo = null;
                pendingBreak = false;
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

    [GeneratedRegex("^(index\\.m3u8|seg[0-9]{6}\\.ts|master\\.m3u8|v\\.m3u8|a[0-3]\\.m3u8|(v|a[0-3])[0-9]{6}\\.ts)$")]
    private static partial Regex SafeFile();
}
