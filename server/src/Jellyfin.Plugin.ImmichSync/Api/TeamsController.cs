using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.ImmichSync.Live;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// My Teams: each person's teams (kept with their alerts), the teams playing on the channels soon (to pick from),
/// and their teams' games in the guide (Game Day order, the guide's My teams filter). Notices come with the live
/// notices; recording every game is <see cref="TeamRecorder"/>.
/// </summary>
[ApiController]
[Route("Stingray/Teams")]
[Authorize]
public class TeamsController(ReminderService reminders, ILibraryManager library, IUserManager users, LocalChannels locals, TeamStations teamStations, EspnScores espn) : ControllerBase
{
    /// <summary>What a person saves.</summary>
    /// <param name="Teams">Their teams.</param>
    /// <param name="Record">Whether every game is recorded.</param>
    /// <param name="Stations">Whether the teams' home stations are added.</param>
    public sealed record TeamsBody(List<string>? Teams, bool? Record, bool? Stations = null);

    private Guid UserId => Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var id) ? id : Guid.Empty;

    /// <summary>The person's teams, whether they're recorded, the teams playing on the channels in the next 3 days, and every built-in team.</summary>
    /// <returns>Mine, Record, Playing (name, league), Known (name, league).</returns>
    [HttpGet]
    public ActionResult Get()
    {
        if (users.GetUserById(UserId) is not { } user)
        {
            return Unauthorized();
        }

        var now = DateTime.UtcNow;
        var names = library.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [BaseItemKind.LiveTvProgram],
                MinEndDate = now,
                MaxStartDate = now.AddDays(3),
                IsSports = true,
                Limit = 5000
            })
            .OfType<LiveTvProgram>()
            .Select(p => p.Name);
        var playing = Teams.Playing(names).Take(60).Select(t => new { t.Name, t.League });
        return Ok(new
        {
            Mine = reminders.Teams(UserId),
            Record = reminders.For(UserId).RecordTeams,
            Stations = reminders.For(UserId).TeamStations,
            CanAddStations = locals.CanAdd,
            Playing = playing,
            Known = Teams.Known.OrderBy(t => t.League).ThenBy(t => t.Name).Select(t => new { t.Name, t.League })
        });
    }

    /// <summary>Saves the person's teams and whether their games are recorded.</summary>
    /// <param name="body">Teams and Record.</param>
    /// <returns>No content.</returns>
    [HttpPost]
    public ActionResult Save([FromBody] TeamsBody body)
    {
        if (users.GetUserById(UserId) is null)
        {
            return Unauthorized();
        }

        reminders.SetTeams(UserId, body.Teams ?? reminders.Teams(UserId).ToList(), body.Record, body.Stations);
        if (reminders.For(UserId).TeamStations)
        {
            teamStations.Soon();
        }

        return NoContent();
    }

    /// <summary>The person's teams' games on now or within the hours given: channel, name, start, end, which team.</summary>
    /// <param name="hours">How far ahead (1 to 72).</param>
    /// <returns>Games, soonest first.</returns>
    [HttpGet("Games")]
    public ActionResult Games([FromQuery] int hours = 24)
    {
        if (users.GetUserById(UserId) is not { } user)
        {
            return Unauthorized();
        }

        var teams = reminders.Teams(UserId);
        if (teams.Count == 0)
        {
            return Ok(Array.Empty<object>());
        }

        var now = DateTime.UtcNow;
        var games = library.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [BaseItemKind.LiveTvProgram],
                MinEndDate = now,
                MaxStartDate = now.AddHours(Math.Clamp(hours, 1, 72)),
                Limit = 5000
            })
            .OfType<LiveTvProgram>()
            .Select(p => (Program: p, Team: Teams.Match(teams, p.Name, p.EpisodeTitle)))
            .Where(x => x.Team is not null)
            .OrderBy(x => x.Program.StartDate)
            .Take(200)
            .Select(x => new
            {
                ProgramId = x.Program.Id.ToString("N"),
                ChannelId = x.Program.ChannelId.ToString("N"),
                x.Program.Name,
                Start = DateTime.SpecifyKind(x.Program.StartDate, DateTimeKind.Utc),
                End = DateTime.SpecifyKind(x.Program.EndDate ?? x.Program.StartDate, DateTimeKind.Utc),
                x.Team
            });
        return Ok(games);
    }

    /// <summary>
    /// The sports hub: the person's teams' games on now and coming up (next <paramref name="hours"/> hours), plus every
    /// sport on now whoever you follow. Each game carries its channel so a TV can tune it, and whether a reminder is set.
    /// </summary>
    /// <param name="hours">How far ahead the "coming up" games reach (1 to 72).</param>
    /// <returns>HasTeams, OnNow, Upcoming, LiveNow.</returns>
    [HttpGet("Sports")]
    public async Task<ActionResult> Sports([FromQuery] int hours = 72)
    {
        if (users.GetUserById(UserId) is not { } user)
        {
            return Unauthorized();
        }

        var now = DateTime.UtcNow;
        var scores = Plugin.Instance?.Configuration.EspnScoresEnabled != false;
        if (scores)
        {
            await espn.EnsureAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        }
        var teams = reminders.Teams(UserId);
        var reminded = reminders.Reminders(UserId).Select(r => r.ProgramId).ToHashSet(StringComparer.OrdinalIgnoreCase);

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

        static double Num(string? number) => double.TryParse(number, out var n) ? n : double.MaxValue;

        // One tile per game: the same match mirrored on regional feeds or re-aired later collapses to its soonest airing
        // (lowest channel number breaking ties), so encores and simulcasts don't repeat down the row
        List<LiveTvProgram> Dedupe(IEnumerable<LiveTvProgram> ps) => ps
            .GroupBy(p => p.Name)
            .Select(g => g.OrderBy(p => p.StartDate).ThenBy(p => Num(ChannelOf(p.ChannelId)?.Number)).First())
            .ToList();

        object Tile(LiveTvProgram p, string? team)
        {
            var ch = ChannelOf(p.ChannelId);
            string? score = null;
            string? gameStatus = null;
            if (scores && p.StartDate <= now && espn.Lookup(p.Name) is { } live)
            {
                score = live.Score;
                gameStatus = live.Status;
            }

            return new
            {
                ProgramId = p.Id.ToString("N"),
                ChannelId = p.ChannelId.ToString("N"),
                ChannelName = ch?.Name,
                ChannelNumber = ch?.Number,
                p.Name,
                Start = DateTime.SpecifyKind(p.StartDate, DateTimeKind.Utc),
                End = DateTime.SpecifyKind(p.EndDate ?? p.StartDate, DateTimeKind.Utc),
                Team = team,
                League = team is null ? null : Teams.Known.FirstOrDefault(t => string.Equals(t.Name, team, StringComparison.OrdinalIgnoreCase))?.League,
                Live = p.StartDate <= now,
                Reminder = reminded.Contains(p.Id.ToString("N")),
                Score = score,
                GameStatus = gameStatus
            };
        }

        // The person's teams' games across the window. Sporting events only, so team studio shows don't crowd the games out
        var mineRaw = teams.Count == 0
            ? new List<LiveTvProgram>()
            : library.GetItemList(new InternalItemsQuery(user)
                {
                    IncludeItemTypes = [BaseItemKind.LiveTvProgram],
                    MinEndDate = now,
                    MaxStartDate = now.AddHours(Math.Clamp(hours, 1, 72)),
                    IsSports = true,
                    Limit = 5000
                })
                .OfType<LiveTvProgram>()
                .Where(p => Teams.IsMatchup(p.Name) && Teams.Match(teams, p.Name, p.EpisodeTitle) is not null)
                .ToList();
        var mine = Dedupe(mineRaw)
            .Select(p => (Program: p, Team: Teams.Match(teams, p.Name, p.EpisodeTitle)!))
            .OrderBy(x => x.Program.StartDate)
            .ToList();

        // Every sport on now, whoever you follow
        var sportsNow = Dedupe(library.GetItemList(new InternalItemsQuery(user)
                {
                    IncludeItemTypes = [BaseItemKind.LiveTvProgram],
                    MinEndDate = now,
                    MaxStartDate = now,
                    IsSports = true,
                    Limit = 2000
                })
                .OfType<LiveTvProgram>())
            .OrderByDescending(p => Teams.IsMatchup(p.Name))
            .ThenBy(p => Num(ChannelOf(p.ChannelId)?.Number))
            .Take(120)
            .Select(p => Tile(p, teams.Count == 0 ? null : Teams.Match(teams, p.Name, p.EpisodeTitle)));

        return Ok(new
        {
            HasTeams = teams.Count > 0,
            OnNow = mine.Where(x => x.Program.StartDate <= now).Take(50).Select(x => Tile(x.Program, x.Team)),
            Upcoming = mine.Where(x => x.Program.StartDate > now).Take(100).Select(x => Tile(x.Program, x.Team)),
            LiveNow = sportsNow
        });
    }
}
