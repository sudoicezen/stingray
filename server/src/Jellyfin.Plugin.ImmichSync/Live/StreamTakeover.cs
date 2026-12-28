using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.ImmichSync.Multiview;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>A stream in use, as offered for a takeover.</summary>
/// <param name="Id">"pool:CHANNEL" (a Stingray channel) or "dsp:ID" (another app, through Dispatcharr).</param>
/// <param name="Channel">The channel's name.</param>
/// <param name="Who">Who is watching, e.g. "Guest Room (clint)".</param>
/// <param name="CanTakeOver">Whether this stream may be taken over.</param>
/// <param name="Reason">Why not, if not.</param>
/// <param name="Outside">Whether everyone watching it is outside the home network.</param>
public sealed record StreamInUse(string Id, string Channel, string Who, bool CanTakeOver, string? Reason, bool Outside = false);

/// <summary>
/// When every stream the TV service allows is in use, lets a viewer take one over (settings in the plugin page):
/// a Stingray channel (its TVs are told), or with Dispatcharr linked another app's stream. Administrators'
/// streams, recordings and Multiviews are never taken over.
/// </summary>
public sealed class StreamTakeover(
    ChannelPool pool,
    DispatcharrClient dispatcharr,
    MultiviewService multiview,
    ISessionManager sessions,
    IUserManager users,
    ILibraryManager libraryManager,
    MediaBrowser.Common.Net.INetworkManager network,
    ILogger<StreamTakeover> logger)
{
    private static Configuration.PluginConfiguration Config => Plugin.Instance!.Configuration;

    public static bool Enabled => Plugin.Instance?.Configuration.TakeoverEnabled != false;

    /// <summary>The streams in use, each marked whether it may be taken over.</summary>
    public async Task<IReadOnlyList<StreamInUse>> ListAsync(CancellationToken cancellationToken)
    {
        var list = new List<StreamInUse>();
        var poolIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var channel in pool.Channels)
        {
            if (DispatcharrClient.ChannelIdOf(channel.Url) is { } id)
            {
                poolIds.Add(id);
            }

            if (channel.IsIdle)
            {
                continue;
            }

            var viewers = channel.Holders.Values.Select(h => h.Who).OfType<Viewer>().Distinct().ToList();
            var who = viewers.Count > 0
                ? string.Join(", ", viewers.Select(v => $"{v.DeviceName} ({v.UserName})"))
                : "Stingray";
            string? reason = null;
            if (channel.IsRecording || channel.Holders.ContainsKey("rec"))
            {
                reason = "recording";
            }
            else if (channel.Holders.Keys.Any(k => k.StartsWith("mv:", StringComparison.Ordinal)))
            {
                reason = "in a Multiview";
            }
            else if (Config.TakeoverProtectAdmins && viewers.Any(v => v.IsAdmin))
            {
                reason = "an administrator is watching";
            }

            if (channel.Holders.Keys.Any(k => k.StartsWith("mv:", StringComparison.Ordinal)))
            {
                who += " (Multiview)";
            }

            var outside = viewers.Count > 0 && viewers.All(v => !v.IsHome);
            list.Add(new StreamInUse("pool:" + channel.ChannelId.ToString("N"), channel.Name, outside ? who + ", outside the home" : who, reason is null, reason, outside));
        }

        // Other apps' streams, as Dispatcharr sees them
        var status = await dispatcharr.GetStatusAsync(cancellationToken, fresh: true).ConfigureAwait(false);
        if (status is not null)
        {
            var watchers = await JellyfinViewersAsync(cancellationToken).ConfigureAwait(false);
            foreach (var id in status.LiveChannels.Where(c => !poolIds.Contains(c)))
            {
                var name = status.Names.TryGetValue(id, out var n) ? n : "A channel";
                watchers.TryGetValue(id, out var viewers);
                var who = viewers is { Count: > 0 }
                    ? string.Join(", ", viewers.Select(v => $"{v.DeviceName} ({v.UserName})")) + ", another app"
                    : "another app";
                string? reason = null;
                if (!Config.TakeoverOtherApps)
                {
                    reason = "another app's stream";
                }
                else if (viewers is not null && viewers.Any(v => v.IsAdmin))
                {
                    // Never an administrator's, whatever the settings
                    reason = "an administrator is watching";
                }

                var outside = viewers is { Count: > 0 } && viewers.All(v => !v.IsHome);
                list.Add(new StreamInUse("dsp:" + id, name, who, reason is null, reason, outside));
            }

            // On-demand films and episodes playing through Dispatcharr
            var vodViewers = OnDemandViewers();
            foreach (var vod in status.Vod)
            {
                var viewer = vodViewers.FirstOrDefault(v => string.Equals(v.Title, vod.Name, StringComparison.OrdinalIgnoreCase)
                    || vod.Name.EndsWith(v.Title, StringComparison.OrdinalIgnoreCase));
                var who = viewer.Who is { } w ? $"{w.DeviceName} ({w.UserName})" : "on demand";
                string? reason = null;
                if (viewer.Who is { IsAdmin: true })
                {
                    // Never an administrator's, as with other apps' streams
                    reason = "an administrator is watching";
                }
                else if (viewer.Who is null && !Config.TakeoverOtherApps)
                {
                    reason = "another app's stream";
                }

                list.Add(new StreamInUse("vod:" + vod.ClientId, vod.Name + " (on demand)", who, reason is null, reason, viewer.Who is { IsHome: false }));
            }
        }

        return list;
    }

    /// <summary>Takes a stream over, so a new channel can start. Checks again that it may.</summary>
    /// <returns>Null when done, or why not.</returns>
    public async Task<string?> TakeOverAsync(string target, Viewer requester, CancellationToken cancellationToken)
    {
        if (!Enabled)
        {
            return "Taking over streams is turned off on this server.";
        }

        var stream = (await ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(s => s.Id == target);
        if (stream is null)
        {
            // Already gone: there is room now
            return null;
        }

        if (!stream.CanTakeOver)
        {
            return $"{stream.Channel} can't be taken over: {stream.Reason}.";
        }

        var message = $"{stream.Channel} was taken over by {requester.DeviceName} ({requester.UserName}): all of your TV service's streams were in use.";
        if (target.StartsWith("pool:", StringComparison.Ordinal) && Guid.TryParseExact(target[5..], "N", out var channelId) && pool.Get(channelId) is { } channel)
        {
            pool.TakeOver(channel, message);
        }
        else if (target.StartsWith("vod:", StringComparison.Ordinal))
        {
            if (!await dispatcharr.StopVodAsync(target[4..], cancellationToken).ConfigureAwait(false))
            {
                return "Dispatcharr did not stop that film (the Jellyfin log has the details).";
            }
        }
        else if (target.StartsWith("dsp:", StringComparison.Ordinal))
        {
            if (!await dispatcharr.StopChannelAsync(target[4..], cancellationToken).ConfigureAwait(false))
            {
                return "Dispatcharr did not stop that stream (the Jellyfin log has the details).";
            }
        }

        logger.LogInformation("Stream takeover: {Message}", message);

        // Wait until the TV service has the stream back (Dispatcharr may keep it a few seconds)
        if (dispatcharr.IsConfigured)
        {
            for (var i = 0; i < 15; i++)
            {
                var free = await dispatcharr.FreeStreamsAsync(null, cancellationToken).ConfigureAwait(false);
                if (free is null or > 0)
                {
                    break;
                }

                await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
            }
        }

        return null;
    }

    public Viewer ViewerOf(Guid userId, string? userName, string? deviceName, string? remoteAddress = null)
    {
        var user = users.GetUserById(userId);
        return new Viewer(userName ?? user?.Username ?? "someone", deviceName ?? "a TV", user?.HasPermission(PermissionKind.IsAdministrator) == true, IsHome(remoteAddress));
    }

    /// <summary>Whether an address is on the home network (Jellyfin's LAN networks). Unknown counts as home.</summary>
    public bool IsHome(string? remoteAddress)
    {
        if (string.IsNullOrWhiteSpace(remoteAddress))
        {
            return true;
        }

        var text = remoteAddress.Trim();
        // "1.2.3.4:5678" or "[::1]:5678"
        if (!System.Net.IPAddress.TryParse(text, out var address) && !(System.Net.IPEndPoint.TryParse(text, out var endPoint) && (address = endPoint.Address) is not null))
        {
            return true;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return network.IsInLocalNetwork(address);
    }

    // Who in Jellyfin's own apps is watching which Dispatcharr channel
    // Who is watching on-demand films and episodes (.strm items) in Jellyfin now, with the title Dispatcharr shows
    private List<(string Title, Viewer? Who)> OnDemandViewers()
    {
        var result = new List<(string Title, Viewer? Who)>();
        foreach (var session in sessions.Sessions)
        {
            if (session.NowPlayingItem is not { } item || item.Type is Jellyfin.Data.Enums.BaseItemKind.TvChannel)
            {
                continue;
            }

            var path = libraryManager.GetItemById(item.Id)?.Path;
            if (path is null || !path.EndsWith(".strm", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var title = string.IsNullOrEmpty(item.SeriesName) ? item.Name ?? string.Empty : $"{item.SeriesName} - {item.Name}";
            result.Add((title, ViewerOf(session.UserId, session.UserName, session.DeviceName, session.RemoteEndPoint)));
        }

        return result;
    }

    private async Task<Dictionary<string, List<Viewer>>> JellyfinViewersAsync(CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, List<Viewer>>(StringComparer.OrdinalIgnoreCase);
        foreach (var session in sessions.Sessions)
        {
            if (session.NowPlayingItem is not { Type: Jellyfin.Data.Enums.BaseItemKind.TvChannel } item)
            {
                continue;
            }

            try
            {
                var url = await multiview.GetStreamUrlAsync(item.Id, cancellationToken).ConfigureAwait(false);
                if (DispatcharrClient.ChannelIdOf(url) is { } id)
                {
                    if (!result.TryGetValue(id, out var list))
                    {
                        result[id] = list = [];
                    }

                    list.Add(ViewerOf(session.UserId, session.UserName, session.DeviceName, session.RemoteEndPoint));
                }
            }
            catch (ArgumentException)
            {
            }
        }

        return result;
    }
}
