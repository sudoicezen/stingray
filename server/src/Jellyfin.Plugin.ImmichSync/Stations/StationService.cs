using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.LiveTv;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Stations;

/// <summary>
/// Stations (off unless the administrator turns them on): keeps every station planned a few days ahead, reading the
/// library at most every few hours, and answers what is on. Files live in the plugin's data folder, one per station;
/// published programmes are never changed, except that changing a station's rules replans it from the end of what is
/// on now.
/// </summary>
public sealed class StationService(ILibraryManager library, IUserManager users, IApplicationPaths paths, MediaBrowser.Controller.IServerApplicationHost host, IConfigurationManager configuration, ITunerHostManager tunerHosts, IListingsManager listings, Live.GuideRefresher guide, ILiveTvManager liveTv, ILogger<StationService> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan TitlesFor = TimeSpan.FromHours(6);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private readonly string _folder = Path.Combine(paths.PluginConfigurationsPath, "Stingray", "stations");
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<string, StationSchedule> _schedules = [];
    private List<StationTitle>? _titles;
    private DateTime _titlesAt;
    private StationList? _list;

    /// <summary>Gets a value indicating whether the administrator turned stations on.</summary>
    public static bool Enabled => Plugin.Instance?.Configuration.StationsEnabled == true;

    /// <summary>Gets what the planner last did, in words.</summary>
    public string Status { get; private set; } = string.Empty;

    /// <summary>Gets the time zone stations follow (day parts and seasons are local): the one set on the settings page,
    /// else the server's own (in Docker often UTC, which would put prime time in the afternoon).</summary>
    public static TimeZoneInfo Zone
    {
        get
        {
            var id = Plugin.Instance?.Configuration.StationsTimeZone;
            if (!string.IsNullOrWhiteSpace(id))
            {
                try
                {
                    return TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
                }
                catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
                {
                    // fall back to the server's own
                }
            }

            return TimeZoneInfo.Local;
        }
    }

    private static PlannerSettings Settings
    {
        get
        {
            var c = Plugin.Instance?.Configuration;
            return new PlannerSettings(
                Math.Clamp((c?.StationsPrimeSharePercent ?? 25) / 100.0, 0.05, 1),
                Math.Clamp(c?.StationsRepeatDays ?? 14, 1, 120),
                c?.StationsSeasonal != false);
        }
    }

    private static int PlanDays => Math.Clamp(Plugin.Instance?.Configuration.StationsPlanDays ?? 3, 1, 7);

    /// <summary>The saved station list.</summary>
    /// <returns>The list.</returns>
    public StationList List() => _list ??= Load<StationList>(Path.Combine(_folder, "channels.json")) ?? new StationList();

    /// <summary>Every station: the owner's, plus each built-in tradition's station when the library has its titles
    /// (Harry Potter: numbered just below the first station number, on every November and December).</summary>
    /// <returns>The stations.</returns>
    public List<StationChannel> Channels()
    {
        var list = List();
        var all = new List<StationChannel>(list.Channels);
        var titles = Titles(false);
        var number = (Plugin.Instance?.Configuration.StationsNumberStart ?? 900) - 1;
        foreach (var tradition in StationRules.Traditions)
        {
            if (!titles.Any(t => StationRules.Belongs(tradition, t)))
            {
                continue;
            }

            while (all.Any(c => c.Number == number))
            {
                number--;
            }

            all.Add(new StationChannel
            {
                Id = BuiltInPrefix + tradition.Key,
                Name = $"{host.FriendlyName} {tradition.Name}".Trim(),
                Number = number--,
                Kind = StationKind.Both,
                Template = StationTemplate.Marathon,
                Tradition = tradition.Key,
                Note = $"Built in: every year from {new DateTime(2000, tradition.FromMonth, tradition.FromDay):MMMM d} to {new DateTime(2000, tradition.ToMonth, tradition.ToDay):MMMM d}, in order"
            });
        }

        return all;
    }

    /// <summary>The id prefix of built-in tradition stations (not part of the owner's list).</summary>
    public const string BuiltInPrefix = "tradition-";

    /// <summary>Saves the station list and plans any station that changed.</summary>
    /// <param name="list">The new list.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>A task.</returns>
    public async Task SaveListAsync(StationList list, CancellationToken ct)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            list.Channels.RemoveAll(c => c.Id.StartsWith(BuiltInPrefix, StringComparison.Ordinal));
            Directory.CreateDirectory(_folder);
            Save(Path.Combine(_folder, "channels.json"), list);
            _list = list;
            // A station taken off the list: its schedule goes too
            foreach (var file in Directory.GetFiles(_folder, "*.schedule.json"))
            {
                var id = Path.GetFileName(file).Split('.')[0];
                if (list.Channels.All(c => c.Id != id) && !id.StartsWith(BuiltInPrefix, StringComparison.Ordinal))
                {
                    File.Delete(file);
                    _schedules.Remove(id);
                }
            }
        }
        finally
        {
            _lock.Release();
        }

        await PlanAsync(false, ct).ConfigureAwait(false);
    }

    /// <summary>Starter stations for this library (not saved): none named after a network the live line-up carries, and
    /// numbered clear of live channels and saved stations.</summary>
    /// <returns>The proposals.</returns>
    public List<StationChannel> Propose()
    {
        var c = Plugin.Instance?.Configuration;
        var list = List();
        var live = Live();
        var taken = live.Select(l => l.Number).OfType<int>().Concat(Channels().Select(x => x.Number)).ToHashSet();
        var first = Math.Max(c?.StationsNumberStart ?? 900, list.Channels.Count > 0 ? list.Channels.Max(x => x.Number) + 1 : 0);
        return StationStarters.Propose(Titles(true), Math.Clamp(c?.StationsMinHours ?? 40, 1, 1000), first, DateTime.UtcNow, list, host.FriendlyName, [.. live.Select(l => l.Name)], taken);
    }

    /// <summary>The live channels' names and whole guide numbers.</summary>
    /// <returns>Name and number (null when it has none).</returns>
    public List<(string Name, int? Number)> Live() =>
        [.. library.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.LiveTvChannel] })
            .OfType<LiveTvChannel>().Select(ch => (ch.Name ?? string.Empty, StationRules.Whole(ch.Number)))];

    /// <summary>Where stations' numbers stand against the live line-up: whether the first station number's block of a
    /// hundred is clear, the first free block otherwise, and any saved station sharing a live channel's number.</summary>
    /// <returns>The numbers.</returns>
    public object Numbers()
    {
        var used = Live().Select(l => l.Number).OfType<int>().ToHashSet();
        var start = Plugin.Instance?.Configuration.StationsNumberStart ?? 900;
        var clashes = List().Channels.Where(c => used.Contains(c.Number)).Select(c => c.Number).OrderBy(n => n).ToList();
        return new
        {
            Start = start,
            Clear = StationRules.Clear(used, start),
            Suggested = StationRules.FreeBlock(used),
            LiveCount = used.Count,
            LiveLowest = used.Count > 0 ? used.Min() : (int?)null,
            LiveHighest = used.Count > 0 ? used.Max() : (int?)null,
            Clashes = clashes
        };
    }

    /// <summary>How many hours of content a station's rules find.</summary>
    /// <param name="channel">The station.</param>
    /// <returns>Hours.</returns>
    public double Hours(StationChannel channel) =>
        StationPlanner.Pool(channel, Titles(false), DateTime.UtcNow, List()).Sum(u => u.Items.Sum(i => i.Minutes)) / 60.0;

    /// <summary>A station's schedule (a copy).</summary>
    /// <param name="id">The station id.</param>
    /// <returns>Its programmes, or an empty list.</returns>
    public List<StationSlot> Slots(string id) => [.. Schedule(id).Slots];

    /// <summary>What is on a station at a time, and what comes next.</summary>
    /// <param name="id">The station id.</param>
    /// <param name="at">The time (UTC).</param>
    /// <returns>The programme on and the next one, either possibly null.</returns>
    public (StationSlot? Now, StationSlot? Next) At(string id, DateTime at)
    {
        var slots = Schedule(id).Slots;
        var index = slots.FindIndex(s => s.Start <= at && s.End > at);
        return index < 0 ? (null, slots.FirstOrDefault(s => s.Start > at)) : (slots[index], index + 1 < slots.Count ? slots[index + 1] : null);
    }

    /// <summary>Whether a station is showing now: on, and in season for a seasonal one.</summary>
    /// <param name="channel">The station.</param>
    /// <param name="at">The time (UTC).</param>
    /// <returns>True when it is.</returns>
    public static bool OnAir(StationChannel channel, DateTime at)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(at, Zone);
        if (!channel.Enabled)
        {
            return false;
        }

        if (StationRules.Traditions.FirstOrDefault(x => x.Key == channel.Tradition) is { } tradition)
        {
            return StationRules.InTradition(tradition, local);
        }

        return channel.Season is not { Length: > 0 } season || StationRules.InSeason(season, local);
    }

    /// <summary>Whether a person may see a station: everything it plays now and next is visible to them (library
    /// access and parental limits, as Jellyfin decides).</summary>
    /// <param name="id">The station id.</param>
    /// <param name="user">The person.</param>
    /// <param name="at">The time (UTC).</param>
    /// <returns>True when they may.</returns>
    public bool VisibleTo(string id, User user, DateTime at)
    {
        var upcoming = Schedule(id).Slots.Where(s => s.End > at).Take(6).ToList();
        return upcoming.Count > 0 && upcoming.All(s => library.GetItemById(s.ItemId) is { } item && item.IsVisible(user));
    }

    /// <summary>Plans every station now.</summary>
    /// <param name="replan">Drop what is planned after the programme on now and plan again.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>A task.</returns>
    public async Task PlanAsync(bool replan, CancellationToken ct)
    {
        if (!Enabled)
        {
            await RemoveTunerAsync().ConfigureAwait(false);
            return;
        }

        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = DateTime.UtcNow;
            var titles = Titles(replan);
            var list = List();
            var added = 0;
            var replanned = replan;
            var channels = Channels();
            foreach (var channel in channels.Where(c => c.Enabled))
            {
                var schedule = Schedule(channel.Id);
                var rules = Fingerprint(channel);
                if (replan || schedule.Rules != rules)
                {
                    schedule.Slots.RemoveAll(s => s.Start > now);
                    schedule.Rules = rules;
                    replanned = true;
                }

                added += StationPlanner.Extend(channel, titles, schedule, now, now.AddDays(PlanDays), Settings, Zone, list);
                Directory.CreateDirectory(_folder);
                Save(Path.Combine(_folder, channel.Id + ".schedule.json"), schedule);
            }

            await KeepTunerAsync(replanned, ct).ConfigureAwait(false);
            Status = $"Planned {channels.Count(c => c.Enabled)} stations {PlanDays} days ahead at {DateTime.Now:t} ({added} new programmes, {titles.Count} titles).";
            logger.LogInformation("Stingray: stations: {Status}", Status);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Status = "Planning failed: " + ex.Message;
            logger.LogWarning(ex, "Stingray: stations planning failed");
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Stations can't be recorded: a recording set some other way (a wishlist, an app the gate can't see) is
        // cancelled as soon as it appears
        liveTv.TimerCreated += (_, _) => _ = CancelStationRecordingsAsync();
        liveTv.SeriesTimerCreated += (_, _) => _ = CancelStationRecordingsAsync();
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                await PlanAsync(false, stoppingToken).ConfigureAwait(false);
                await CancelStationRecordingsAsync().ConfigureAwait(false);
                await Task.Delay(Tick, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>The group (and tag) every station carries in Live TV, for the guide's Stations filter.</summary>
    public const string Group = "Stations";

    private const string TunerNameSuffix = " Stations";
    private string _guideShape = string.Empty;
    private Dictionary<string, int>? _levels;
    private DateTime _levelsAt;

    /// <summary>Gets the secret in the tuner's addresses, made on first use.</summary>
    public static string TunerKey
    {
        get
        {
            var plugin = Plugin.Instance;
            if (plugin is null)
            {
                return string.Empty;
            }

            if (string.IsNullOrWhiteSpace(plugin.Configuration.StationsTunerKey))
            {
                plugin.Configuration.StationsTunerKey = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
                plugin.SaveConfiguration();
            }

            return plugin.Configuration.StationsTunerKey;
        }
    }

    /// <summary>The stations on the Live TV guide now: on, in season, and under the rating cut-off, in number order.</summary>
    /// <returns>The stations.</returns>
    public List<StationChannel> GuideChannels()
    {
        var now = DateTime.UtcNow;
        var cutoff = Plugin.Instance?.Configuration.StationsGuideMaxRating;
        return [.. Channels().Where(c => OnAir(c, now) && StationTuner.AllowedOnGuide(string.IsNullOrWhiteSpace(cutoff) ? 0 : HighestLevel(c), cutoff)).OrderBy(c => c.Number)];
    }

    /// <summary>What the guide shows about a programme's film or episode.</summary>
    /// <param name="itemId">The item.</param>
    /// <returns>Its details, or null when it's gone.</returns>
    public StationProgrammeInfo? ProgrammeInfo(Guid itemId)
    {
        if (library.GetItemById(itemId) is not { } item)
        {
            return null;
        }

        var episode = item as Episode;
        var image = episode is not null && episode.SeriesId != Guid.Empty ? episode.SeriesId : item.Id;
        return new StationProgrammeInfo(
            item.Overview,
            item.Genres is { Length: > 0 } g ? g : (episode?.Series?.Genres ?? []),
            string.IsNullOrEmpty(item.OfficialRating) ? episode?.Series?.OfficialRating : item.OfficialRating,
            item.ProductionYear,
            episode is null,
            episode?.ParentIndexNumber,
            episode?.IndexNumber,
            episode?.Name,
            $"{LocalUrl()}/Items/{image:N}/Images/{(episode is null ? "Backdrop" : "Primary")}?maxWidth=960");
    }

    // The highest parental level among what a station can play (worked out at most every few hours)
    private int HighestLevel(StationChannel c)
    {
        if (_levels is null || DateTime.UtcNow - _levelsAt > TitlesFor)
        {
            _levels = [];
            _levelsAt = DateTime.UtcNow;
        }

        if (!_levels.TryGetValue(c.Id, out var level))
        {
            var items = StationPlanner.Pool(c, Titles(false), DateTime.UtcNow, List()).SelectMany(u => u.Items).ToList();
            level = items.Count == 0 ? 0 : items.Max(i => StationRules.Level(i.OfficialRating));
            _levels[c.Id] = level;
        }

        return level;
    }

    // Jellyfin reaching itself: localhost, never the container's address (that changes, and Jellyfin makes its channel
    // ids from the tuner's address, so a new address would make every station a new channel)
    private string LocalUrl()
    {
        var baseUrl = (configuration.GetConfiguration("network") as MediaBrowser.Common.Net.NetworkConfiguration)?.BaseUrl?.TrimEnd('/') ?? string.Empty;
        return $"http://localhost:{host.HttpPort}{baseUrl}";
    }

    private string TunerBase() => $"{LocalUrl()}{StationTuner.PathPrefix}{TunerKey}";

    // Stations are a Jellyfin tuner and guide of their own: added when stations are on, kept pointing at this server,
    // tagged for the guide's filter, and the guide refreshed when the line-up or a schedule changes
    private async Task KeepTunerAsync(bool replanned, CancellationToken ct)
    {
        try
        {
            var options = configuration.GetConfiguration<LiveTvOptions>("livetv");
            var m3u = TunerBase() + "/stations.m3u";
            var xml = TunerBase() + "/guide.xml";
            var tuner = (options.TunerHosts ?? []).FirstOrDefault(h => (h.Url ?? string.Empty).Contains(StationTuner.PathPrefix, StringComparison.OrdinalIgnoreCase));
            var changed = false;
            if (tuner is null || !string.Equals(tuner.Url, m3u, StringComparison.Ordinal))
            {
                tuner ??= new TunerHostInfo { Type = "m3u", TunerCount = 0, ImportFavoritesOnly = false, AllowHWTranscoding = true };
                tuner.Url = m3u;
                tuner.FriendlyName = host.FriendlyName + TunerNameSuffix;
                tuner = await tunerHosts.SaveTunerHost(tuner).ConfigureAwait(false);
                changed = true;
                logger.LogInformation("Stingray: stations added to Live TV as the tuner {Name}", tuner.FriendlyName);
            }

            options = configuration.GetConfiguration<LiveTvOptions>("livetv");
            var provider = (options.ListingProviders ?? []).FirstOrDefault(p => (p.Path ?? string.Empty).Contains(StationTuner.PathPrefix, StringComparison.OrdinalIgnoreCase));
            if (provider is null || !string.Equals(provider.Path, xml, StringComparison.Ordinal) || provider.EnableAllTuners || !(provider.EnabledTuners ?? []).Contains(tuner.Id))
            {
                provider ??= new ListingsProviderInfo { Type = "xmltv" };
                provider.Path = xml;
                provider.EnableAllTuners = false;
                provider.EnabledTuners = [tuner.Id!];
                await listings.SaveListingProvider(provider, false, false).ConfigureAwait(false);
                changed = true;
            }

            if (Plugin.Instance is { } plugin && tuner.Id is { } tunerId && !(plugin.Configuration.ChannelTags ?? []).Any(r => r.TunerId == tunerId))
            {
                plugin.Configuration.ChannelTags = [.. plugin.Configuration.ChannelTags ?? [], new Configuration.ChannelTagRule { TunerId = tunerId, Tags = Group }];
                plugin.SaveConfiguration();
            }

            // The line-up (which stations, their names and numbers) or a schedule changed: refresh Jellyfin's guide
            var shape = string.Join('|', GuideChannels().Select(c => $"{c.Id}:{c.Number}:{c.Name}"));
            if (changed || replanned || shape != _guideShape)
            {
                _guideShape = shape;
                var copy = Path.Join(configuration.CommonApplicationPaths.CachePath, "xmltv", provider.Id + ".xml");
                if (File.Exists(copy))
                {
                    File.Delete(copy);
                }

                guide.RequestSoon();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Stingray: couldn't keep the stations tuner in Live TV");
        }
    }

    // Stations turned off: take the tuner and its guide out of Live TV (the stations and schedules are kept)
    private async Task RemoveTunerAsync()
    {
        try
        {
            var options = configuration.GetConfiguration<LiveTvOptions>("livetv");
            var tuners = (options.TunerHosts ?? []).Where(h => (h.Url ?? string.Empty).Contains(StationTuner.PathPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
            var providers = (options.ListingProviders ?? []).Where(p => (p.Path ?? string.Empty).Contains(StationTuner.PathPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
            if (tuners.Count == 0 && providers.Count == 0)
            {
                return;
            }

            options.TunerHosts = [.. (options.TunerHosts ?? []).Except(tuners)];
            options.ListingProviders = [.. (options.ListingProviders ?? []).Except(providers)];
            configuration.SaveConfiguration("livetv", options);
            logger.LogInformation("Stingray: stations are off; took their tuner out of Live TV");
            guide.RequestSoon();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Stingray: couldn't take the stations tuner out of Live TV");
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    // Cancels every recording (one-off or series) set on a station
    private async Task CancelStationRecordingsAsync()
    {
        try
        {
            var stations = Security.StationGateMiddleware.StationChannels(library, configuration);
            if (stations.Count == 0)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            foreach (var t in (await liveTv.GetTimers(new TimerQuery(), CancellationToken.None).ConfigureAwait(false)).Items)
            {
                if (stations.Contains(Security.StationGate.Normal(t.ChannelId.ToString("N"))))
                {
                    await liveTv.CancelTimer(t.Id).ConfigureAwait(false);
                    logger.LogInformation("Stingray: cancelled a recording of {Name} on a station (stations can't be recorded)", t.Name);
                }
            }

            foreach (var t in (await liveTv.GetSeriesTimers(new SeriesTimerQuery(), CancellationToken.None).ConfigureAwait(false)).Items)
            {
                if (stations.Contains(Security.StationGate.Normal(t.ChannelId.ToString("N"))))
                {
                    await liveTv.CancelSeriesTimer(t.Id).ConfigureAwait(false);
                    logger.LogInformation("Stingray: cancelled a series recording of {Name} on a station (stations can't be recorded)", t.Name);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Stingray: couldn't check recordings on stations");
        }
    }

    /// <summary>Whether a Live TV channel is one of the stations (by its guide id or its stream address).</summary>
    /// <param name="externalId">The channel's external id or stream address.</param>
    /// <returns>True when it is.</returns>
    public static bool IsStationChannel(string? externalId) =>
        !string.IsNullOrEmpty(externalId) && (externalId.Contains("stingray-station-", StringComparison.Ordinal) || externalId.Contains(StationTuner.PathPrefix, StringComparison.OrdinalIgnoreCase));

    private StationSchedule Schedule(string id)
    {
        if (!_schedules.TryGetValue(id, out var schedule))
        {
            schedule = Load<StationSchedule>(Path.Combine(_folder, id + ".schedule.json")) ?? new StationSchedule();
            _schedules[id] = schedule;
        }

        return schedule;
    }

    // Every film and episode that plays from a file on the server (not an on-demand link to a provider), read at most
    // every few hours
    private List<StationTitle> Titles(bool fresh)
    {
        if (!fresh && _titles is not null && DateTime.UtcNow - _titlesAt < TitlesFor)
        {
            return _titles;
        }

        var titles = new List<StationTitle>();
        var played = Played();
        var collections = Collections();
        foreach (var item in library.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Movie], IsVirtualItem = false, Recursive = true }))
        {
            if (Playable(item))
            {
                titles.Add(Title(item, null) with { Played = played.Contains(item.Id), Collections = collections.GetValueOrDefault(item.Id), People = People(item) });
            }
        }

        var series = library.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Series], Recursive = true })
            .OfType<Series>().GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var episode in library.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Episode], IsVirtualItem = false, IsMissing = false, Recursive = true }).OfType<Episode>())
        {
            if (Playable(episode))
            {
                titles.Add(Title(episode, series.GetValueOrDefault(episode.SeriesId)) with { Played = played.Contains(episode.Id) });
            }
        }

        _titles = titles;
        _titlesAt = DateTime.UtcNow;
        return titles;
    }

    // Everything anyone on the server has played (one query a person)
    private HashSet<Guid> Played()
    {
        var played = new HashSet<Guid>();
        foreach (var user in users.GetUsers())
        {
            try
            {
                played.UnionWith(library.GetItemIds(new InternalItemsQuery(user) { IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode], IsPlayed = true, Recursive = true }));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Stingray: stations couldn't read what {User} has played", user.Username);
            }
        }

        return played;
    }

    // Each film's collections ("James Bond Collection"), by film
    private Dictionary<Guid, List<string>> Collections()
    {
        var map = new Dictionary<Guid, List<string>>();
        foreach (var box in library.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.BoxSet], Recursive = true }).OfType<BoxSet>())
        {
            var name = box.Name?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            foreach (var child in box.GetLinkedChildren().Where(x => x is MediaBrowser.Controller.Entities.Movies.Movie))
            {
                if (!map.TryGetValue(child.Id, out var names))
                {
                    map[child.Id] = names = [];
                }

                names.Add(name);
            }
        }

        return map;
    }

    // A film's director(s) and its first three actors
    private List<string> People(BaseItem item)
    {
        try
        {
            var people = library.GetPeople(item);
            return [.. people.Where(p => p.Type == PersonKind.Director).Select(p => p.Name)
                .Concat(people.Where(p => p.Type == PersonKind.Actor).OrderBy(p => p.SortOrder ?? int.MaxValue).Take(3).Select(p => p.Name))
                .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [];
        }
    }

    private static bool Playable(BaseItem item) =>
        item.RunTimeTicks is > 0
        && !(item is Video { IsShortcut: true })
        && !string.IsNullOrEmpty(item.Path)
        && !item.Path.StartsWith("http", StringComparison.OrdinalIgnoreCase);

    // An episode takes its series' genres, ratings, networks and tags where it has none of its own
    private static StationTitle Title(BaseItem item, Series? series)
    {
        var episode = item as Episode;
        string[] Pick(string[]? own, string[]? parent) => own is { Length: > 0 } ? own : parent ?? [];
        return new StationTitle(
            item.Id,
            item.Name ?? string.Empty,
            episode is not null,
            episode?.SeriesId,
            episode?.SeriesName ?? series?.Name,
            episode?.ParentIndexNumber,
            episode?.IndexNumber,
            (int)Math.Round(TimeSpan.FromTicks(item.RunTimeTicks ?? 0).TotalMinutes),
            Pick(series?.Genres, item.Genres),
            series?.CommunityRating ?? item.CommunityRating,
            item.CriticRating ?? series?.CriticRating,
            string.IsNullOrEmpty(item.OfficialRating) ? series?.OfficialRating : item.OfficialRating,
            item.ProductionYear ?? series?.ProductionYear,
            Pick(series?.Studios, item.Studios),
            [.. item.Tags ?? [], .. series?.Tags ?? []],
            item.Overview,
            item.DateCreated,
            item.GetProviderId(MetadataProvider.Tmdb));
    }

    private static string Fingerprint(StationChannel c) => JsonSerializer.Serialize(new
    {
        c.Kind, c.Template, c.Genres, c.AnyGenre, c.Shows, c.Decades, c.MaxRating, c.Studios, c.Words, c.NewlyAddedDays, c.Season, c.UnplayedOnly, c.TopPercent, c.RotateBy
    });

    private T? Load<T>(string file)
        where T : class
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            logger.LogWarning("Stingray: stations couldn't read {File}: {Message}", file, ex.Message);
            return null;
        }
    }

    private static void Save<T>(string file, T value)
    {
        var part = file + ".part";
        File.WriteAllText(part, JsonSerializer.Serialize(value, Json));
        File.Move(part, file, true);
    }
}
