using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.LiveTv;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>A local station and the channel carrying it, if any.</summary>
/// <param name="Station">The station.</param>
/// <param name="Miles">Miles from the ZIP code.</param>
/// <param name="Channel">The person's channel carrying it, or null.</param>
public sealed record LocalMatch(LocalStation Station, double Miles, LiveTvChannel? Channel);

/// <summary>
/// My Local Channels: matches the stations near a ZIP code (<see cref="LocalStations"/>) to the channels a person can
/// see, by call sign in the channel's name, and when the administrator allows it adds the missing ones to Dispatcharr:
/// one channel per station, every matching stream behind it (best first), in a Locals channel group and line-up
/// (channel profile) of their own, guide matched by Dispatcharr. The first time, it also adds that line-up to Jellyfin
/// as a tuner, copied from an existing Dispatcharr tuner, tagged Local; then the guide is refreshed.
/// </summary>
public sealed partial class LocalChannels(
    ILibraryManager library,
    DispatcharrClient dispatcharr,
    ITunerHostManager tunerHosts,
    IListingsManager listings,
    MediaBrowser.Common.Configuration.IConfigurationManager configuration,
    GuideRefresher guide,
    ILogger<LocalChannels> logger)
{
    private readonly SemaphoreSlim _adding = new(1, 1);
    private readonly ConcurrentDictionary<string, string> _status = new(StringComparer.Ordinal);

    private static Configuration.PluginConfiguration Config => Plugin.Instance?.Configuration ?? new Configuration.PluginConfiguration();

    /// <summary>Gets a value indicating whether missing stations can be added (allowed, and Dispatcharr is set up).</summary>
    public bool CanAdd => Config.LocalsAddToDispatcharr && dispatcharr.IsConfigured;

    /// <summary>What's happening with adding an area's stations, if anything ("Adding 9 stations...", "Added 7; 2 have no streams").</summary>
    /// <param name="zip">The ZIP code.</param>
    /// <returns>The status, or null.</returns>
    public string? Status(string zip) => _status.GetValueOrDefault(zip);

    /// <summary>The stations near a ZIP code with the channels carrying them (for this person, or everyone's when user is null).</summary>
    /// <param name="zip">Five digits.</param>
    /// <param name="user">The person, or null.</param>
    /// <returns>Matches, nearest and strongest first: every station in the line-up, and full power and Class A stations that aren't.</returns>
    public List<LocalMatch> Match(string zip, Jellyfin.Database.Implementations.Entities.User? user)
    {
        var near = LocalStations.Near(zip);
        if (near.Count == 0)
        {
            return [];
        }

        var wanted = near.Select(n => n.Station.Call).ToHashSet(StringComparer.Ordinal);
        var byCall = new Dictionary<string, LiveTvChannel>(StringComparer.Ordinal);
        var query = user is null ? new InternalItemsQuery() : new InternalItemsQuery(user);
        query.IncludeItemTypes = [BaseItemKind.LiveTvChannel];
        foreach (var channel in library.GetItemList(query).OfType<LiveTvChannel>().OrderBy(c => Number(c.Number)))
        {
            foreach (var call in LocalStations.CallSigns(channel.Name))
            {
                if (wanted.Contains(call))
                {
                    byCall.TryAdd(call, channel);
                }
            }
        }

        return near
            .Select(n => new LocalMatch(n.Station, n.Miles, byCall.GetValueOrDefault(n.Station.Call)))
            .Where(m => m.Channel is not null || m.Station.Kind != "low")
            .ToList();
    }

    /// <summary>The call signs of every station in the channel list (any tuner).</summary>
    /// <returns>Call signs.</returns>
    public HashSet<string> CallSignsInLineup() =>
        library.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.LiveTvChannel] })
            .SelectMany(c => LocalStations.CallSigns(c.Name))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>Adds an area's missing stations to Dispatcharr in the background; <see cref="Status"/> tells how it went.</summary>
    /// <param name="zip">The ZIP code.</param>
    /// <param name="missing">Stations not in the line-up.</param>
    /// <returns>Whether adding started.</returns>
    public bool StartAdding(string zip, IReadOnlyList<LocalStation> missing)
    {
        var regional = Config.LocalsRegionalNews ? RegionalNews.Near(zip) : [];
        if (!CanAdd || (missing.Count == 0 && regional.Count == 0) || _status.TryGetValue(zip, out var now) && now.StartsWith("Adding", StringComparison.Ordinal))
        {
            return false;
        }

        _status[zip] = $"Adding {missing.Count} station(s)...";
        _ = Task.Run(async () =>
        {
            try
            {
                var (added, without) = missing.Count > 0 ? await AddAsync(missing, CancellationToken.None).ConfigureAwait(false) : (0, new List<string>());
                if (regional.Count > 0)
                {
                    added += await AddRegionalAsync(regional, CancellationToken.None).ConfigureAwait(false);
                }

                _status[zip] = added == 0
                    ? (without.Count > 0 ? $"Your TV service has no streams for {string.Join(", ", without)}." : "Nothing to add.")
                    : $"Added {added} station(s); they'll appear in a few minutes."
                      + (without.Count > 0 ? $" No streams for {string.Join(", ", without)}." : string.Empty);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Stingray: couldn't add local stations for {Zip}", zip);
                _status[zip] = "Couldn't add them: " + ex.Message;
            }
        });
        return true;
    }

    // The Locals line-up in Dispatcharr (its group and channel profile), made the first time
    private async Task<(string Lineup, int GroupId, int ProfileId, Dictionary<int, string> GroupNames)> LineupAsync(CancellationToken ct)
    {
        var lineup = string.IsNullOrWhiteSpace(Config.LocalsLineup) ? "Locals" : Config.LocalsLineup.Trim();
        var groups = await dispatcharr.GetAllAsync("/api/channels/groups/", ct).ConfigureAwait(false);
        var groupNames = groups.Where(g => g.TryGetProperty("id", out _)).ToDictionary(g => g.GetProperty("id").GetInt32(), g => Str(g, "name"));
        var groupId = groupNames.FirstOrDefault(g => string.Equals(g.Value, lineup, StringComparison.OrdinalIgnoreCase)).Key;
        if (groupId == 0)
        {
            using var made = await dispatcharr.SendJsonAsync(HttpMethod.Post, "/api/channels/groups/", new { name = lineup }, ct).ConfigureAwait(false);
            groupId = made.RootElement.GetProperty("id").GetInt32();
        }

        var profiles = await dispatcharr.GetAllAsync("/api/channels/profiles/", ct).ConfigureAwait(false);
        var profileId = profiles.Where(p => string.Equals(Str(p, "name"), lineup, StringComparison.OrdinalIgnoreCase)).Select(p => p.GetProperty("id").GetInt32()).FirstOrDefault();
        if (profileId == 0)
        {
            using var made = await dispatcharr.SendJsonAsync(HttpMethod.Post, "/api/channels/profiles/", new { name = lineup, start_empty = true }, ct).ConfigureAwait(false);
            profileId = made.RootElement.GetProperty("id").GetInt32();
        }

        return (lineup, groupId, profileId, groupNames);
    }

    /// <summary>Adds regional news channels (see <see cref="RegionalNews"/>) to the Locals line-up, those the TV service carries.</summary>
    /// <param name="wanted">The channels.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>How many were made.</returns>
    public async Task<int> AddRegionalAsync(IReadOnlyList<RegionalNewsChannel> wanted, CancellationToken ct)
    {
        await _adding.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var (lineup, groupId, profileId, groupNames) = await LineupAsync(ct).ConfigureAwait(false);
            var channels = await dispatcharr.GetAllAsync("/api/channels/channels/", ct).ConfigureAwait(false);
            var used = new HashSet<int>();
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in channels)
            {
                if (c.TryGetProperty("channel_number", out var n) && n.ValueKind == JsonValueKind.Number)
                {
                    used.Add((int)Math.Floor(n.GetDouble()));
                }

                if (c.TryGetProperty("channel_group_id", out var g) && g.ValueKind == JsonValueKind.Number && g.GetInt32() == groupId)
                {
                    have.Add(Str(c, "name").Trim());
                }
            }

            var next = Math.Max(1, Config.LocalsStartNumber);
            var made = 0;
            var searched = new Dictionary<string, List<(int Id, string Name, string Group)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var news in wanted.Where(w => !have.Contains(w.Name)))
            {
                if (!searched.TryGetValue(news.Search, out var found))
                {
                    found = (await dispatcharr.GetAllAsync("/api/channels/streams/?name=" + Uri.EscapeDataString(news.Search), ct).ConfigureAwait(false))
                        .Select(x => (Id: x.TryGetProperty("id", out var id) ? id.GetInt32() : 0, Name: Str(x, "name"),
                            Group: x.TryGetProperty("channel_group", out var gg) && gg.ValueKind == JsonValueKind.Number ? groupNames.GetValueOrDefault(gg.GetInt32(), string.Empty) : string.Empty))
                        .ToList();
                    searched[news.Search] = found;
                }

                var streams = found
                    .Where(x => x.Id > 0 && RegionalNews.Matches(news, x.Name) && !NotLocal().IsMatch(x.Group))
                    .OrderByDescending(x => x.Name.Contains("HD", StringComparison.Ordinal))
                    .ThenBy(x => x.Name.Length)
                    .Select(x => x.Id)
                    .Distinct()
                    .Take(6)
                    .ToList();
                if (streams.Count == 0)
                {
                    continue;
                }

                while (used.Contains(next))
                {
                    next++;
                }

                used.Add(next);
                using var reply = await dispatcharr.SendJsonAsync(
                    HttpMethod.Post,
                    "/api/channels/channels/",
                    new { name = news.Name, channel_number = next, channel_group_id = groupId, streams, channel_profile_ids = new[] { profileId } },
                    ct).ConfigureAwait(false);
                made++;
                logger.LogInformation("Stingray: added regional news {Name} as channel {Number} with {Count} stream(s)", news.Name, next, streams.Count);
            }

            if (made > 0)
            {
                await AssignGuidesAsync(groupId, ct).ConfigureAwait(false);
                await EnsureTunerAsync(lineup).ConfigureAwait(false);
                guide.RequestSoon();
            }

            return made;
        }
        finally
        {
            _adding.Release();
        }
    }

    /// <summary>Adds stations to Dispatcharr, makes sure Jellyfin has the Locals tuner, and refreshes the guide.</summary>
    /// <param name="stations">The stations.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>How many channels were made, and the stations with no streams.</returns>
    public async Task<(int Added, List<string> WithoutStreams)> AddAsync(IReadOnlyList<LocalStation> stations, CancellationToken ct)
    {
        await _adding.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var (lineup, groupId, profileId, groupNames) = await LineupAsync(ct).ConfigureAwait(false);

            // Every channel: numbers in use, and stations already in the Locals group (not made twice)
            var channels = await dispatcharr.GetAllAsync("/api/channels/channels/", ct).ConfigureAwait(false);
            var used = new HashSet<int>();
            var have = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in channels)
            {
                if (c.TryGetProperty("channel_number", out var n) && n.ValueKind == JsonValueKind.Number)
                {
                    used.Add((int)Math.Floor(n.GetDouble()));
                }

                if (c.TryGetProperty("channel_group_id", out var g) && g.ValueKind == JsonValueKind.Number && g.GetInt32() == groupId)
                {
                    foreach (var call in LocalStations.CallSigns(Str(c, "name")))
                    {
                        have.Add(call);
                    }
                }
            }

            var next = Math.Max(1, Config.LocalsStartNumber);
            var created = new List<int>();
            var without = new List<string>();
            foreach (var station in stations.Where(s => !have.Contains(s.Call)))
            {
                var streams = await StreamsForAsync(station, groupNames, ct).ConfigureAwait(false);
                if (streams.Count == 0)
                {
                    without.Add(station.Call);
                    continue;
                }

                while (used.Contains(next))
                {
                    next++;
                }

                used.Add(next);
                using var made = await dispatcharr.SendJsonAsync(
                    HttpMethod.Post,
                    "/api/channels/channels/",
                    new { name = LocalStations.ChannelName(station), channel_number = next, channel_group_id = groupId, streams, channel_profile_ids = new[] { profileId } },
                    ct).ConfigureAwait(false);
                created.Add(made.RootElement.GetProperty("id").GetInt32());
                logger.LogInformation("Stingray: added local station {Call} as channel {Number} with {Count} stream(s)", station.Call, next, streams.Count);
            }

            var guides = await AssignGuidesAsync(groupId, ct).ConfigureAwait(false);
            if (created.Count > 0)
            {
                await EnsureTunerAsync(lineup).ConfigureAwait(false);
            }

            if (created.Count > 0 || guides > 0)
            {
                guide.RequestSoon();
            }

            return (created.Count, without);
        }
        finally
        {
            _adding.Release();
        }
    }

    /// <summary>Gives the local stations' channels their guide by exact call sign, correcting fuzzy guesses.</summary>
    /// <param name="ct">Cancellation.</param>
    /// <returns>How many channels changed.</returns>
    public async Task<int> AssignGuidesAsync(CancellationToken ct)
    {
        await _adding.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var lineup = string.IsNullOrWhiteSpace(Config.LocalsLineup) ? "Locals" : Config.LocalsLineup.Trim();
            var groups = await dispatcharr.GetAllAsync("/api/channels/groups/", ct).ConfigureAwait(false);
            var groupId = groups.Where(g => string.Equals(Str(g, "name"), lineup, StringComparison.OrdinalIgnoreCase)).Select(g => g.GetProperty("id").GetInt32()).FirstOrDefault();
            if (groupId == 0)
            {
                return 0;
            }

            var changed = await AssignGuidesAsync(groupId, ct).ConfigureAwait(false);
            if (changed > 0)
            {
                guide.RequestSoon();
            }

            return changed;
        }
        finally
        {
            _adding.Release();
        }
    }

    // Each Locals channel's guide: the entry named exactly for its call sign in an active guide source (KNVA, then
    // KNVA-DT, -TV, -CA, -LD, -CD; never a sub-channel like -DT2). Dispatcharr's fuzzy matching is only asked for
    // channels with no such entry, since it picks network feeds ("Univision Network HD") or other time zones.
    private async Task<int> AssignGuidesAsync(int groupId, CancellationToken ct)
    {
        var sources = await dispatcharr.GetAllAsync("/api/epg/sources/", ct).ConfigureAwait(false);
        var active = sources
            .Where(s => s.TryGetProperty("is_active", out var a) && a.ValueKind == JsonValueKind.True && Str(s, "source_type") != "dummy")
            .Select(s => s.GetProperty("id").GetInt32())
            .ToHashSet();
        var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // One list of every guide entry (Dispatcharr ignores a source filter here), kept for the active sources
        using (var all = await dispatcharr.SendJsonAsync(HttpMethod.Get, "/api/epg/epgdata/", null, ct, TimeSpan.FromMinutes(2)).ConfigureAwait(false))
        {
            var list = all.RootElement.ValueKind == JsonValueKind.Array ? all.RootElement
                : all.RootElement.TryGetProperty("results", out var r) ? r : default;
            if (list.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in list.EnumerateArray())
                {
                    if (e.TryGetProperty("epg_source", out var src) && src.ValueKind == JsonValueKind.Number && active.Contains(src.GetInt32())
                        && e.TryGetProperty("id", out var id) && Str(e, "name").Trim() is { Length: > 0 } name)
                    {
                        byName.TryAdd(name, id.GetInt32());
                    }
                }
            }
        }

        var channels = await dispatcharr.GetAllAsync("/api/channels/channels/", ct).ConfigureAwait(false);
        var changed = 0;
        var unmatched = new List<int>();
        foreach (var c in channels)
        {
            if (!c.TryGetProperty("channel_group_id", out var g) || g.ValueKind != JsonValueKind.Number || g.GetInt32() != groupId)
            {
                continue;
            }

            var channelId = c.GetProperty("id").GetInt32();
            var call = LocalStations.CallSigns(Str(c, "name")).FirstOrDefault();
            var current = c.TryGetProperty("epg_data_id", out var cur) && cur.ValueKind == JsonValueKind.Number ? cur.GetInt32() : 0;
            var news = call is null ? RegionalNews.Find(Str(c, "name")) : null;
            int best;
            if (call is not null)
            {
                // A listing already named for the station (KRIV or KRIV-DT, from any guide) stays: someone may have chosen it
                if (current != 0 && GuideIdsFor(call, byName).Contains(current))
                {
                    continue;
                }

                best = GuideFor(call, byName);
            }
            else if (news is not null)
            {
                // Regional news: an entry with the channel's own name pattern ("Spectrum News 1 Austin"); never fuzzy
                var ids = new[] { news.Name }.Concat(news.Guides).Select(n => byName.GetValueOrDefault(n))
                    .Concat(byName.Where(e => RegionalNews.Matches(news, e.Key)).Select(e => e.Value))
                    .Where(id => id > 0).Distinct().ToList();
                if (current != 0 && ids.Contains(current))
                {
                    continue;
                }

                best = ids.FirstOrDefault();
                if (best == 0 && current != 0)
                {
                    // A wrong guess (another city's) is worse than none
                    using var _ = await dispatcharr.SendJsonAsync(HttpMethod.Patch, $"/api/channels/channels/{channelId}/", new { epg_data_id = (int?)null }, ct).ConfigureAwait(false);
                    logger.LogInformation("Stingray: regional news {Name} had another area's guide; cleared", news.Name);
                    changed++;
                    continue;
                }
            }
            else
            {
                best = 0;
            }

            if (best == 0)
            {
                if (current == 0 && news is null)
                {
                    unmatched.Add(channelId);
                }

                continue;
            }

            if (best != current)
            {
                // Dispatcharr's set-epg (not a plain edit) also reads the channel's programmes from the source at once
                using var _ = await dispatcharr.SendJsonAsync(HttpMethod.Post, $"/api/channels/channels/{channelId}/set-epg/", new { epg_data_id = best }, ct).ConfigureAwait(false);
                logger.LogInformation("Stingray: local channel {Name} now takes its guide from the entry named for it", call ?? Str(c, "name"));
                changed++;
            }
        }

        if (unmatched.Count > 0)
        {
            try
            {
                using var _ = await dispatcharr.SendJsonAsync(HttpMethod.Post, "/api/channels/channels/match-epg/", new { channel_ids = unmatched }, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogInformation(ex, "Stingray: Dispatcharr's guide matching didn't start for local stations without a guide");
            }
        }

        return changed;
    }

    /// <summary>The guide entry for a call sign: named exactly for it, or for its main digital or Class A signal.</summary>
    /// <param name="call">The call sign.</param>
    /// <param name="byName">Guide entries by name.</param>
    /// <returns>The entry's id, or 0.</returns>
    public static int GuideFor(string call, IReadOnlyDictionary<string, int> byName) => GuideIdsFor(call, byName).FirstOrDefault();

    /// <summary>Every guide entry named for a station, best first (see <see cref="GuideFor"/>).</summary>
    /// <param name="call">The call sign.</param>
    /// <param name="byName">Guide entries by name.</param>
    /// <returns>Entry ids.</returns>
    public static List<int> GuideIdsFor(string call, IReadOnlyDictionary<string, int> byName) =>
        new[] { string.Empty, "-DT", "-TV", "-CA", "-LD", "-CD", "-DT1" }
            .Select(suffix => byName.TryGetValue(call + suffix, out var id) ? id : 0)
            .Where(id => id > 0)
            .ToList();

    // The station's streams, best first: its call sign on its own in the name, not in adult, on-demand or event
    // groups; ones naming its network first, then HD, then shorter names. At most 6.
    private async Task<List<int>> StreamsForAsync(LocalStation station, Dictionary<int, string> groupNames, CancellationToken ct)
    {
        var found = await dispatcharr.GetAllAsync("/api/channels/streams/?name=" + Uri.EscapeDataString(station.Call), ct).ConfigureAwait(false);
        var network = LocalStations.Network(station);
        return found
            .Select(s => (Id: s.TryGetProperty("id", out var id) ? id.GetInt32() : 0, Name: Str(s, "name"), Group: s.TryGetProperty("channel_group", out var g) && g.ValueKind == JsonValueKind.Number ? groupNames.GetValueOrDefault(g.GetInt32(), string.Empty) : string.Empty))
            .Where(s => s.Id > 0 && LocalStations.Mentions(station.Call, s.Name) && !NotLocal().IsMatch(s.Group) && !NotLocal().IsMatch(s.Name))
            .OrderByDescending(s => network.Length > 0 && s.Name.Contains(network, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(s => s.Name.Contains("HD", StringComparison.Ordinal) || s.Name.Contains("FHD", StringComparison.Ordinal))
            .ThenBy(s => s.Name.Length)
            .Select(s => s.Id)
            .Distinct()
            .Take(6)
            .ToList();
    }

    // Jellyfin gets the Locals line-up as a tuner the first time: a copy of an existing Dispatcharr tuner pointed at
    // the line-up, ticked in guide sources that don't take every tuner, and tagged Local
    private async Task EnsureTunerAsync(string lineup)
    {
        var options = configuration.GetConfiguration<LiveTvOptions>("livetv");
        var hosts = options.TunerHosts ?? [];
        var path = "/output/m3u/" + Uri.EscapeDataString(lineup);
        if (hosts.Any(h => (h.Url ?? string.Empty).Contains(path, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var template = hosts.FirstOrDefault(h => (h.Url ?? string.Empty).Contains("/output/m3u", StringComparison.OrdinalIgnoreCase));
        if (template is null)
        {
            logger.LogWarning("Stingray: added local stations to Dispatcharr's {Lineup} line-up, but Jellyfin has no Dispatcharr tuner to copy; add a tuner for .../output/m3u/{Lineup}", lineup, lineup);
            return;
        }

        var copy = JsonSerializer.Deserialize<TunerHostInfo>(JsonSerializer.Serialize(template))!;
        copy.Id = null;
        copy.FriendlyName = lineup;
        copy.Url = LineupUrl(template.Url!, lineup);
        var saved = await tunerHosts.SaveTunerHost(copy).ConfigureAwait(false);
        logger.LogInformation("Stingray: added Jellyfin tuner {Name} for local stations", lineup);

        foreach (var provider in configuration.GetConfiguration<LiveTvOptions>("livetv").ListingProviders ?? [])
        {
            var id = saved.Id;
            if (!provider.EnableAllTuners && id is not null && !(provider.EnabledTuners ?? []).Contains(id))
            {
                provider.EnabledTuners = [.. provider.EnabledTuners ?? [], id];
                await listings.SaveListingProvider(provider, false, false).ConfigureAwait(false);
            }
        }

        if (Plugin.Instance is { } plugin && saved.Id is { } tunerId)
        {
            plugin.Configuration.ChannelTags = [.. plugin.Configuration.ChannelTags ?? [], new Configuration.ChannelTagRule { TunerId = tunerId, Tags = "Local" }];
            plugin.SaveConfiguration();
        }
    }

    /// <summary>An existing Dispatcharr tuner address pointed at another line-up, keeping its options.</summary>
    /// <param name="url">.../output/m3u/News?cachedlogos=false.</param>
    /// <param name="lineup">The line-up.</param>
    /// <returns>.../output/m3u/Locals?cachedlogos=false.</returns>
    public static string LineupUrl(string url, string lineup)
    {
        var at = url.IndexOf("/output/m3u", StringComparison.OrdinalIgnoreCase);
        var query = url.IndexOf('?', StringComparison.Ordinal);
        return url[..at] + "/output/m3u/" + Uri.EscapeDataString(lineup) + (query > at ? url[query..] : string.Empty);
    }


    private static double Number(string? number) => double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : double.MaxValue;

    private static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    [GeneratedRegex(@"xxx|adult|porn|onlyfans|\bvod\b|\bppv\b|24/7|movies?\b|series\b|radio", RegexOptions.IgnoreCase)]
    private static partial Regex NotLocal();
}
