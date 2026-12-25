using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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
/// Adult channels. Every channel from the tuners chosen in the settings (for example an M3U tuner reading an adult
/// line-up) gets the tag "Adult", and keeps it after guide refreshes. Jellyfin's own parental control then hides
/// them from any account that blocks the tag (Dashboard &gt; Users &gt; Parental Control), in every app; Stingray also
/// hides them on every profile until "Show Adult Channels" is turned on. A tag this service added is taken off
/// again when its tuner is no longer chosen; tags an administrator added by hand are left alone.
/// </summary>
public sealed class AdultChannelTagger(
    ILibraryManager libraryManager,
    IConfigurationManager configurationManager,
    ILogger<AdultChannelTagger> logger) : BackgroundService
{
    /// <summary>The tag Jellyfin's parental control blocks and Stingray hides.</summary>
    public const string Tag = "Adult";

    /// <summary>Gets what the last pass did, for the settings page.</summary>
    public string LastResult { get; private set; } = string.Empty;

    /// <summary>
    /// The start of the channel ids Jellyfin gives a tuner's channels: its type, an underscore, and a hash of its
    /// address (Jellyfin's M3U tuner: "m3u_" + MD5 of the URL, as a Guid in "N" form, as BaseExtensions.GetMD5 does).
    /// </summary>
    public static string ChannelIdPrefix(string? type, string? url)
    {
        var hash = new Guid(MD5.HashData(Encoding.Unicode.GetBytes(url ?? string.Empty)));
        return (type ?? string.Empty) + "_" + hash.ToString("N", CultureInfo.InvariantCulture);
    }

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
                    logger.LogWarning(ex, "Stingray: couldn't tag adult channels");
                }

                await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Tags the chosen tuners' channels now (also run after saving the settings).</summary>
    public async Task TagAsync(CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration;
        if (config is null)
        {
            return;
        }

        var chosen = new HashSet<string>(config.AdultTunerIds ?? [], StringComparer.OrdinalIgnoreCase);
        var tuners = configurationManager.GetConfiguration<LiveTvOptions>("livetv").TunerHosts ?? [];
        var prefixes = tuners.Where(t => !string.IsNullOrEmpty(t.Id) && chosen.Contains(t.Id)).Select(t => ChannelIdPrefix(t.Type, t.Url)).ToList();
        var ours = new HashSet<string>(config.AdultTaggedIds ?? [], StringComparer.OrdinalIgnoreCase);

        var channels = libraryManager.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.LiveTvChannel] })
            .OfType<LiveTvChannel>()
            .ToList();
        int added = 0, removed = 0, adult = 0;
        foreach (var channel in channels)
        {
            var id = channel.Id.ToString("N", CultureInfo.InvariantCulture);
            var external = channel.ExternalId ?? string.Empty;
            var isAdult = prefixes.Any(p => external.StartsWith(p, StringComparison.OrdinalIgnoreCase));
            var hasTag = channel.Tags.Contains(Tag, StringComparer.OrdinalIgnoreCase);
            if (isAdult)
            {
                adult++;
                if (!hasTag)
                {
                    channel.Tags = [.. channel.Tags, Tag];
                    await channel.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);
                    added++;
                }

                ours.Add(id);
            }
            else if (ours.Contains(id))
            {
                // Its tuner is no longer chosen: take off the tag this service added
                if (hasTag)
                {
                    channel.Tags = channel.Tags.Where(t => !string.Equals(t, Tag, StringComparison.OrdinalIgnoreCase)).ToArray();
                    await channel.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);
                    removed++;
                }

                ours.Remove(id);
            }
        }

        // Forget channels that no longer exist
        var existing = new HashSet<string>(channels.Select(c => c.Id.ToString("N", CultureInfo.InvariantCulture)), StringComparer.OrdinalIgnoreCase);
        ours.IntersectWith(existing);
        if (!ours.SetEquals(config.AdultTaggedIds ?? []))
        {
            config.AdultTaggedIds = ours.ToArray();
            Plugin.Instance!.SaveConfiguration();
        }

        LastResult = prefixes.Count == 0
            ? "No adult tuner chosen."
            : string.Format(CultureInfo.InvariantCulture, "{0} adult channels tagged ({1} newly, {2} untagged), {3:t} UTC.", adult, added, removed, DateTime.UtcNow);
        if (added > 0 || removed > 0)
        {
            logger.LogInformation("Stingray: adult channels: {Adult} tagged, {Added} added, {Removed} removed", adult, added, removed);
        }
    }
}
