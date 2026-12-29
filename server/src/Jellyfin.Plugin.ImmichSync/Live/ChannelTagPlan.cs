using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// Which tags each channel should carry, from the tags given to its tuner. Plain data in, plain data out, so it can
/// be tested without Jellyfin. A tag is only ever removed if Stingray Server added it ("added" remembers those as
/// "channelId:tag"); tags an administrator gave a channel by hand are never touched.
/// </summary>
public static class ChannelTagPlan
{
    /// <summary>The tag Jellyfin's parental control blocks and Stingray hides by default.</summary>
    public const string Adult = "Adult";

    /// <summary>A channel as the plan sees it.</summary>
    public sealed record Channel(string Id, string ExternalId, IReadOnlyList<string> Tags);

    /// <summary>
    /// The start of the channel ids Jellyfin gives a tuner's channels: its type, an underscore, and a hash of its
    /// address (Jellyfin's M3U tuner: "m3u_" + MD5 of the URL as a Guid in "N" form, as BaseExtensions.GetMD5 does).
    /// </summary>
    public static string ChannelIdPrefix(string? type, string? url)
    {
        var hash = new Guid(MD5.HashData(Encoding.Unicode.GetBytes(url ?? string.Empty)));
        return (type ?? string.Empty) + "_" + hash.ToString("N", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The channels in an M3U playlist and their group ("group-title"), keyed by the id Jellyfin gives each channel:
    /// the tuner's prefix and the MD5 of the stream's address (Jellyfin's M3uParser). Entries without a group are left
    /// out.
    /// </summary>
    public static Dictionary<string, string> PlaylistGroups(string playlist, string prefix)
    {
        var groups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? group = null;
        var inEntry = false;
        foreach (var raw in playlist.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
            {
                inEntry = true;
                var m = GroupTitle.Match(line);
                group = m.Success ? m.Groups[1].Value.Trim() : null;
                continue;
            }

            if (line.StartsWith('#'))
            {
                continue;
            }

            if (inEntry && !string.IsNullOrEmpty(group))
            {
                var hash = new Guid(MD5.HashData(Encoding.Unicode.GetBytes(line)));
                groups[prefix + hash.ToString("N", CultureInfo.InvariantCulture)] = group;
            }

            inEntry = false;
            group = null;
        }

        return groups;
    }

    private static readonly System.Text.RegularExpressions.Regex GroupTitle =
        new("group-title=\"([^\"]*)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>"Texas locals, News ,news" becomes ["Texas locals", "News"]: trimmed, no blanks, no repeats.</summary>
    public static List<string> SplitTags(string? text)
    {
        var tags = new List<string>();
        foreach (var part in (text ?? string.Empty).Split(',', ';'))
        {
            var tag = part.Trim();
            if (tag.Length > 0 && tag.Length <= 60 && !tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                tags.Add(tag);
            }
        }

        return tags;
    }

    /// <summary>
    /// The new tag list for every channel that changes, and the new "added" set.
    /// </summary>
    /// <param name="channels">Every live TV channel.</param>
    /// <param name="prefixTags">Channel id prefix (one per tuner) to the tags its channels get.</param>
    /// <param name="added">"channelId:tag" for tags Stingray Server added earlier.</param>
    /// <param name="groupTags">Optional: a channel's playlist group by its external id, given as a tag too. Never for
    /// an adult channel, so an adult group's name doesn't show up among the tags people see.</param>
    public static (Dictionary<string, string[]> Changes, HashSet<string> Added) Plan(
        IEnumerable<Channel> channels,
        IReadOnlyDictionary<string, List<string>> prefixTags,
        IEnumerable<string> added,
        IReadOnlyDictionary<string, string>? groupTags = null)
    {
        var before = new HashSet<string>(added, StringComparer.OrdinalIgnoreCase);
        var after = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var changes = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var channel in channels)
        {
            var wanted = new List<string>();
            foreach (var (prefix, tags) in prefixTags)
            {
                if (channel.ExternalId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    wanted.AddRange(tags.Where(t => !wanted.Contains(t, StringComparer.OrdinalIgnoreCase)));
                }
            }

            if (groupTags is not null
                && groupTags.TryGetValue(channel.ExternalId, out var group)
                && group.Length <= 60
                && !wanted.Contains(Adult, StringComparer.OrdinalIgnoreCase)
                && !channel.Tags.Contains(Adult, StringComparer.OrdinalIgnoreCase)
                && !wanted.Contains(group, StringComparer.OrdinalIgnoreCase))
            {
                wanted.Add(group);
            }

            var result = channel.Tags.ToList();
            foreach (var tag in channel.Tags)
            {
                // Ours, and no longer wanted: off it comes
                if (before.Contains(Key(channel.Id, tag)) && !wanted.Contains(tag, StringComparer.OrdinalIgnoreCase))
                {
                    result.RemoveAll(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
                }
            }

            foreach (var tag in wanted)
            {
                var had = channel.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase);
                if (!had)
                {
                    result.Add(tag);
                }

                // Remember it as ours if we added it now, or added it before (a tag that was there by hand stays the admin's)
                if (!had || before.Contains(Key(channel.Id, tag)))
                {
                    after.Add(Key(channel.Id, tag));
                }
            }

            if (!result.SequenceEqual(channel.Tags))
            {
                changes[channel.Id] = result.ToArray();
            }
        }

        return (changes, after);
    }

    /// <summary>"channelId:tag", lower case, as kept in ChannelTagsAdded.</summary>
    public static string Key(string channelId, string tag) => (channelId + ":" + tag).ToLowerInvariant();
}
