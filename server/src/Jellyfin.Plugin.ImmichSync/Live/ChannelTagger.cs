using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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

/// <summary>
/// Channel tags by tuner. Each Jellyfin tuner can be given tags in the settings (for example a tuner reading a
/// Dispatcharr line-up of Texas stations: "Texas locals"; an adult line-up: "Adult"). Its channels get those tags,
/// and keep them after guide refreshes. Jellyfin's parental control can then allow or block tags per account (in
/// every app), and in Stingray each person chooses which tags they see. "Adult" is hidden in Stingray until a
/// profile turns on Show Adult Channels.
/// </summary>
public sealed class ChannelTagger(
    ILibraryManager libraryManager,
    IConfigurationManager configurationManager,
    System.Net.Http.IHttpClientFactory httpClientFactory,
    ILogger<ChannelTagger> logger) : BackgroundService
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Gets what the last pass did, for the settings page.</summary>
    public string LastResult { get; private set; } = string.Empty;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Let Jellyfin finish starting (and its first guide work) before touching items
            await Task.Delay(TimeSpan.FromSeconds(90), stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await TagAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Stingray: couldn't tag channels");
                }

                await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>The tags each tuner's channels get: the settings' rules, plus the older Adult tuner list.</summary>
    public static Dictionary<string, List<string>> TunerTags(Configuration.PluginConfiguration config)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in config.ChannelTags ?? [])
        {
            if (!string.IsNullOrWhiteSpace(rule.TunerId))
            {
                map[rule.TunerId] = ChannelTagPlan.SplitTags(rule.Tags);
            }
        }

        foreach (var id in config.AdultTunerIds ?? [])
        {
            if (!map.TryGetValue(id, out var tags))
            {
                map[id] = tags = [];
            }

            if (!tags.Contains(ChannelTagPlan.Adult, StringComparer.OrdinalIgnoreCase))
            {
                tags.Add(ChannelTagPlan.Adult);
            }
        }

        return map;
    }

    /// <summary>
    /// Every M3U tuner's channels and their playlist group, read from the playlists themselves (Jellyfin doesn't keep
    /// the group). A playlist that can't be read is skipped this time, so its channels keep the tags they have.
    /// </summary>
    private async Task<Dictionary<string, string>?> PlaylistGroupsAsync(IEnumerable<TunerHostInfo> tuners, CancellationToken cancellationToken)
    {
        var groups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var any = false;
        foreach (var tuner in tuners.Where(t => string.Equals(t.Type, "m3u", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(t.Url)))
        {
            try
            {
                string text;
                if (tuner.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    using var client = httpClientFactory.CreateClient();
                    client.Timeout = TimeSpan.FromSeconds(30);
                    text = await client.GetStringAsync(new Uri(tuner.Url), cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    text = await System.IO.File.ReadAllTextAsync(tuner.Url, cancellationToken).ConfigureAwait(false);
                }

                foreach (var (id, group) in ChannelTagPlan.PlaylistGroups(text, ChannelTagPlan.ChannelIdPrefix(tuner.Type, tuner.Url)))
                {
                    groups[id] = group;
                }

                any = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Stingray: couldn't read tuner {Name}'s playlist for its groups: {Message}", tuner.FriendlyName ?? tuner.Id, ex.Message);
                return null;
            }
        }

        return any ? groups : null;
    }

    /// <summary>Tags the tuners' channels now (also run after saving the settings).</summary>
    public async Task TagAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var config = Plugin.Instance?.Configuration;
            if (config is null)
            {
                return;
            }

            var tunerTags = TunerTags(config);
            var tuners = configurationManager.GetConfiguration<LiveTvOptions>("livetv").TunerHosts ?? [];
            var prefixTags = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var tuner in tuners)
            {
                if (!string.IsNullOrEmpty(tuner.Id) && tunerTags.TryGetValue(tuner.Id, out var tags) && tags.Count > 0)
                {
                    prefixTags[ChannelTagPlan.ChannelIdPrefix(tuner.Type, tuner.Url)] = tags;
                }
            }

            Dictionary<string, string>? groupTags = null;
            if (config.TagByPlaylistGroup)
            {
                groupTags = await PlaylistGroupsAsync(tuners, cancellationToken).ConfigureAwait(false);
            }

            var items = libraryManager.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.LiveTvChannel] })
                .OfType<LiveTvChannel>()
                .ToDictionary(c => c.Id.ToString("N", CultureInfo.InvariantCulture), StringComparer.OrdinalIgnoreCase);
            // Older versions remembered only Adult tags, as channel ids
            var added = (config.ChannelTagsAdded ?? []).Concat((config.AdultTaggedIds ?? []).Select(id => ChannelTagPlan.Key(id, ChannelTagPlan.Adult)));
            var (changes, after) = ChannelTagPlan.Plan(
                items.Select(kv => new ChannelTagPlan.Channel(kv.Key, kv.Value.ExternalId ?? string.Empty, kv.Value.Tags ?? [])),
                prefixTags,
                added,
                groupTags);

            foreach (var (id, tags) in changes)
            {
                var channel = items[id];
                channel.Tags = tags;
                await channel.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);
            }

            var saved = after.OrderBy(k => k, StringComparer.Ordinal).ToArray();
            if (!saved.SequenceEqual(config.ChannelTagsAdded ?? []) || (config.AdultTaggedIds?.Length ?? 0) > 0)
            {
                config.ChannelTagsAdded = saved;
                config.AdultTaggedIds = [];
                Plugin.Instance!.SaveConfiguration();
            }

            var counts = after.GroupBy(k => k[(k.IndexOf(':', StringComparison.Ordinal) + 1)..], StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => string.Format(CultureInfo.InvariantCulture, "{0}: {1}", items.Values.SelectMany(c => c.Tags ?? []).FirstOrDefault(t => string.Equals(t, g.Key, StringComparison.OrdinalIgnoreCase)) ?? g.Key, g.Count()));
            LastResult = prefixTags.Count == 0 && groupTags is null
                ? "No tuner has tags yet."
                : string.Format(CultureInfo.InvariantCulture, "Channels tagged: {0}. {1} changed, {2:t} UTC.", string.Join(", ", counts), changes.Count, DateTime.UtcNow);
            if (changes.Count > 0)
            {
                logger.LogInformation("Stingray: channel tags changed on {Count} channels ({Result})", changes.Count, LastResult);
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
