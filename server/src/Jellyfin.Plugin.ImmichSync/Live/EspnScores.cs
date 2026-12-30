using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// Live scores from ESPN's public scoreboard API (no key, public game data only), matched to guide programmes by the
/// teams named in them. Scores are cached for a few seconds so the Sports screen can show the running score on a game
/// that's on now. Best-effort: when ESPN can't be reached, there are simply no scores and the Sports screen still works.
/// None of the user's data is sent — only a plain GET for each league's public scoreboard.
/// </summary>
public sealed class EspnScores(IHttpClientFactory httpClientFactory, ILogger<EspnScores> logger)
{
    // The leagues worth scoring; soccer (per-competition on ESPN) is left for later.
    private static readonly string[] Leagues =
    [
        "football/nfl", "football/college-football",
        "basketball/nba", "basketball/mens-college-basketball", "basketball/womens-college-basketball",
        "hockey/nhl", "baseball/mlb"
    ];

    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private List<Game> _games = [];
    private DateTimeOffset _freshUntil = DateTimeOffset.MinValue;

    // A live or just-finished game: the lower-case tokens that identify each side, and the score and status to show.
    private sealed record Game(List<string[]> Sides, string Score, string Status);

    /// <summary>Refreshes the cached scores if they're stale (call once before looking several games up).</summary>
    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        if (DateTimeOffset.UtcNow < _freshUntil)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (DateTimeOffset.UtcNow < _freshUntil)
            {
                return;
            }

            var fresh = new List<Game>();
            foreach (var task in Leagues.Select(l => LeagueAsync(l, cancellationToken)).ToArray())
            {
                fresh.AddRange(await task.ConfigureAwait(false));
            }

            _games = fresh;
            _freshUntil = DateTimeOffset.UtcNow + Ttl;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The score and status to show for a programme whose name holds both teams, or null. Uses the last refresh.</summary>
    public (string Score, string Status)? Lookup(string? programmeName)
    {
        if (string.IsNullOrWhiteSpace(programmeName))
        {
            return null;
        }

        var name = programmeName.ToLowerInvariant();
        foreach (var game in _games)
        {
            if (game.Sides.All(side => side.Any(name.Contains)))
            {
                return (game.Score, game.Status);
            }
        }

        return null;
    }

    private async Task<List<Game>> LeagueAsync(string league, CancellationToken cancellationToken)
    {
        var result = new List<Game>();
        try
        {
            using var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(8);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://site.api.espn.com/apis/site/v2/sports/{league}/scoreboard");
            request.Headers.Add("User-Agent", "Stingray/1.0");
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return result;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!doc.RootElement.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var ev in events.EnumerateArray())
            {
                if (ReadGame(ev) is { } game)
                {
                    result.Add(game);
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or UriFormatException)
        {
            logger.LogDebug("ESPN {League} scores unavailable: {Message}", league, ex.Message);
        }

        return result;
    }

    private static Game? ReadGame(JsonElement ev)
    {
        if (!ev.TryGetProperty("competitions", out var comps) || comps.ValueKind != JsonValueKind.Array || comps.GetArrayLength() == 0)
        {
            return null;
        }

        var type = ev.TryGetProperty("status", out var status) && status.TryGetProperty("type", out var t) ? t : default;
        var state = type.ValueKind == JsonValueKind.Object && type.TryGetProperty("state", out var s) ? s.GetString() : null;
        if (state != "in" && state != "post")
        {
            return null;
        }

        var detail = type.TryGetProperty("shortDetail", out var sd) ? sd.GetString() : null;
        var comp = comps[0];
        if (!comp.TryGetProperty("competitors", out var competitors) || competitors.ValueKind != JsonValueKind.Array || competitors.GetArrayLength() != 2)
        {
            return null;
        }

        var sides = new List<string[]>();
        var parts = new List<(bool Away, string Abbr, string Score)>();
        foreach (var c in competitors.EnumerateArray())
        {
            var team = c.TryGetProperty("team", out var tm) ? tm : default;
            var tokens = new List<string>();
            foreach (var prop in new[] { "displayName", "location" })
            {
                if (team.ValueKind == JsonValueKind.Object && team.TryGetProperty(prop, out var v) && v.GetString() is { Length: > 2 } token)
                {
                    tokens.Add(token.ToLowerInvariant());
                }
            }

            if (tokens.Count == 0)
            {
                return null;
            }

            sides.Add(tokens.ToArray());
            var abbr = team.ValueKind == JsonValueKind.Object && team.TryGetProperty("abbreviation", out var ab) ? ab.GetString() ?? string.Empty : string.Empty;
            var score = c.TryGetProperty("score", out var sc) ? sc.GetString() ?? string.Empty : string.Empty;
            var away = c.TryGetProperty("homeAway", out var ha) && string.Equals(ha.GetString(), "away", StringComparison.OrdinalIgnoreCase);
            parts.Add((away, abbr, score));
        }

        // Away side first, the way a matchup reads
        var ordered = parts.OrderByDescending(p => p.Away).Where(p => p.Abbr.Length > 0 || p.Score.Length > 0).Select(p => $"{p.Abbr} {p.Score}".Trim());
        var scoreText = string.Join(" · ", ordered);
        return new Game(sides, scoreText, detail ?? (state == "post" ? "Final" : "Live"));
    }
}
