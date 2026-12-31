using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.ImmichSync.Live;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>Programme reminders and keyword alerts for the signed-in user, and the notices their TV shows.</summary>
[ApiController]
[Route("Stingray")]
[Authorize]
public class ReminderController(ReminderService reminders, ILibraryManager library, IUserManager users, EspnScores espn) : ControllerBase
{
    /// <summary>This user's reminders still to come.</summary>
    /// <returns>Reminders.</returns>
    [HttpGet("Reminders")]
    public ActionResult GetReminders() => UserId is { } user
        ? Ok(reminders.Reminders(user).Select(r => new { r.ProgramId, r.ChannelId, r.Name, r.ChannelName, Start = r.StartUtc }))
        : Unauthorized();

    /// <summary>Remind this user when a programme starts.</summary>
    /// <returns>The reminder, or why not.</returns>
    [HttpPost("Reminders")]
    public ActionResult AddReminder([FromQuery] string programId)
    {
        if (UserId is not { } user)
        {
            return Unauthorized();
        }

        if (Plugin.Instance?.Configuration.RemindersEnabled == false)
        {
            return StatusCode(403, new { Message = "Reminders are turned off in Stingray Server's settings." });
        }

        if (!Guid.TryParse(programId, out var id) || library.GetItemById(id) is not LiveTvProgram program)
        {
            return NotFound(new { Message = "That programme isn't in the guide any more." });
        }

        var start = DateTime.SpecifyKind(program.StartDate, DateTimeKind.Utc);
        if (start <= DateTime.UtcNow)
        {
            return BadRequest(new { Message = "It has already started." });
        }

        var channelName = library.GetItemById(program.ChannelId)?.Name ?? string.Empty;
        var name = string.IsNullOrWhiteSpace(program.EpisodeTitle) ? program.Name : $"{program.Name}: {program.EpisodeTitle}";
        var reminder = new Reminder(id.ToString("N"), program.ChannelId.ToString("N"), name, channelName, start);
        reminders.AddReminder(user, reminder);
        return Ok(new { reminder.ProgramId, reminder.Name, reminder.ChannelName, Start = reminder.StartUtc });
    }

    /// <summary>Forget a reminder.</summary>
    /// <returns>Nothing.</returns>
    [HttpDelete("Reminders")]
    public ActionResult RemoveReminder([FromQuery] string programId)
    {
        if (UserId is not { } user)
        {
            return Unauthorized();
        }

        reminders.RemoveReminder(user, Guid.TryParse(programId, out var id) ? id.ToString("N") : programId);
        return NoContent();
    }

    /// <summary>This user's keyword alerts.</summary>
    /// <returns>Keywords.</returns>
    [HttpGet("Alerts")]
    public ActionResult GetAlerts() => UserId is { } user ? Ok(reminders.Keywords(user)) : Unauthorized();

    /// <summary>Tell this user when a programme with this word or phrase in its name starts.</summary>
    /// <returns>The keywords, or why not.</returns>
    [HttpPost("Alerts")]
    public ActionResult AddAlert([FromQuery] string keyword)
    {
        if (UserId is not { } user)
        {
            return Unauthorized();
        }

        if (Plugin.Instance?.Configuration.AlertsEnabled == false)
        {
            return StatusCode(403, new { Message = "Keyword alerts are turned off in Stingray Server's settings." });
        }

        if (!reminders.AddKeyword(user, keyword ?? string.Empty))
        {
            return BadRequest(new { Message = "Already there, too short, or the most keywords allowed." });
        }

        return Ok(reminders.Keywords(user));
    }

    /// <summary>Remove a keyword alert.</summary>
    /// <returns>The keywords.</returns>
    [HttpDelete("Alerts")]
    public ActionResult RemoveAlert([FromQuery] string keyword)
    {
        if (UserId is not { } user)
        {
            return Unauthorized();
        }

        reminders.RemoveKeyword(user, keyword ?? string.Empty);
        return Ok(reminders.Keywords(user));
    }

    /// <summary>What this user's TV should say now: reminded programmes and keyword matches starting soon or just begun.</summary>
    /// <returns>Notices, and how often to ask (seconds).</returns>
    [HttpGet("Live/Notices")]
    public async Task<ActionResult> Notices()
    {
        if (UserId is not { } userId || users.GetUserById(userId) is not { } user)
        {
            return Unauthorized();
        }

        var config = Plugin.Instance!.Configuration;
        var now = DateTime.UtcNow;
        var device = User.FindFirst("Jellyfin-DeviceId")?.Value ?? "unknown";
        var notices = new List<LiveNotice>();
        if (config.RemindersEnabled)
        {
            foreach (var r in reminders.TakeDueReminders(userId, device, now))
            {
                var minutes = (int)Math.Ceiling((r.StartUtc - now).TotalMinutes);
                notices.Add(new LiveNotice("reminder", r.ProgramId, r.ChannelId, r.ChannelName, r.Name, StartsText(r.Name, r.ChannelName, minutes), null, minutes));
            }
        }

        var keywords = config.AlertsEnabled ? reminders.Keywords(userId) : [];
        if (keywords.Count > 0)
        {
            var lead = ReminderService.LeadMinutes;
            var programs = library.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [BaseItemKind.LiveTvProgram],
                MinStartDate = now.AddMinutes(-5),
                MaxStartDate = now.AddMinutes(lead),
                Limit = 2000
            }).OfType<LiveTvProgram>();
            foreach (var program in programs)
            {
                var keyword = keywords.FirstOrDefault(k => ReminderService.Matches(k, program.Name, program.EpisodeTitle));
                var start = DateTime.SpecifyKind(program.StartDate, DateTimeKind.Utc);
                if (keyword is null || !reminders.FirstAlert(userId, device, program.Id.ToString("N"), start))
                {
                    continue;
                }

                var channelName = library.GetItemById(program.ChannelId)?.Name ?? string.Empty;
                var name = string.IsNullOrWhiteSpace(program.EpisodeTitle) ? program.Name : $"{program.Name}: {program.EpisodeTitle}";
                var minutes = (int)Math.Ceiling((start - now).TotalMinutes);
                notices.Add(new LiveNotice("alert", program.Id.ToString("N"), program.ChannelId.ToString("N"), channelName, name, StartsText(name, channelName, minutes), keyword, minutes));
            }
        }

        // My Teams: a game of the person's teams starting within 10 minutes, once per TV
        var teams = config.AlertsEnabled ? reminders.Teams(userId) : [];
        if (teams.Count > 0)
        {
            var programs = library.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [BaseItemKind.LiveTvProgram],
                MinStartDate = now.AddMinutes(-5),
                MaxStartDate = now.AddMinutes(10),
                Limit = 2000
            }).OfType<LiveTvProgram>();
            foreach (var program in programs)
            {
                var team = Teams.Match(teams, program.Name, program.EpisodeTitle);
                var start = DateTime.SpecifyKind(program.StartDate, DateTimeKind.Utc);
                if (team is null || !reminders.FirstAlert(userId, device, "team:" + program.Id.ToString("N"), start))
                {
                    continue;
                }

                var channelName = library.GetItemById(program.ChannelId)?.Name ?? string.Empty;
                var minutes = (int)Math.Ceiling((start - now).TotalMinutes);
                notices.Add(new LiveNotice("team", program.Id.ToString("N"), program.ChannelId.ToString("N"), channelName, program.Name, StartsText(program.Name, channelName, minutes), team, minutes));
            }
        }

        // Close game: a live game of the person's teams that's close in the final minutes, once per TV per game
        if (teams.Count > 0 && config.EspnScoresEnabled != false)
        {
            await espn.EnsureAsync(HttpContext.RequestAborted).ConfigureAwait(false);
            var live = library.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [BaseItemKind.LiveTvProgram],
                MinEndDate = now,
                MaxStartDate = now,
                IsSports = true,
                Limit = 2000
            }).OfType<LiveTvProgram>();
            foreach (var program in live)
            {
                if (!Teams.IsMatchup(program.Name) || Teams.Match(teams, program.Name, program.EpisodeTitle) is not { } team)
                {
                    continue;
                }

                if (espn.CloseGame(program.Name) is not { } game)
                {
                    continue;
                }

                var start = DateTime.SpecifyKind(program.StartDate, DateTimeKind.Utc);
                if (!reminders.FirstAlert(userId, device, "close:" + program.Id.ToString("N"), start))
                {
                    continue;
                }

                var channelName = library.GetItemById(program.ChannelId)?.Name ?? string.Empty;
                var on = string.IsNullOrEmpty(channelName) ? string.Empty : $" on {channelName}";
                var text = $"Close game — {game.Status} · {game.Score}{on}".Trim();
                notices.Add(new LiveNotice("close", program.Id.ToString("N"), program.ChannelId.ToString("N"), channelName, program.Name, text, team, 0));
            }
        }

        return Ok(new { Seconds = 60, Notices = notices.Take(5) });
    }

    private static string StartsText(string name, string channel, int minutes)
    {
        var on = string.IsNullOrEmpty(channel) ? string.Empty : $" on {channel}";
        return minutes > 0 ? $"{name} starts in {minutes} min{on}" : $"{name} is on now{on}";
    }

    private Guid? UserId => Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id) ? id : null;
}
