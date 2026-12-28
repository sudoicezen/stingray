using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.LiveTv;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// Records every game of a person's teams (My Teams, with Record my teams' games on), whichever channel it turns up
/// on: event channels change number from game to game, so an ordinary series recording can't follow a team. Every 30
/// minutes it looks 36 hours ahead and schedules each game once (the same game on several channels, the home and
/// away feeds, is recorded once).
/// </summary>
public sealed class TeamRecorder(ReminderService reminders, ILibraryManager library, ILiveTvManager liveTv, IUserManager users, ILogger<TeamRecorder> logger) : BackgroundService
{
    /// <summary>One programme for the recorder's choice.</summary>
    /// <param name="Id">Its id.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Start">When it starts.</param>
    /// <param name="Team">The person's team playing.</param>
    public sealed record Game(string Id, string Name, DateTime Start, string Team = "");

    /// <summary>The games to schedule: one per name and start time, leaving out any already scheduled.</summary>
    /// <param name="games">Matching games.</param>
    /// <param name="alreadyScheduled">Programme ids with a recording.</param>
    /// <returns>The programmes to record.</returns>
    public static List<Game> ToSchedule(IEnumerable<Game> games, IReadOnlySet<string> alreadyScheduled)
    {
        var list = games.ToList();
        var taken = list.Where(g => alreadyScheduled.Contains(g.Id)).Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<Game>();
        foreach (var game in list.OrderBy(g => g.Start))
        {
            if (taken.Add(Key(game)))
            {
                result.Add(game);
            }
        }

        return result;
    }

    // The same game on several channels and under several names ("Giants at Lions", "Giants vs. Lions (ESP)"): the
    // same team starting within the same half hour
    private static string Key(Game g)
    {
        var slot = new DateTime(g.Start.Ticks - (g.Start.Ticks % TimeSpan.FromMinutes(30).Ticks), DateTimeKind.Utc);
        var who = string.IsNullOrEmpty(g.Team) ? g.Name.Split('|', '(')[0].Trim() : g.Team;
        return who.ToLowerInvariant() + "@" + slot.ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunAsync(stoppingToken).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromMinutes(30), stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var people = reminders.TeamRecorders();
        if (people.Count == 0)
        {
            return;
        }

        try
        {
            var timers = (await liveTv.GetTimers(new TimerQuery(), cancellationToken).ConfigureAwait(false)).Items;
            var scheduled = timers.Where(t => !string.IsNullOrEmpty(t.ProgramId) && t.Status != RecordingStatus.Cancelled)
                .Select(t => t.ProgramId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var now = DateTime.UtcNow;
            foreach (var (userId, teams) in people)
            {
                if (users.GetUserById(userId) is not { } user)
                {
                    continue;
                }

                var games = library.GetItemList(new InternalItemsQuery(user)
                    {
                        IncludeItemTypes = [BaseItemKind.LiveTvProgram],
                        MinStartDate = now.AddMinutes(-10),
                        MaxStartDate = now.AddHours(36),
                        Limit = 5000
                    })
                    .OfType<LiveTvProgram>()
                    .Select(p => (Program: p, Team: Teams.Match(teams, p.Name, p.EpisodeTitle)))
                    .Where(x => x.Team is not null)
                    .Select(x => new Game(x.Program.Id.ToString("N"), x.Program.Name ?? string.Empty, x.Program.StartDate, x.Team!));
                foreach (var game in ToSchedule(games, scheduled))
                {
                    try
                    {
                        // Jellyfin's defaults for this programme (padding, channel, times), as a one-off recording
                        var d = await liveTv.GetNewTimerDefaults(game.Id, cancellationToken).ConfigureAwait(false);
                        var timer = new TimerInfoDto
                        {
                            ProgramId = d.ProgramId,
                            ChannelId = d.ChannelId,
                            Name = d.Name,
                            StartDate = d.StartDate,
                            EndDate = d.EndDate,
                            PrePaddingSeconds = d.PrePaddingSeconds,
                            PostPaddingSeconds = d.PostPaddingSeconds,
                            IsPrePaddingRequired = d.IsPrePaddingRequired,
                            IsPostPaddingRequired = d.IsPostPaddingRequired,
                            KeepUntil = d.KeepUntil,
                            Priority = d.Priority,
                            ServiceName = d.ServiceName
                        };
                        await liveTv.CreateTimer(timer, cancellationToken).ConfigureAwait(false);
                        scheduled.Add(game.Id);
                        logger.LogInformation("Stingray: recording {Game} (My Teams)", game.Name);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning("Stingray: couldn't schedule {Game} for My Teams: {Message}", game.Name, ex.Message);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Stingray: My Teams recording check failed");
        }
    }
}
