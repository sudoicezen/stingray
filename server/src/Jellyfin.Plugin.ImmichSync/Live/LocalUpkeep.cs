using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.LiveTv;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>A local station in Dispatcharr's Locals line-up that nobody needs any more.</summary>
/// <param name="Id">Dispatcharr's channel id.</param>
/// <param name="Number">The channel number.</param>
/// <param name="Name">The channel's name.</param>
public sealed record UnusedStation(int Id, string Number, string Name);

/// <summary>
/// Looks after the local stations Stingray adds to Dispatcharr's Locals line-up (one line-up, so one Jellyfin tuner,
/// shared by everyone). Each person's area is their ZIP code's stations plus, when they have their teams' home
/// stations added, those teams' home areas. In Stingray, a person sees their own area's stations and their
/// favourites; other areas' stations are left out of their guide unless they choose to see them. A station nobody's
/// area covers, nobody has as a favourite and nothing is set to record on is unused: the plugin page lists those to
/// remove, and when the administrator allows it they're removed by themselves once a day.
/// </summary>
public sealed class LocalUpkeep(
    ReminderService reminders,
    DispatcharrClient dispatcharr,
    ILibraryManager library,
    IUserManager users,
    IUserDataManager userData,
    ILiveTvManager liveTv,
    GuideRefresher guide,
    MediaBrowser.Common.Configuration.IConfigurationManager configuration,
    ILogger<LocalUpkeep> logger) : BackgroundService
{
    private readonly SemaphoreSlim _removing = new(1, 1);

    private static Configuration.PluginConfiguration Config => Plugin.Instance?.Configuration ?? new Configuration.PluginConfiguration();

    /// <summary>Gets what the last removal did, for the plugin page.</summary>
    public string LastResult { get; private set; } = string.Empty;

    /// <summary>The call signs of a person's area: their ZIP code's stations and their teams' home areas.</summary>
    /// <param name="zip">The ZIP code, or empty.</param>
    /// <param name="teams">Teams whose home stations they have added.</param>
    /// <returns>Call signs.</returns>
    public static HashSet<string> AreaCalls(string? zip, IEnumerable<string> teams)
    {
        var calls = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(zip))
        {
            calls.UnionWith(LocalStations.Near(zip).Select(n => n.Station.Call));
        }

        foreach (var team in teams)
        {
            if (TeamStations.HomeZip(team) is { } home)
            {
                calls.UnionWith(LocalStations.Near(home).Select(n => n.Station.Call));
            }
        }

        return calls;
    }

    /// <summary>The regional news channels of a person's area: their ZIP code's and their teams' home areas'.</summary>
    /// <param name="zip">The ZIP code, or empty.</param>
    /// <param name="teams">Teams whose home stations they have added.</param>
    /// <returns>Channel names.</returns>
    public static HashSet<string> AreaNews(string? zip, IEnumerable<string> teams)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        names.UnionWith(RegionalNews.Near(zip).Select(n => n.Name));
        foreach (var team in teams)
        {
            if (TeamStations.HomeZip(team) is { } home)
            {
                names.UnionWith(RegionalNews.Near(home).Select(n => n.Name));
            }
        }

        return names;
    }

    /// <summary>The channels other areas' local stations are on, to leave out of this person's guide.</summary>
    /// <param name="userId">The person.</param>
    /// <returns>Channel ids (no dashes); none when the person has no ZIP code or teams' home stations.</returns>
    public List<string> HiddenFor(Guid userId)
    {
        if (users.GetUserById(userId) is not { } user)
        {
            return [];
        }

        var person = reminders.For(userId);
        var teams = person.TeamStations ? person.Teams : [];
        var area = AreaCalls(person.Zip, teams);
        if (area.Count == 0)
        {
            return [];
        }

        var news = AreaNews(person.Zip, teams);
        var hidden = new List<string>();
        foreach (var channel in LocalsChannels(user))
        {
            var calls = LocalStations.CallSigns(channel.Name).ToList();
            // Regional news: shown in its own area; anything else Stingray doesn't know is left alone
            var regional = calls.Count == 0 && RegionalNews.Find(channel.Name) is not null;
            if ((calls.Count == 0 && !regional) || calls.Any(area.Contains) || (regional && news.Contains(channel.Name.Trim()))
                || userData.GetUserData(user, channel)?.IsFavorite == true)
            {
                continue;
            }

            hidden.Add(channel.Id.ToString("N"));
        }

        return hidden;
    }

    /// <summary>The Locals line-up's stations nobody needs: no one's area, favourite or recording.</summary>
    /// <param name="ct">Cancellation.</param>
    /// <returns>The unused stations.</returns>
    public async Task<List<UnusedStation>> UnusedAsync(CancellationToken ct)
    {
        if (!dispatcharr.IsConfigured)
        {
            return [];
        }

        var needed = new HashSet<string>(StringComparer.Ordinal);
        var neededNews = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, zip, teams) in reminders.LocalAreas())
        {
            needed.UnionWith(AreaCalls(zip, teams));
            neededNews.UnionWith(AreaNews(zip, teams));
        }

        // Kept whatever the areas say: someone's favourite, or set to record
        var timers = (await liveTv.GetTimers(new TimerQuery(), ct).ConfigureAwait(false)).Items.Select(t => t.ChannelId);
        var series = (await liveTv.GetSeriesTimers(new SeriesTimerQuery(), ct).ConfigureAwait(false)).Items.Select(t => t.ChannelId);
        var recorded = timers.Concat(series).Where(id => id != Guid.Empty).Select(id => id.ToString("N")).ToHashSet(StringComparer.Ordinal);
        var everyone = users.GetUsers().ToList();
        foreach (var channel in LocalsChannels(null))
        {
            if (recorded.Contains(channel.Id.ToString("N")) || everyone.Any(u => userData.GetUserData(u, channel)?.IsFavorite == true))
            {
                needed.UnionWith(LocalStations.CallSigns(channel.Name));
                neededNews.Add(channel.Name.Trim());
            }
        }

        var groups = await dispatcharr.GetAllAsync("/api/channels/groups/", ct).ConfigureAwait(false);
        var groupId = groups
            .Where(g => g.TryGetProperty("id", out _) && string.Equals(Str(g, "name"), Config.LocalsLineup, StringComparison.OrdinalIgnoreCase))
            .Select(g => g.GetProperty("id").GetInt32())
            .FirstOrDefault();
        if (groupId == 0)
        {
            return [];
        }

        var unused = new List<UnusedStation>();
        foreach (var c in await dispatcharr.GetAllAsync("/api/channels/channels/", ct).ConfigureAwait(false))
        {
            if (!c.TryGetProperty("channel_group_id", out var g) || g.ValueKind != JsonValueKind.Number || g.GetInt32() != groupId)
            {
                continue;
            }

            var name = Str(c, "name");
            var calls = LocalStations.CallSigns(name).ToList();
            var regional = calls.Count == 0 && RegionalNews.Find(name) is not null;
            if ((calls.Count == 0 && !regional) || calls.Any(needed.Contains) || (regional && neededNews.Contains(name.Trim())))
            {
                continue; // not a channel Stingray knows (left alone), or still needed
            }

            var number = c.TryGetProperty("channel_number", out var n) && n.ValueKind == JsonValueKind.Number
                ? n.GetDouble().ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                : string.Empty;
            unused.Add(new UnusedStation(c.GetProperty("id").GetInt32(), number, name));
        }

        return unused.OrderBy(u => u.Number, StringComparer.Ordinal).ToList();
    }

    /// <summary>Removes the unused stations from Dispatcharr (worked out again now, so nothing needed goes).</summary>
    /// <param name="only">Just these Dispatcharr ids (still only if unused), or null for all.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>How many were removed.</returns>
    public async Task<int> RemoveUnusedAsync(IReadOnlyCollection<int>? only, CancellationToken ct)
    {
        await _removing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var removed = new List<string>();
            foreach (var station in await UnusedAsync(ct).ConfigureAwait(false))
            {
                if (only is not null && !only.Contains(station.Id))
                {
                    continue;
                }

                using var _ = await dispatcharr.SendJsonAsync(HttpMethod.Delete, $"/api/channels/channels/{station.Id}/", null, ct).ConfigureAwait(false);
                removed.Add(station.Name);
                logger.LogInformation("Stingray: removed local station {Name} (channel {Number}): nobody needs it any more", station.Name, station.Number);
            }

            if (removed.Count > 0)
            {
                guide.RequestSoon();
            }

            LastResult = $"{DateTime.UtcNow:u}: removed {removed.Count}" + (removed.Count > 0 ? ": " + string.Join(", ", removed) : string.Empty);
            return removed.Count;
        }
        finally
        {
            _removing.Release();
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Not straight after starting (someone may be partway through setting up an area), then once a day
        try
        {
            await Task.Delay(TimeSpan.FromHours(6), stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                if (Config.LocalsRemoveUnused && dispatcharr.IsConfigured)
                {
                    try
                    {
                        await RemoveUnusedAsync(null, stoppingToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "Stingray: couldn't remove unused local stations");
                    }
                }

                await Task.Delay(TimeSpan.FromHours(24), stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    // Jellyfin's channels from the Locals line-up's tuner (for this person, or everyone's)
    private List<LiveTvChannel> LocalsChannels(Jellyfin.Database.Implementations.Entities.User? user)
    {
        var path = "/output/m3u/" + Uri.EscapeDataString(Config.LocalsLineup);
        var prefixes = (configuration.GetConfiguration<LiveTvOptions>("livetv").TunerHosts ?? [])
            .Where(h => (h.Url ?? string.Empty).Contains(path, StringComparison.OrdinalIgnoreCase))
            .Select(h => ChannelTagPlan.ChannelIdPrefix(h.Type, h.Url))
            .ToList();
        if (prefixes.Count == 0)
        {
            return [];
        }

        var query = user is null ? new InternalItemsQuery() : new InternalItemsQuery(user);
        query.IncludeItemTypes = [BaseItemKind.LiveTvChannel];
        return library.GetItemList(query).OfType<LiveTvChannel>()
            .Where(c => prefixes.Any(p => (c.ExternalId ?? string.Empty).StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    private static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
}
