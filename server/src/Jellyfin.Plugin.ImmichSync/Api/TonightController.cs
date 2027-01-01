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
/// Tonight: what's on across the person's channels this evening, grouped (Movies, Sports, News, Kids, then the rest),
/// so they can see the evening at a glance and tune or set a reminder with one press. Read from the guide only.
/// </summary>
[ApiController]
[Route("Stingray/Tonight")]
[Authorize]
public class TonightController(ReminderService reminders, ILibraryManager library, IUserManager users, MediaBrowser.Common.Configuration.IConfigurationManager configuration) : ControllerBase
{
    private Guid UserId => Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var id) ? id : Guid.Empty;

    /// <summary>The evening's programmes, in category rows.</summary>
    /// <param name="offsetMinutes">The viewer's time zone as minutes from UTC (the TV sends this), so "evening" is their
    /// evening, not the server's. The server often runs on UTC.</param>
    /// <returns>WindowLabel and Rows of { Title, Items }.</returns>
    [HttpGet]
    public ActionResult Get([FromQuery] int offsetMinutes = 0)
    {
        if (users.GetUserById(UserId) is not { } user)
        {
            return Unauthorized();
        }

        var now = DateTime.UtcNow;

        // Tonight's primetime, in the VIEWER's local time: 7-11pm. Before then, preview the evening; after then, show
        // what's on for the next few hours so the screen is useful late as well. Window bounds are built as local wall
        // clock, then shifted back to UTC (local - offset) for the guide query.
        var offset = TimeSpan.FromMinutes(Math.Clamp(offsetMinutes, -14 * 60, 14 * 60));
        var localNow = now + offset;
        var sevenLocal = localNow.Date.AddHours(19);
        var elevenLocal = localNow.Date.AddHours(23);
        DateTime winStartLocal, winEndLocal;
        string label;
        if (localNow >= elevenLocal)
        {
            winStartLocal = localNow;
            winEndLocal = localNow.AddHours(3);
            label = "On now and next";
        }
        else if (localNow < sevenLocal)
        {
            winStartLocal = sevenLocal;
            winEndLocal = elevenLocal;
            label = "Tonight, 7-11pm";
        }
        else
        {
            winStartLocal = localNow;
            winEndLocal = elevenLocal;
            label = "On tonight";
        }

        var winStart = winStartLocal - offset;
        var winEnd = winEndLocal - offset;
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

        // Programmes overlapping the window, one tile per title (the same film or show mirrored on several channels
        // collapses to its soonest airing, lowest channel number breaking ties).
        var stationIds = Security.StationGateMiddleware.StationChannels(library, configuration);
        var all = library.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [BaseItemKind.LiveTvProgram],
                MinEndDate = DateTime.SpecifyKind(winStart, DateTimeKind.Utc),
                MaxStartDate = DateTime.SpecifyKind(winEnd, DateTimeKind.Utc),
                Limit = 5000
            })
            .OfType<LiveTvProgram>()
            // Stations (the library's own channels) aren't mixed in with TV
            .Where(p => !stationIds.Contains(Security.StationGate.Normal(p.ChannelId.ToString("N"))))
            .GroupBy(p => p.Name)
            .Select(g => g.OrderBy(p => p.StartDate).ThenBy(p => Num(ChannelOf(p.ChannelId)?.Number)).First())
            .ToList();

        object Tile(LiveTvProgram p)
        {
            var ch = ChannelOf(p.ChannelId);
            return new
            {
                ProgramId = p.Id.ToString("N"),
                ChannelId = p.ChannelId.ToString("N"),
                ChannelName = ch?.Name,
                ChannelNumber = ch?.Number,
                p.Name,
                Start = DateTime.SpecifyKind(p.StartDate, DateTimeKind.Utc),
                Live = p.StartDate <= now,
                Reminder = reminded.Contains(p.Id.ToString("N"))
            };
        }

        // Which category row a programme belongs in (first match wins); the rest fall into "More tonight".
        var taken = new HashSet<Guid>();
        object[] Row(Func<LiveTvProgram, bool> pick, int cap) => all
            .Where(p => !taken.Contains(p.Id) && pick(p))
            .OrderBy(p => p.StartDate)
            .ThenBy(p => Num(ChannelOf(p.ChannelId)?.Number))
            .Take(cap)
            .Select(p =>
            {
                taken.Add(p.Id);
                return Tile(p);
            })
            .ToArray();

        var rows = new List<object>();
        void Add(string title, object[] items)
        {
            if (items.Length > 0)
            {
                rows.Add(new { Title = title, Items = items });
            }
        }

        Add("Movies", Row(p => p.IsMovie, 60));
        Add("Sports", Row(p => p.IsSports, 60));
        Add("News", Row(p => p.IsNews, 40));
        Add("Kids", Row(p => p.IsKids, 40));
        Add("More tonight", Row(_ => true, 120));

        return Ok(new { WindowLabel = label, Rows = rows });
    }
}
