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
public class TeamsController(ReminderService reminders, ILibraryManager library, IUserManager users, LocalChannels locals, TeamStations teamStations) : ControllerBase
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
}
