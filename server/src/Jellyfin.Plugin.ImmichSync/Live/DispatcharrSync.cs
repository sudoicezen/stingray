using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// Plain helpers for keeping Jellyfin in step with Dispatcharr: what Dispatcharr's line-up looks like (to notice when
/// it changes, and say how), and which of this server's addresses Dispatcharr can call back on. No Jellyfin types, so
/// they can be tested on their own.
/// </summary>
public static class DispatcharrSync
{
    /// <summary>The name of the webhook Stingray Server keeps in Dispatcharr's Connect settings.</summary>
    public const string HookName = "Stingray Server: keep Jellyfin in step";

    /// <summary>The header carrying the webhook's secret.</summary>
    public const string HookHeader = "X-Stingray-Key";

    /// <summary>The Dispatcharr events the webhook is sent for.</summary>
    public static readonly string[] HookEvents = ["epg_refresh", "m3u_refresh"];

    /// <summary>One channel as far as Jellyfin's guide is concerned.</summary>
    public sealed record Entry(string Number, string Name, string Group, bool Hidden, string Guide, string Profiles, string Logo = "");

    /// <summary>Every channel by Dispatcharr id: its number, name, group, whether it's left out, its guide entry and line-ups.</summary>
    /// <param name="channels">Dispatcharr's channels.</param>
    /// <param name="profiles">Dispatcharr's channel profiles (each with its channels' ids).</param>
    /// <returns>The line-up.</returns>
    public static Dictionary<int, Entry> Lineup(IEnumerable<JsonElement> channels, IEnumerable<JsonElement> profiles)
    {
        var inProfiles = new Dictionary<int, List<int>>();
        foreach (var p in profiles)
        {
            if (!p.TryGetProperty("id", out var pid) || pid.ValueKind != JsonValueKind.Number
                || !p.TryGetProperty("channels", out var members) || members.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var m in members.EnumerateArray())
            {
                // Either channel ids, or objects with id (and enabled)
                int? id = m.ValueKind == JsonValueKind.Number ? m.GetInt32()
                    : m.ValueKind == JsonValueKind.Object && m.TryGetProperty("id", out var mid) && mid.ValueKind == JsonValueKind.Number
                        && !(m.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.False) ? mid.GetInt32() : null;
                if (id is { } cid)
                {
                    if (!inProfiles.TryGetValue(cid, out var list))
                    {
                        inProfiles[cid] = list = [];
                    }

                    list.Add(pid.GetInt32());
                }
            }
        }

        var lineup = new Dictionary<int, Entry>();
        foreach (var c in channels)
        {
            if (!c.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number)
            {
                continue;
            }

            var id = idEl.GetInt32();
            lineup[id] = new Entry(
                Text(c, "effective_channel_number", "channel_number"),
                Text(c, "effective_name", "name"),
                Text(c, "effective_channel_group_id", "channel_group_id"),
                c.TryGetProperty("hidden_from_output", out var h) && h.ValueKind == JsonValueKind.True,
                Text(c, "effective_epg_data_id", "epg_data_id"),
                inProfiles.TryGetValue(id, out var ps) ? string.Join(',', ps.Order()) : string.Empty,
                Text(c, "effective_logo_id", "logo_id"));
        }

        return lineup;
    }

    /// <summary>What changed between two looks at the line-up, in words ("3 renumbered, 1 added"); empty when nothing did.</summary>
    /// <param name="before">The earlier line-up.</param>
    /// <param name="after">The line-up now.</param>
    /// <returns>The changes.</returns>
    public static string Describe(IReadOnlyDictionary<int, Entry> before, IReadOnlyDictionary<int, Entry> after)
    {
        int added = 0, removed = 0, renumbered = 0, renamed = 0, regrouped = 0, shown = 0, guide = 0, lineups = 0, logos = 0;
        foreach (var (id, now) in after)
        {
            if (!before.TryGetValue(id, out var was))
            {
                added++;
                continue;
            }

            renumbered += was.Number != now.Number ? 1 : 0;
            renamed += was.Name != now.Name ? 1 : 0;
            regrouped += was.Group != now.Group ? 1 : 0;
            shown += was.Hidden != now.Hidden ? 1 : 0;
            guide += was.Guide != now.Guide ? 1 : 0;
            lineups += was.Profiles != now.Profiles ? 1 : 0;
            logos += was.Logo != now.Logo ? 1 : 0;
        }

        removed = before.Keys.Count(k => !after.ContainsKey(k));
        var parts = new List<string>();
        void Add(int n, string what)
        {
            if (n > 0)
            {
                parts.Add(n.ToString(CultureInfo.InvariantCulture) + " " + what);
            }
        }

        Add(added, "added");
        Add(removed, "removed");
        Add(renumbered, "renumbered");
        Add(renamed, "renamed");
        Add(regrouped, "moved to another group");
        Add(shown, "hidden or shown");
        Add(guide, "given another guide");
        Add(lineups, "moved between line-ups");
        Add(logos, "given another logo");
        return string.Join(", ", parts);
    }

    /// <summary>
    /// Which of this server's addresses another machine can reach it on: the one on the same network as that machine,
    /// else the first ordinary one. Null when there's none.
    /// </summary>
    /// <param name="target">The other machine's address.</param>
    /// <param name="locals">This server's IPv4 addresses with their network masks.</param>
    /// <returns>The address, or null.</returns>
    public static IPAddress? AddressFacing(IPAddress? target, IEnumerable<(IPAddress Address, IPAddress? Mask)> locals)
    {
        var usable = locals.Where(l => l.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(l.Address)).ToList();
        if (target is not null && target.AddressFamily == AddressFamily.InterNetwork)
        {
            var t = target.GetAddressBytes();
            foreach (var (address, mask) in usable)
            {
                if (mask is null)
                {
                    continue;
                }

                var a = address.GetAddressBytes();
                var m = mask.GetAddressBytes();
                if (Enumerable.Range(0, 4).All(i => (a[i] & m[i]) == (t[i] & m[i])))
                {
                    return address;
                }
            }
        }

        return usable.Select(l => l.Address).FirstOrDefault();
    }

    /// <summary>Whether the secret sent matches, compared in constant time.</summary>
    /// <param name="sent">The secret sent.</param>
    /// <param name="expected">The secret kept.</param>
    /// <returns>Whether they match (never for an empty secret).</returns>
    public static bool SecretMatches(string? sent, string? expected)
    {
        if (string.IsNullOrEmpty(sent) || string.IsNullOrEmpty(expected))
        {
            return false;
        }

        return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(sent), System.Text.Encoding.UTF8.GetBytes(expected));
    }

    private static string Text(JsonElement e, string first, string second)
    {
        if (!e.TryGetProperty(first, out var v) || v.ValueKind == JsonValueKind.Null)
        {
            if (!e.TryGetProperty(second, out v))
            {
                return string.Empty;
            }
        }

        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? string.Empty,
            JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
            _ => v.GetRawText(),
        };
    }
}
