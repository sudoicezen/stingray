using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// My Teams: "Add my teams' home stations". For each team of everyone who turned it on, the main network stations
/// (CBS, FOX, NBC, ABC) of the team's home area, and every station there whose guide shows one of the team's games in
/// the next days, are added to the Locals line-up (as My Local Channels does). Networks come from the FCC list, or
/// from the TV service's stream names where the list has none. Runs every 12 hours, and soon after someone changes it.
/// </summary>
public sealed class TeamStations(
    ReminderService reminders,
    LocalChannels locals,
    DispatcharrClient dispatcharr,
    IHttpClientFactory httpClientFactory,
    ILogger<TeamStations> logger) : BackgroundService
{
    private static readonly string[] Networks = ["CBS", "FOX", "NBC", "ABC"];
    private readonly ConcurrentDictionary<string, string> _networkFromStreams = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _wake = new(0, 1);

    /// <summary>Gets what the last run did, for the plugin page and the log.</summary>
    public string LastResult { get; private set; } = string.Empty;

    /// <summary>The home ZIP code of a built-in US team (its city), or null (Canadian teams, typed teams).</summary>
    /// <param name="team">The team's full name.</param>
    /// <returns>The ZIP code, or null.</returns>
    public static string? HomeZip(string team)
    {
        var name = team.Trim();
        if (Overrides.TryGetValue(name, out var zip))
        {
            return zip;
        }

        return Cities.Where(c => name.StartsWith(c.Key + " ", StringComparison.OrdinalIgnoreCase)).OrderByDescending(c => c.Key.Length).Select(c => c.Value).FirstOrDefault();
    }

    /// <summary>Runs soon (someone changed their teams or the switch).</summary>
    public void Soon()
    {
        if (_wake.CurrentCount == 0)
        {
            _wake.Release();
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken).ConfigureAwait(false);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Stingray: couldn't add the teams' home stations");
                LastResult = "Couldn't add them: " + ex.Message;
            }

            // Every 12 hours, or a minute after someone changes their teams
            if (await _wake.WaitAsync(TimeSpan.FromHours(12), stoppingToken).ConfigureAwait(false))
            {
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var teams = reminders.TeamStationFollowers().SelectMany(t => t).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (teams.Count == 0 || !locals.CanAdd)
        {
            return;
        }

        var wanted = new Dictionary<string, LocalStation>(StringComparer.Ordinal);
        foreach (var team in teams)
        {
            if (HomeZip(team) is not { } zip)
            {
                continue;
            }

            foreach (var station in await NetworkStationsAsync(zip, ct).ConfigureAwait(false))
            {
                wanted.TryAdd(station.Call, station);
            }
        }

        foreach (var station in await GameStationsAsync(teams, ct).ConfigureAwait(false))
        {
            wanted.TryAdd(station.Call, station);
        }

        var have = locals.CallSignsInLineup();
        var missing = wanted.Values.Where(s => !have.Contains(s.Call)).ToList();
        if (missing.Count == 0)
        {
            LastResult = $"{wanted.Count} home station(s) for {teams.Count} team(s), all in your channels.";
            return;
        }

        var (added, without) = await locals.AddAsync(missing, ct).ConfigureAwait(false);
        LastResult = $"Added {added} home station(s) for {teams.Count} team(s)" + (without.Count > 0 ? $"; no streams for {string.Join(", ", without)}." : ".");
        logger.LogInformation("Stingray: {Result}", LastResult);
    }

    // The home area's CBS, FOX, NBC and ABC stations (full power, 40 miles): the FCC's network, or the TV service's
    // stream names ("USA: KTBC (FOX)") for stations it lists without one; the nearest of each network
    private async Task<List<LocalStation>> NetworkStationsAsync(string zip, CancellationToken ct)
    {
        var near = LocalStations.Near(zip).Where(n => n.Station.Kind == "full" && n.Miles <= 40).ToList();
        var found = new Dictionary<string, LocalStation>(StringComparer.Ordinal);
        foreach (var n in near)
        {
            var network = LocalStations.Network(n.Station);
            if (!Networks.Contains(network))
            {
                network = await NetworkFromStreamsAsync(n.Station.Call, ct).ConfigureAwait(false);
            }

            if (Networks.Contains(network))
            {
                found.TryAdd(network, n.Station);
            }
        }

        return [.. found.Values];
    }

    private async Task<string> NetworkFromStreamsAsync(string call, CancellationToken ct)
    {
        if (_networkFromStreams.TryGetValue(call, out var known))
        {
            return known;
        }

        var votes = new Dictionary<string, int>(StringComparer.Ordinal);
        try
        {
            foreach (var s in await dispatcharr.GetAllAsync("/api/channels/streams/?name=" + Uri.EscapeDataString(call), ct).ConfigureAwait(false))
            {
                var name = s.TryGetProperty("name", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
                if (!LocalStations.Mentions(call, name))
                {
                    continue;
                }

                foreach (var network in Networks.Where(n => ReminderService.Matches(n, name)))
                {
                    votes[network] = votes.GetValueOrDefault(network) + 1;
                }
            }
        }
        catch (HttpRequestException)
        {
            return string.Empty;
        }

        var best = votes.OrderByDescending(v => v.Value).Select(v => v.Key).FirstOrDefault() ?? string.Empty;
        _networkFromStreams[call] = best;
        return best;
    }

    // Stations whose guide shows one of the teams' games in the next 6 days, in the team's home area (75 miles):
    // read from Dispatcharr's active XMLTV guide sources (up to 300 MB each), which list stations not in the line-up
    private async Task<List<LocalStation>> GameStationsAsync(List<string> teams, CancellationToken ct)
    {
        var homes = teams.Select(t => (Team: t, Zip: HomeZip(t))).Where(t => t.Zip is not null).ToList();
        if (homes.Count == 0)
        {
            return [];
        }

        var result = new Dictionary<string, LocalStation>(StringComparer.Ordinal);
        List<JsonElement> sources;
        try
        {
            sources = await dispatcharr.GetAllAsync("/api/epg/sources/", ct).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return [];
        }

        foreach (var source in sources)
        {
            if (!(source.TryGetProperty("is_active", out var a) && a.ValueKind == JsonValueKind.True)
                || !(source.TryGetProperty("source_type", out var t) && t.GetString() == "xmltv")
                || !(source.TryGetProperty("url", out var u) && u.GetString() is { Length: > 0 } url))
            {
                continue;
            }

            try
            {
                foreach (var (call, title) in await GamesInGuideAsync(url, homes.Select(h => h.Team).ToList(), ct).ConfigureAwait(false))
                {
                    if (LocalStations.Find(call) is not { } station)
                    {
                        continue;
                    }

                    var team = Teams.Match(homes.Select(h => h.Team), title);
                    var home = homes.FirstOrDefault(h => string.Equals(h.Team, team, StringComparison.OrdinalIgnoreCase));
                    if (home.Zip is null || LocalStations.Near(home.Zip).All(n => n.Station.Call != call || n.Miles > 75))
                    {
                        continue;
                    }

                    result.TryAdd(call, station);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or XmlException or IOException or InvalidDataException or TaskCanceledException)
            {
                logger.LogInformation("Stingray: couldn't read a guide source for the teams' games: {Message}", ex.Message);
            }
        }

        return [.. result.Values];
    }

    // (call sign, programme text) for each programme in the next 6 days that names one of the teams
    private async Task<List<(string Call, string Text)>> GamesInGuideAsync(string url, List<string> teams, CancellationToken ct)
    {
        using var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(5);
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > 300L * 1024 * 1024)
        {
            return [];
        }

        var raw = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using (raw.ConfigureAwait(false))
        {
            var buffered = new BufferedStream(raw, 65536);
            var head = new byte[2];
            var read = await buffered.ReadAsync(head, ct).ConfigureAwait(false);
            Stream stream = new PrefixedStream(head.AsMemory(0, read).ToArray(), buffered);
            if (read == 2 && head[0] == 0x1f && head[1] == 0x8b)
            {
                stream = new GZipStream(stream, CompressionMode.Decompress);
            }

            using (stream)
            {
                return ReadGames(stream, teams, DateTime.UtcNow, DateTime.UtcNow.AddDays(6));
            }
        }
    }

    /// <summary>Reads an XMLTV guide: (call sign, text) for each programme between two times that names one of the teams.</summary>
    /// <param name="xml">The guide.</param>
    /// <param name="teams">The teams.</param>
    /// <param name="from">From.</param>
    /// <param name="to">To.</param>
    /// <returns>The programmes.</returns>
    public static List<(string Call, string Text)> ReadGames(Stream xml, IReadOnlyList<string> teams, DateTime from, DateTime to)
    {
        var calls = new Dictionary<string, string>(StringComparer.Ordinal);
        var found = new List<(string, string)>();
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreWhitespace = true };
        using var reader = XmlReader.Create(xml, settings);
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (reader.Name == "channel")
            {
                var id = reader.GetAttribute("id") ?? string.Empty;
                using var sub = reader.ReadSubtree();
                sub.Read();
                while (!sub.EOF)
                {
                    if (sub.NodeType == XmlNodeType.Element && sub.Name == "display-name")
                    {
                        // Reading the text moves on to the next node by itself
                        var call = LocalStations.CallSigns(sub.ReadElementContentAsString()).FirstOrDefault();
                        if (call is not null)
                        {
                            calls.TryAdd(id, call);
                        }
                    }
                    else
                    {
                        sub.Read();
                    }
                }
            }
            else if (reader.Name == "programme")
            {
                var channel = reader.GetAttribute("channel") ?? string.Empty;
                var start = ParseXmltvTime(reader.GetAttribute("start"));
                if (!calls.TryGetValue(channel, out var call) || start is not { } when || when < from.AddHours(-4) || when > to)
                {
                    reader.Skip();
                    continue;
                }

                var text = new List<string>();
                using (var sub = reader.ReadSubtree())
                {
                    sub.Read();
                    while (!sub.EOF)
                    {
                        if (sub.NodeType == XmlNodeType.Element && sub.Name is "title" or "sub-title" or "desc")
                        {
                            text.Add(sub.ReadElementContentAsString());
                        }
                        else
                        {
                            sub.Read();
                        }
                    }
                }

                var all = string.Join(" | ", text);
                if (Teams.Match(teams, all) is { } team && IsGame(team, all))
                {
                    found.Add((call, all));
                }
            }
        }

        return found;
    }

    /// <summary>Whether a listing naming a team is a game of its sport ("NFL Football: ... at Pittsburgh Steelers"), not a team
    /// show or a film: it must name the league or the sport.</summary>
    /// <param name="team">The team.</param>
    /// <param name="text">The listing's title, subtitle and description.</param>
    /// <returns>Whether it is.</returns>
    public static bool IsGame(string team, string text)
    {
        var league = Teams.Known.FirstOrDefault(t => string.Equals(t.Name, team, StringComparison.OrdinalIgnoreCase))?.League;
        string[] words = league switch
        {
            "NFL" => ["NFL", "Football"],
            "NBA" => ["NBA", "Basketball"],
            "NHL" => ["NHL", "Hockey"],
            "MLB" => ["MLB", "Baseball"],
            _ => ["NFL", "NBA", "NHL", "MLB", "Football", "Basketball", "Hockey", "Baseball", "Soccer"]
        };
        return words.Any(w => ReminderService.Matches(w, text)) && !text.Contains("Talk", StringComparison.OrdinalIgnoreCase) && !text.Contains("Show", StringComparison.Ordinal);
    }

    /// <summary>An XMLTV time ("20261229011500 +0000") in UTC, or null.</summary>
    /// <param name="value">The time.</param>
    /// <returns>The time, or null.</returns>
    public static DateTime? ParseXmltvTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length < 14)
        {
            return null;
        }

        var text = value.Length >= 20 ? $"{value[..14]} {value[15..20]}" : value[..14] + " +0000";
        return DateTimeOffset.TryParseExact(text, "yyyyMMddHHmmss zzz", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t)
            ? t.UtcDateTime
            : null;
    }

    // US teams' cities, as their names begin; a few play elsewhere
    private static readonly Dictionary<string, string> Overrides = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Carolina Hurricanes"] = "27601", ["Florida Panthers"] = "33301", ["Athletics"] = "95814", ["Texas Rangers"] = "75201",
        ["New England Patriots"] = "02108", ["Green Bay Packers"] = "54304", ["Golden State Warriors"] = "94102",
        ["Tennessee Titans"] = "37203", ["Arizona Cardinals"] = "85004", ["Arizona Diamondbacks"] = "85004", ["Utah Jazz"] = "84101", ["Utah Mammoth"] = "84101"
    };

    private static readonly Dictionary<string, string> Cities = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Anaheim"] = "92805", ["Arizona"] = "85004", ["Atlanta"] = "30303", ["Baltimore"] = "21201", ["Boston"] = "02108",
        ["Brooklyn"] = "11201", ["Buffalo"] = "14202", ["Carolina"] = "28202", ["Charlotte"] = "28202", ["Chicago"] = "60605",
        ["Cincinnati"] = "45202", ["Cleveland"] = "44114", ["Colorado"] = "80202", ["Columbus"] = "43215", ["Dallas"] = "75201",
        ["Denver"] = "80202", ["Detroit"] = "48226", ["Houston"] = "77002", ["Indiana"] = "46204", ["Indianapolis"] = "46204",
        ["Jacksonville"] = "32202", ["Kansas City"] = "64106", ["Las Vegas"] = "89101", ["Vegas"] = "89101",
        ["Los Angeles"] = "90012", ["Memphis"] = "38103", ["Miami"] = "33128", ["Milwaukee"] = "53202", ["Minnesota"] = "55415",
        ["Nashville"] = "37203", ["New Jersey"] = "07102", ["New Orleans"] = "70112", ["New York"] = "10001",
        ["Oklahoma City"] = "73102", ["Orlando"] = "32801", ["Philadelphia"] = "19103", ["Phoenix"] = "85004",
        ["Pittsburgh"] = "15222", ["Portland"] = "97204", ["Sacramento"] = "95814", ["San Antonio"] = "78205",
        ["San Diego"] = "92101", ["San Francisco"] = "94102", ["San Jose"] = "95113", ["Seattle"] = "98104",
        ["St. Louis"] = "63101", ["Tampa Bay"] = "33602", ["Washington"] = "20001"
    };

    // A stream that gives back the bytes already read before the rest
    private sealed class PrefixedStream(byte[] prefix, Stream rest) : Stream
    {
        private int _at;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_at < prefix.Length)
            {
                var n = Math.Min(count, prefix.Length - _at);
                Array.Copy(prefix, _at, buffer, offset, n);
                _at += n;
                return n;
            }

            return rest.Read(buffer, offset, count);
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                rest.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
