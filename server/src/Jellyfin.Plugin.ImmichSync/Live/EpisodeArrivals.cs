using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// New episodes of the shows each person watches: every episode added to the library (downloaded, recorded or on
/// demand) is noted, and a person's TV is told once about the new episodes of series they've watched an episode of.
/// Told on the first of their TVs that asks (Stingray's server notices), from when Stingray Server started.
/// </summary>
public sealed class EpisodeArrivals(ILibraryManager libraryManager, IUserManager userManager) : IHostedService
{
    private const int Keep = 500;
    private readonly ConcurrentQueue<Arrival> _arrivals = new();
    private readonly ConcurrentDictionary<Guid, DateTime> _toldUntil = new();

    /// <summary>An episode that arrived.</summary>
    /// <param name="EpisodeId">The episode.</param>
    /// <param name="SeriesId">Its series.</param>
    /// <param name="At">When (UTC).</param>
    public sealed record Arrival(Guid EpisodeId, Guid SeriesId, DateTime At);

    /// <summary>One notice: a series with its new episodes, in order.</summary>
    /// <param name="SeriesName">The series.</param>
    /// <param name="Episodes">"S10E9 The Last One", ...</param>
    public sealed record NewEpisodes(string SeriesName, IReadOnlyList<string> Episodes);

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        libraryManager.ItemAdded += OnItemAdded;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        libraryManager.ItemAdded -= OnItemAdded;
        return Task.CompletedTask;
    }

    private void OnItemAdded(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is not Episode { IsVirtualItem: false } episode || episode.SeriesId == Guid.Empty)
        {
            return;
        }

        _arrivals.Enqueue(new Arrival(episode.Id, episode.SeriesId, DateTime.UtcNow));
        while (_arrivals.Count > Keep && _arrivals.TryDequeue(out _))
        {
        }
    }

    /// <summary>How an episode is named in a notice: "S10E9 The Last One", or its title.</summary>
    /// <param name="season">Season number.</param>
    /// <param name="episode">Episode number.</param>
    /// <param name="title">Title.</param>
    /// <returns>The name.</returns>
    public static string Label(int? season, int? episode, string? title)
    {
        var number = season is { } s && episode is { } n ? string.Create(CultureInfo.InvariantCulture, $"S{s}E{n}") : null;
        return string.Join(" ", new[] { number, title }.Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    /// <summary>The notice text for one series.</summary>
    /// <param name="news">The series and its new episodes.</param>
    /// <returns>The text.</returns>
    public static string Text(NewEpisodes news) =>
        news.Episodes.Count == 1
            ? $"New episode of {news.SeriesName}: {news.Episodes[0]}"
            : $"{news.Episodes.Count} new episodes of {news.SeriesName}: {news.Episodes[0]} to {news.Episodes[^1]}";

    /// <summary>
    /// The new episodes this person hasn't been told about, of series they've watched an episode of and that they
    /// haven't watched yet themselves. At most three series. Marks them told.
    /// </summary>
    /// <param name="userId">The person.</param>
    /// <returns>Notices, one per series.</returns>
    public IReadOnlyList<NewEpisodes> TakeFor(Guid userId)
    {
        var now = DateTime.UtcNow;
        // The first time a person asks, from now on: no backlog
        var since = _toldUntil.GetOrAdd(userId, now);
        _toldUntil[userId] = now;
        var user = userManager.GetUserById(userId);
        if (user is null)
        {
            return [];
        }

        var result = new List<NewEpisodes>();
        foreach (var group in _arrivals.Where(a => a.At > since && a.At <= now).GroupBy(a => a.SeriesId))
        {
            if (libraryManager.GetItemById(group.Key) is not Series series)
            {
                continue;
            }

            // Watched at least one episode of it
            var watched = libraryManager.GetItemList(new InternalItemsQuery(user)
            {
                IncludeItemTypes = [BaseItemKind.Episode],
                AncestorIds = [series.Id],
                Recursive = true,
                IsPlayed = true,
                Limit = 1
            }).Count > 0;
            if (!watched)
            {
                continue;
            }

            var episodes = group
                .Select(a => libraryManager.GetItemById(a.EpisodeId) as Episode)
                .Where(e => e is not null && !e.IsPlayed(user, null) && e.IsVisible(user))
                .DistinctBy(e => e!.Id)
                .OrderBy(e => e!.ParentIndexNumber ?? 0).ThenBy(e => e!.IndexNumber ?? 0)
                .Select(e => Label(e!.ParentIndexNumber, e.IndexNumber, e.Name))
                .Distinct()
                .ToList();
            if (episodes.Count > 0)
            {
                result.Add(new NewEpisodes(series.Name, episodes));
            }

            if (result.Count == 3)
            {
                break;
            }
        }

        return result;
    }
}
