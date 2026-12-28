using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Seerr;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.LibraryAdd;

/// <summary>A Radarr or Sonarr server: where it is and where new titles go.</summary>
/// <param name="Kind">"radarr" or "sonarr".</param>
/// <param name="BaseUrl">Its address, without a trailing slash.</param>
/// <param name="ApiKey">Its API key.</param>
/// <param name="ProfileId">The quality profile for titles added.</param>
/// <param name="RootFolder">The root folder for titles added.</param>
public sealed record ArrServer(string Kind, string BaseUrl, string ApiKey, int ProfileId, string RootFolder);

/// <summary>
/// Radarr and Sonarr, for adding titles and importing downloaded files. Their addresses come from Seerr (its default,
/// non-4K servers) unless the administrator typed them on the plugin page.
/// </summary>
public sealed class ArrClient(IHttpClientFactory httpClientFactory, SeerrClient seerr, ILogger<ArrClient> logger)
{
    private static Configuration.PluginConfiguration Config => Plugin.Instance?.Configuration ?? new Configuration.PluginConfiguration();

    /// <summary>Finds Radarr or Sonarr.</summary>
    /// <param name="kind">"radarr" or "sonarr".</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>The server, or null when neither the plugin page nor Seerr names one.</returns>
    public async Task<ArrServer?> ServerAsync(string kind, CancellationToken ct)
    {
        var (url, key) = kind == "radarr" ? (Config.RadarrUrl, Config.RadarrApiKey) : (Config.SonarrUrl, Config.SonarrApiKey);
        if (!string.IsNullOrWhiteSpace(url) && !string.IsNullOrWhiteSpace(key))
        {
            // Typed by hand: the first quality profile and root folder Radarr/Sonarr have
            var server = new ArrServer(kind, Normalize(url, kind), key.Trim(), 0, string.Empty);
            var profiles = await SendAsync(server, HttpMethod.Get, "/qualityprofile", null, ct).ConfigureAwait(false) as JsonArray;
            var roots = await SendAsync(server, HttpMethod.Get, "/rootfolder", null, ct).ConfigureAwait(false) as JsonArray;
            return server with
            {
                ProfileId = profiles?.FirstOrDefault()?["id"]?.GetValue<int>() ?? 1,
                RootFolder = roots?.FirstOrDefault()?["path"]?.GetValue<string>() ?? string.Empty
            };
        }

        if (!seerr.IsConfigured)
        {
            return null;
        }

        var reply = await seerr.GetAsync("/settings/" + kind, null, ct).ConfigureAwait(false);
        if (!reply.Ok || reply.Json is not JsonArray servers)
        {
            return null;
        }

        var chosen = servers.FirstOrDefault(s => s?["isDefault"]?.GetValue<bool>() == true && s?["is4k"]?.GetValue<bool>() != true)
            ?? servers.FirstOrDefault(s => s?["is4k"]?.GetValue<bool>() != true)
            ?? servers.FirstOrDefault();
        if (chosen is null)
        {
            return null;
        }

        var ssl = chosen["useSsl"]?.GetValue<bool>() == true;
        var host = chosen["hostname"]?.GetValue<string>() ?? string.Empty;
        var port = chosen["port"]?.GetValue<int>() ?? 0;
        var basePath = (chosen["baseUrl"]?.GetValue<string>() ?? string.Empty).TrimEnd('/');
        return new ArrServer(
            kind,
            $"{(ssl ? "https" : "http")}://{host}{(port > 0 ? ":" + port : string.Empty)}{basePath}",
            chosen["apiKey"]?.GetValue<string>() ?? string.Empty,
            chosen["activeProfileId"]?.GetValue<int>() ?? 1,
            chosen["activeDirectory"]?.GetValue<string>() ?? string.Empty);
    }

    /// <summary>An address typed on the plugin page, made whole: "radarr" becomes http://radarr:7878.</summary>
    /// <param name="address">What was typed.</param>
    /// <param name="kind">"radarr" or "sonarr".</param>
    /// <returns>The address, without a trailing slash.</returns>
    public static string Normalize(string address, string kind)
    {
        var a = address.Trim().TrimEnd('/');
        if (a.Length == 0)
        {
            return a;
        }

        if (a.Contains("://", StringComparison.Ordinal))
        {
            return a; // a full address is used as typed (for example behind a reverse proxy)
        }

        a = "http://" + a;
        var rest = a[(a.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var host = rest.Split('/')[0];
        if (!host.Contains(':', StringComparison.Ordinal))
        {
            var port = kind == "radarr" ? 7878 : 8989;
            a = a[..(a.IndexOf("://", StringComparison.Ordinal) + 3)] + host + ":" + port + rest[host.Length..];
        }

        return a;
    }

    /// <summary>Calls Radarr's or Sonarr's API (path after /api/v3).</summary>
    /// <param name="server">The server.</param>
    /// <param name="method">The method.</param>
    /// <param name="path">The path.</param>
    /// <param name="body">A body to send as JSON, or null.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>The reply's JSON (an empty object for an empty reply).</returns>
    public async Task<JsonNode?> SendAsync(ArrServer server, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(60);
        using var request = new HttpRequestMessage(method, server.BaseUrl + "/api/v3" + path);
        request.Headers.Add("X-Api-Key", server.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
        {
            request.Content = new StringContent(body is JsonNode node ? node.ToJsonString() : JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogDebug("{Kind} {Method} {Path}: {Status} {Text}", server.Kind, method, path, (int)response.StatusCode, text);
            throw new HttpRequestException($"{server.Kind} answered {(int)response.StatusCode} to {method} {path}: {(text.Length > 200 ? text[..200] : text)}");
        }

        return string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text);
    }

    /// <summary>Radarr's film for a TMDB id, adding it (monitored, no search) when Radarr doesn't have it.</summary>
    /// <param name="server">Radarr.</param>
    /// <param name="tmdbId">The TMDB id.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>The film.</returns>
    public async Task<JsonNode> EnsureMovieAsync(ArrServer server, int tmdbId, CancellationToken ct)
    {
        if (await SendAsync(server, HttpMethod.Get, $"/movie?tmdbId={tmdbId}", null, ct).ConfigureAwait(false) is JsonArray { Count: > 0 } have)
        {
            return have[0]!;
        }

        var found = await SendAsync(server, HttpMethod.Get, $"/movie/lookup/tmdb?tmdbId={tmdbId}", null, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Radarr couldn't find TMDB film " + tmdbId);
        var movie = found is JsonArray list ? list.FirstOrDefault()?.DeepClone() : found.DeepClone();
        if (movie is not JsonObject add)
        {
            throw new InvalidOperationException("Radarr couldn't find TMDB film " + tmdbId);
        }

        add["qualityProfileId"] = server.ProfileId;
        add["rootFolderPath"] = server.RootFolder;
        add["monitored"] = true;
        add["minimumAvailability"] = "released";
        add["addOptions"] = new JsonObject { ["searchForMovie"] = false };
        return await SendAsync(server, HttpMethod.Post, "/movie", add, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Radarr didn't add TMDB film " + tmdbId);
    }

    /// <summary>Sonarr's series for a TVDB id, adding it (no episodes monitored, no search) when Sonarr doesn't have it.</summary>
    /// <param name="server">Sonarr.</param>
    /// <param name="tvdbId">The TVDB id.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>The series.</returns>
    public async Task<JsonNode> EnsureSeriesAsync(ArrServer server, int tvdbId, CancellationToken ct)
    {
        if (await SendAsync(server, HttpMethod.Get, $"/series?tvdbId={tvdbId}", null, ct).ConfigureAwait(false) is JsonArray { Count: > 0 } have)
        {
            return have[0]!;
        }

        var found = await SendAsync(server, HttpMethod.Get, $"/series/lookup?term=tvdb:{tvdbId}", null, ct).ConfigureAwait(false) as JsonArray;
        if (found?.FirstOrDefault()?.DeepClone() is not JsonObject add)
        {
            throw new InvalidOperationException("Sonarr couldn't find TVDB series " + tvdbId);
        }

        add["qualityProfileId"] = server.ProfileId;
        add["rootFolderPath"] = server.RootFolder;
        add["monitored"] = true;
        add["seasonFolder"] = true;
        add["addOptions"] = new JsonObject { ["monitor"] = "none", ["searchForMissingEpisodes"] = false };
        return await SendAsync(server, HttpMethod.Post, "/series", add, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Sonarr didn't add TVDB series " + tvdbId);
    }

    /// <summary>Whether Radarr has a file for a film.</summary>
    /// <param name="server">Radarr.</param>
    /// <param name="tmdbId">The TMDB id.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>Whether it has.</returns>
    public async Task<bool> MovieHasFileAsync(ArrServer server, int tmdbId, CancellationToken ct) =>
        await SendAsync(server, HttpMethod.Get, $"/movie?tmdbId={tmdbId}", null, ct).ConfigureAwait(false) is JsonArray { Count: > 0 } have
        && have[0]?["hasFile"]?.GetValue<bool>() == true;

    /// <summary>Sonarr's episode of a series, or null.</summary>
    /// <param name="server">Sonarr.</param>
    /// <param name="seriesId">Sonarr's series id.</param>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>The episode.</returns>
    public async Task<JsonNode?> EpisodeAsync(ArrServer server, int seriesId, int season, int episode, CancellationToken ct) =>
        (await SendAsync(server, HttpMethod.Get, $"/episode?seriesId={seriesId}&seasonNumber={season}", null, ct).ConfigureAwait(false) as JsonArray)?
            .FirstOrDefault(e => e?["episodeNumber"]?.GetValue<int>() == episode);

    /// <summary>Tells Radarr or Sonarr to import a finished download (the file moves into the library).</summary>
    /// <param name="server">The server.</param>
    /// <param name="folder">The download's folder, as Radarr/Sonarr see it.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>A task.</returns>
    public async Task ImportAsync(ArrServer server, string folder, CancellationToken ct)
    {
        var command = server.Kind == "radarr" ? "DownloadedMoviesScan" : "DownloadedEpisodesScan";
        await SendAsync(server, HttpMethod.Post, "/command", new { name = command, path = folder, importMode = "Move" }, ct).ConfigureAwait(false);
    }

    /// <summary>Marks Sonarr episodes as wanted (an import can skip unwanted ones).</summary>
    /// <param name="server">Sonarr.</param>
    /// <param name="episodeIds">Sonarr's episode ids.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>A task.</returns>
    public async Task MonitorEpisodesAsync(ArrServer server, int[] episodeIds, CancellationToken ct) =>
        await SendAsync(server, HttpMethod.Put, "/episode/monitor", new { episodeIds, monitored = true }, ct).ConfigureAwait(false);
}
