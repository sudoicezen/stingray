using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.ImmichSync.Live;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.LiveTv;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// "What does this network air?" and "what's on that matches this?": the guide's coming airings grouped into shows,
/// with what is already being recorded (see <see cref="ShowCatalog"/>).
/// </summary>
[ApiController]
[Route("Stingray/Shows")]
[Authorize]
public class ShowsController(ILibraryManager library, ILiveTvManager liveTv, IUserManager users) : ControllerBase
{
    private Guid UserId => Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var id) ? id : Guid.Empty;

    /// <summary>The shows on one channel, or on every channel, in the coming days.</summary>
    /// <param name="channel">A Jellyfin channel id; empty for every channel (adult channels left out).</param>
    /// <param name="genre">Only shows with this genre.</param>
    /// <param name="q">Only shows whose name or episode title has all these words.</param>
    /// <param name="kind">series, movies, or all.</param>
    /// <param name="days">How many days ahead (1 to 21, default 14).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Genres (for a filter bar) and shows, ordered by next airing.</returns>
    [HttpGet]
    public async Task<ActionResult> Get(
        [FromQuery] Guid? channel,
        [FromQuery] string? genre,
        [FromQuery] string? q,
        [FromQuery] string? kind,
        [FromQuery] int days = 14,
        CancellationToken cancellationToken = default)
    {
        if (users.GetUserById(UserId) is not { } user)
        {
            return Unauthorized();
        }

        var now = DateTime.UtcNow;
        var query = new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.LiveTvProgram],
            MinEndDate = now,
            MaxStartDate = now.AddDays(Math.Clamp(days, 1, 21)),
            Limit = channel is { } c0 && c0 != Guid.Empty ? 5000 : 40000
        };
        if (channel is { } c && c != Guid.Empty)
        {
            if (library.GetItemById(c) is not LiveTvChannel)
            {
                return NotFound();
            }

            query.ChannelIds = [c];
        }

        var channels = new Dictionary<Guid, LiveTvChannel?>();
        LiveTvChannel? ChannelOf(Guid id)
        {
            if (!channels.TryGetValue(id, out var ch))
            {
                ch = library.GetItemById(id) as LiveTvChannel;
                channels[id] = ch;
            }

            return ch;
        }

        var everyChannel = query.ChannelIds.Count == 0;
        var airings = library.GetItemList(query)
            .OfType<LiveTvProgram>()
            .Select(p => (Program: p, Channel: ChannelOf(p.ChannelId)))
            .Where(x => x.Channel is not null
                && !(everyChannel && x.Channel.Tags.Any(t => string.Equals(t, "Adult", StringComparison.OrdinalIgnoreCase))))
            .Select(x => new ShowCatalog.Airing(
                x.Program.Id.ToString("N"),
                x.Channel!.Id.ToString("N"),
                x.Channel.Name ?? string.Empty,
                x.Channel.Number ?? string.Empty,
                x.Program.Name ?? string.Empty,
                x.Program.EpisodeTitle ?? string.Empty,
                x.Program.StartDate,
                x.Program.EndDate ?? x.Program.StartDate,
                x.Program.Genres ?? [],
                x.Program.ExternalSeriesId ?? string.Empty,
                x.Program.IsMovie,
                x.Program.IsPremiere || (x.Program.IsSeries && !x.Program.IsRepeat),
                x.Program.Overview ?? string.Empty,
                x.Program.HasImage(ImageType.Primary)))
            .Where(a => ShowCatalog.HasGenre(a, genre) && ShowCatalog.MatchesWords(a, q))
            .ToList();

        var shows = ShowCatalog.Group(airings, now, kind);

        // What's already recorded: one-off timers by programme, series recordings by name (and channel unless "any channel")
        var timers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var series = new List<SeriesTimerInfoDto>();
        try
        {
            foreach (var t in (await liveTv.GetTimers(new TimerQuery(), cancellationToken).ConfigureAwait(false)).Items)
            {
                if (!string.IsNullOrEmpty(t.ProgramId) && t.Status != RecordingStatus.Cancelled && !string.IsNullOrEmpty(t.Id))
                {
                    timers[t.ProgramId] = t.Id;
                }
            }

            series = (await liveTv.GetSeriesTimers(new SeriesTimerQuery(), cancellationToken).ConfigureAwait(false)).Items.ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // No recording service: shows still list, without recording state
        }

        string? SeriesTimerOf(ShowCatalog.Show s) => series.FirstOrDefault(t =>
            string.Equals(ShowCatalog.Fold(t.Name), ShowCatalog.Fold(s.Name), StringComparison.Ordinal)
            && (t.RecordAnyChannel || string.Equals(t.ChannelId.ToString("N"), s.Next.ChannelId, StringComparison.OrdinalIgnoreCase)))?.Id;

        return Ok(new
        {
            Genres = ShowCatalog.Genres(shows),
            Shows = shows.Select(s => new
            {
                s.Key,
                s.Name,
                s.IsMovie,
                s.Genres,
                s.Overview,
                s.ImageProgramId,
                s.Airings,
                s.NewAirings,
                s.Channels,
                Next = new
                {
                    s.Next.ProgramId,
                    s.Next.ChannelId,
                    s.Next.ChannelName,
                    s.Next.ChannelNumber,
                    s.Next.Start,
                    s.Next.End,
                    s.Next.Episode,
                    s.Next.IsNew,
                    OnNow = s.Next.Start <= now,
                    TimerId = timers.TryGetValue(s.Next.ProgramId, out var tid) ? tid : null
                },
                SeriesTimerId = s.IsMovie ? null : SeriesTimerOf(s)
            })
        });
    }

    /// <summary>Every airing of one show (by its key from <see cref="Get"/>), for a show's page.</summary>
    /// <param name="key">The show's key.</param>
    /// <param name="channel">Limit to one channel.</param>
    /// <param name="days">How many days ahead.</param>
    /// <returns>Airings, soonest first.</returns>
    [HttpGet("Airings")]
    public ActionResult Airings([FromQuery] string key, [FromQuery] Guid? channel, [FromQuery] int days = 14)
    {
        if (users.GetUserById(UserId) is not { } user || string.IsNullOrWhiteSpace(key))
        {
            return BadRequest();
        }

        var now = DateTime.UtcNow;
        var query = new InternalItemsQuery(user)
        {
            IncludeItemTypes = [BaseItemKind.LiveTvProgram],
            MinEndDate = now,
            MaxStartDate = now.AddDays(Math.Clamp(days, 1, 21)),
            Limit = 40000
        };
        if (channel is { } c && c != Guid.Empty)
        {
            query.ChannelIds = [c];
        }

        var list = library.GetItemList(query).OfType<LiveTvProgram>()
            .Select(p => (Program: p, Airing: new ShowCatalog.Airing(p.Id.ToString("N"), p.ChannelId.ToString("N"), string.Empty, string.Empty,
                p.Name ?? string.Empty, p.EpisodeTitle ?? string.Empty, p.StartDate, p.EndDate ?? p.StartDate, p.Genres ?? [],
                p.ExternalSeriesId ?? string.Empty, p.IsMovie, p.IsPremiere || (p.IsSeries && !p.IsRepeat), string.Empty, false)))
            .Where(x => ShowCatalog.KeyOf(x.Airing) == key)
            .OrderBy(x => x.Program.StartDate)
            .Take(200)
            .Select(x =>
            {
                var ch = library.GetItemById(x.Program.ChannelId) as LiveTvChannel;
                return new
                {
                    x.Airing.ProgramId,
                    ChannelId = x.Program.ChannelId.ToString("N"),
                    ChannelName = ch?.Name,
                    ChannelNumber = ch?.Number,
                    x.Airing.Start,
                    x.Airing.End,
                    x.Airing.Episode,
                    x.Airing.IsNew,
                    Overview = x.Program.Overview
                };
            });
        return Ok(new { Airings = list });
    }
}
