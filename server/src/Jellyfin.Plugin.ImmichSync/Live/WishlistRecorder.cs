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
/// Wishlists (see <see cref="WishlistPlan"/>): every 30 minutes, and straight after someone adds a rule, schedules the
/// coming airings that match each person's rules, as ordinary one-off recordings. Off unless the administrator allows it.
/// </summary>
public sealed class WishlistRecorder(ReminderService reminders, ILibraryManager library, ILiveTvManager liveTv, IUserManager users, ILogger<WishlistRecorder> logger) : BackgroundService
{
    private readonly SemaphoreSlim _wake = new(0, 1);

    /// <summary>Gets a value indicating whether the administrator allows Wishlists.</summary>
    public static bool Enabled => Plugin.Instance?.Configuration.WishlistsEnabled == true;

    /// <summary>Runs a pass soon (after a rule is added).</summary>
    public void Wake()
    {
        if (_wake.CurrentCount == 0)
        {
            try
            {
                _wake.Release();
            }
            catch (SemaphoreFullException)
            {
            }
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(4), stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                if (Enabled)
                {
                    await RunAsync(stoppingToken).ConfigureAwait(false);
                }

                await _wake.WaitAsync(TimeSpan.FromMinutes(30), stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var people = reminders.WishlistPeople();
        if (people.Count == 0)
        {
            return;
        }

        try
        {
            var now = DateTime.UtcNow;
            var cap = Math.Clamp(Plugin.Instance?.Configuration.WishlistsMaxPerRule ?? 10, 1, 50);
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

            // What's already set to record, by programme and by episode (so a rule never records an episode twice)
            var timers = (await liveTv.GetTimers(new TimerQuery(), cancellationToken).ConfigureAwait(false)).Items
                .Where(t => !string.IsNullOrEmpty(t.ProgramId) && t.Status != RecordingStatus.Cancelled).ToList();
            var programs = timers.Select(t => t.ProgramId!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var episodes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in timers)
            {
                if (Guid.TryParse(t.ProgramId, out var pid) && library.GetItemById(pid) is LiveTvProgram tp)
                {
                    episodes.Add(WishlistPlan.EpisodeKey(ShowAirings.From(tp, ChannelOf(tp.ChannelId))));
                }
            }

            foreach (var (userId, rules) in people)
            {
                if (users.GetUserById(userId) is not { } user)
                {
                    continue;
                }

                foreach (var rule in rules)
                {
                    // Let Jellyfin narrow by the rule's channel, genre and a word: the whole guide is too big to read
                    var query = new InternalItemsQuery(user)
                    {
                        IncludeItemTypes = [BaseItemKind.LiveTvProgram],
                        MinStartDate = now,
                        MaxStartDate = now + WishlistPlan.Horizon,
                        Limit = 20000
                    };
                    if (Guid.TryParse(rule.ChannelId, out var ruleChannel))
                    {
                        query.ChannelIds = [ruleChannel];
                    }

                    if (!string.IsNullOrWhiteSpace(rule.Genre))
                    {
                        query.Genres = [rule.Genre.Trim()];
                    }

                    if (ShowCatalog.LongestWord(rule.Words) is { Length: > 0 } word)
                    {
                        query.NameContains = word;
                    }

                    // Adult channels only when the rule names one
                    var pool = library.GetItemList(query)
                        .OfType<LiveTvProgram>()
                        .Select(p => (Program: p, Channel: ChannelOf(p.ChannelId)))
                        .Where(x => x.Channel is not null
                            && (!string.IsNullOrWhiteSpace(rule.ChannelId) || !x.Channel.Tags.Any(t => string.Equals(t, "Adult", StringComparison.OrdinalIgnoreCase))))
                        .Select(x => ShowAirings.From(x.Program, x.Channel))
                        .Where(a => !ShowCatalog.IsPlaceholder(a))
                        .ToList();
                    foreach (var a in WishlistPlan.ToRecord(rule, pool, programs, episodes, now, cap))
                    {
                        try
                        {
                            var d = await liveTv.GetNewTimerDefaults(a.ProgramId, cancellationToken).ConfigureAwait(false);
                            await liveTv.CreateTimer(
                                new TimerInfoDto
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
                                },
                                cancellationToken).ConfigureAwait(false);
                            programs.Add(a.ProgramId);
                            episodes.Add(WishlistPlan.EpisodeKey(a));
                            reminders.NoteWishlistScheduled(userId, a.ProgramId, rule.Id, a.Start);
                            logger.LogInformation("Stingray: recording {Name} {Episode} ({Channel}) for a Wishlist", a.Name, a.Episode, a.ChannelName);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            logger.LogWarning("Stingray: couldn't schedule {Name} for a Wishlist: {Message}", a.Name, ex.Message);
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Stingray: Wishlists pass failed: {Message}", ex.Message);
        }
    }
}
