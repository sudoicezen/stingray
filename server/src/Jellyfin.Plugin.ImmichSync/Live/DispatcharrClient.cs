using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>What Dispatcharr reports: how many streams the TV service allows and how many are in use.</summary>
/// <param name="Limit">Streams allowed in all (null: unlimited).</param>
/// <param name="InUse">Streams in use now, by any app.</param>
/// <param name="LiveChannels">Dispatcharr's ids of the channels playing now (joining one costs no stream).</param>
public sealed record DispatcharrStatus(int? Limit, int InUse, IReadOnlySet<string> LiveChannels)
{
    /// <summary>Gets the names of the channels playing now, by Dispatcharr channel id.</summary>
    public IReadOnlyDictionary<string, string> Names { get; init; } = new Dictionary<string, string>();

    /// <summary>Gets the on-demand films and episodes playing through Dispatcharr now (each uses a stream).</summary>
    public IReadOnlyList<VodSession> Vod { get; init; } = [];

    public int? Free => Limit is { } limit ? Math.Max(0, limit - InUse) : null;
}

/// <summary>An on-demand film or episode playing through Dispatcharr.</summary>
/// <param name="ClientId">Dispatcharr's id for the connection (to stop it).</param>
/// <param name="Name">What's playing.</param>
public sealed record VodSession(string ClientId, string Name);

/// <summary>
/// Optional link to Dispatcharr (an IPTV stream manager). With it, Stingray Server knows when the TV service is out
/// of streams: it doesn't try channels that can't start, and closes channels nobody watches to let other TVs tune.
/// Uses Dispatcharr's API with an administrator's API key (X-API-Key): /api/m3u/accounts/ for each provider
/// profile's Max Streams, /proxy/stats/ for the channels playing now.
/// </summary>
public sealed partial class DispatcharrClient(IHttpClientFactory httpClientFactory, ILogger<DispatcharrClient> logger)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BufferedFor = TimeSpan.FromMinutes(2);
    private DispatcharrStatus? _cached;
    private DateTimeOffset _cachedAt;
    private HashSet<string>? _buffered;
    private DateTimeOffset _bufferedAt;
    private DateTimeOffset _lastWarning;

    private static string BaseUrl => Normalize(Plugin.Instance?.Configuration.DispatcharrUrl);

    private static string ApiKey => (Plugin.Instance?.Configuration.DispatcharrApiKey ?? string.Empty).Trim();

    public bool IsConfigured => BaseUrl.Length > 0 && ApiKey.Length > 0;

    /// <summary>
    /// The address as given, completed: "dispatcharr" (a Docker container name on the same network as Jellyfin)
    /// becomes http://dispatcharr:9191, Dispatcharr's own port; "host:32794" becomes http://host:32794.
    /// </summary>
    public static string Normalize(string? address)
    {
        var text = (address ?? string.Empty).Trim().TrimEnd('/');
        if (text.Length == 0)
        {
            return text;
        }

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "http://" + text;
        }

        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.IsDefaultPort && !text[(text.IndexOf("://", StringComparison.Ordinal) + 3)..].Contains(':', StringComparison.Ordinal)
            ? $"{uri.Scheme}://{uri.Host}:9191{uri.AbsolutePath.TrimEnd('/')}"
            : text;
    }

    /// <summary>Checks the link and writes the result to Jellyfin's log; returns a one-line summary.</summary>
    public async Task<string> CheckAsync(CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return "Dispatcharr is not linked (no address or API key).";
        }

        _lastWarning = DateTimeOffset.MinValue;
        var status = await GetStatusAsync(cancellationToken, fresh: true).ConfigureAwait(false);
        var message = status is null
            ? $"Dispatcharr at {BaseUrl} could not be reached: {LastError}"
            : status.Limit is { } limit
                ? $"Dispatcharr at {BaseUrl}: {status.InUse} of {limit} streams in use."
                : $"Dispatcharr at {BaseUrl}: {status.InUse} streams in use, no limit set.";
        logger.LogInformation("{Message}", message);
        return message;
    }

    /// <summary>Gets the reason the last request failed.</summary>
    public string LastError { get; private set; } = string.Empty;

    /// <summary>Streams free for a new channel; null when unknown or unlimited (then nothing is held back).</summary>
    /// <param name="channelUrl">The channel's source address: if Dispatcharr already plays it, joining costs nothing.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The number of free streams, or null.</returns>
    public async Task<int?> FreeStreamsAsync(string? channelUrl, CancellationToken cancellationToken)
    {
        var status = await GetStatusAsync(cancellationToken).ConfigureAwait(false);
        if (status is null)
        {
            return null;
        }

        if (channelUrl is not null && DispatcharrChannel().Match(channelUrl) is { Success: true } match
            && status.LiveChannels.Contains(match.Groups[1].Value.ToLowerInvariant()))
        {
            return int.MaxValue;
        }

        return status.Free;
    }

    /// <summary>Reads Dispatcharr's limits and use. Null if it can't be reached (logged, at most once a minute).</summary>
    public async Task<DispatcharrStatus?> GetStatusAsync(CancellationToken cancellationToken, bool fresh = false)
    {
        if (!IsConfigured)
        {
            return null;
        }

        if (!fresh && _cached is not null && DateTimeOffset.UtcNow - _cachedAt < CacheFor)
        {
            return _cached;
        }

        try
        {
            using var accounts = await GetJsonAsync("/api/m3u/accounts/", cancellationToken).ConfigureAwait(false);
            using var stats = await GetJsonAsync("/proxy/stats/", cancellationToken).ConfigureAwait(false);
            // On-demand films use streams too (Dispatcharr with VOD; older ones don't have this)
            JsonDocument? vod = null;
            try
            {
                vod = await GetJsonAsync("/proxy/vod/stats/", cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException)
            {
            }

            using (vod)
            {
                _cached = Parse(accounts.RootElement, stats.RootElement, vod?.RootElement);
            }

            _cachedAt = DateTimeOffset.UtcNow;
            return _cached;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or UriFormatException)
        {
            LastError = ex is TaskCanceledException ? "no answer within 10 seconds" : ex.Message;
            if (DateTimeOffset.UtcNow - _lastWarning > TimeSpan.FromMinutes(1))
            {
                _lastWarning = DateTimeOffset.UtcNow;
                logger.LogWarning("Dispatcharr could not be reached: {Message}", ex.Message);
            }

            return null;
        }
    }

    /// <summary>Stops a channel in Dispatcharr (a takeover of another app's stream). Needs an administrator's key.</summary>
    /// <returns>Whether Dispatcharr accepted.</returns>
    public async Task<bool> StopChannelAsync(string dispatcharrChannelId, CancellationToken cancellationToken)
    {
        try
        {
            using var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/proxy/ts/stop/{Uri.EscapeDataString(dispatcharrChannelId)}");
            request.Headers.Add("X-API-Key", ApiKey);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Dispatcharr: stopping channel {Channel} answered {Code}", dispatcharrChannelId, (int)response.StatusCode);
            _cached = null;
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            logger.LogWarning("Dispatcharr: stopping channel {Channel} failed: {Message}", dispatcharrChannelId, ex.Message);
            return false;
        }
    }

    /// <summary>Stops an on-demand film or episode playing through Dispatcharr (a takeover). Needs an administrator's key.</summary>
    /// <returns>Whether Dispatcharr accepted.</returns>
    public async Task<bool> StopVodAsync(string clientId, CancellationToken cancellationToken)
    {
        try
        {
            using var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/proxy/vod/stop_client/");
            request.Headers.Add("X-API-Key", ApiKey);
            request.Content = new StringContent(JsonSerializer.Serialize(new { client_id = clientId }), System.Text.Encoding.UTF8, "application/json");
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Dispatcharr: stopping on-demand stream {Client} answered {Code}", clientId, (int)response.StatusCode);
            _cached = null;
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            logger.LogWarning("Dispatcharr: stopping on-demand stream {Client} failed: {Message}", clientId, ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Asks Dispatcharr to switch a running channel to its next stream (the channel's backup feeds, in their order).
    /// Needs an administrator's key. Dispatcharr answers 404 when the channel isn't running or has no other stream.
    /// </summary>
    /// <returns>Whether it switched, and Dispatcharr's reason when it didn't.</returns>
    public async Task<(bool Switched, string? Reason)> NextStreamAsync(string dispatcharrChannelId, CancellationToken cancellationToken)
    {
        try
        {
            using var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/proxy/ts/next_stream/{Uri.EscapeDataString(dispatcharrChannelId)}");
            request.Headers.Add("X-API-Key", ApiKey);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Dispatcharr: next stream for channel {Channel} answered {Code}", dispatcharrChannelId, (int)response.StatusCode);
            if (response.IsSuccessStatusCode)
            {
                return (true, null);
            }

            return (false, ErrorOf(body) ?? $"Dispatcharr answered {(int)response.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            logger.LogWarning("Dispatcharr: next stream for channel {Channel} failed: {Message}", dispatcharrChannelId, ex.Message);
            return (false, "Dispatcharr didn't answer.");
        }
    }

    /// <summary>The source a running channel is playing now and its state ("active", "buffering"), or nulls when
    /// Dispatcharr can't say. Needs an administrator's key.</summary>
    /// <param name="dispatcharrChannelId">Dispatcharr's channel id.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The stream id and state.</returns>
    public async Task<(int? StreamId, string? State)> CurrentStreamAsync(string dispatcharrChannelId, CancellationToken cancellationToken)
    {
        try
        {
            using var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}/proxy/ts/status/{Uri.EscapeDataString(dispatcharrChannelId)}");
            request.Headers.Add("X-API-Key", ApiKey);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return (null, null);
            }

            return StreamOf(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            return (null, null);
        }
    }

    /// <summary>The stream id and state in a Dispatcharr channel status reply (public for tests).</summary>
    /// <param name="body">The reply.</param>
    /// <returns>The stream id and state, either possibly null.</returns>
    public static (int? StreamId, string? State) StreamOf(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (null, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            int? id = root.TryGetProperty("stream_id", out var sid) && sid.ValueKind == JsonValueKind.Number && sid.TryGetInt32(out var n) ? n : null;
            var state = root.TryGetProperty("state", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : null;
            return (id, state);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    /// <summary>The "error" text in a Dispatcharr reply, or null (public for tests).</summary>
    public static string? ErrorOf(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
                ? error.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Dispatcharr's channel id in a stream address, or null.</summary>
    public static string? ChannelIdOf(string? url) =>
        url is not null && DispatcharrChannel().Match(url) is { Success: true } match ? match.Groups[1].Value.ToLowerInvariant() : null;

    /// <summary>Works out the limit and use from Dispatcharr's answers (public for tests).</summary>
    public static DispatcharrStatus Parse(JsonElement accounts, JsonElement stats, JsonElement? vodStats = null)
    {
        // A list, or a page of results
        if (accounts.ValueKind == JsonValueKind.Object && accounts.TryGetProperty("results", out var results))
        {
            accounts = results;
        }

        int? limit = 0;
        foreach (var account in accounts.EnumerateArray())
        {
            // Dispatcharr's built-in "custom" account is locked and has no provider behind it
            if (!Flag(account, "is_active", true) || Flag(account, "locked", false))
            {
                continue;
            }

            var profiles = account.TryGetProperty("profiles", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Where(p => Flag(p, "is_active", true)).ToList()
                : [];
            var maxima = profiles.Count > 0
                ? profiles.Select(p => Number(p, "max_streams")).ToList()
                : [Number(account, "max_streams")];
            // 0 means unlimited in Dispatcharr
            if (maxima.Any(m => m <= 0))
            {
                limit = null;
            }
            else if (limit is not null)
            {
                limit += maxima.Sum();
            }
        }

        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var inUse = 0;
        if (stats.TryGetProperty("live", out var liveStats) && liveStats.TryGetProperty("channels", out var channels) && channels.ValueKind == JsonValueKind.Array)
        {
            foreach (var channel in channels.EnumerateArray())
            {
                inUse++;
                if (channel.TryGetProperty("channel_id", out var id) && id.ValueKind == JsonValueKind.String)
                {
                    var key = id.GetString()!.ToLowerInvariant();
                    live.Add(key);
                    // Dispatcharr calls it channel_name (name in older versions)
                    if ((channel.TryGetProperty("channel_name", out var name) || channel.TryGetProperty("name", out name)) && name.ValueKind == JsonValueKind.String)
                    {
                        names[key] = name.GetString()!;
                    }
                }
            }
        }

        var vod = new List<VodSession>();
        if (vodStats is { ValueKind: JsonValueKind.Object } v && v.TryGetProperty("vod_connections", out var connections) && connections.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in connections.EnumerateArray())
            {
                var clientId = Text(c, "client_id") ?? Text(c, "session_id");
                if (clientId is null)
                {
                    continue;
                }

                vod.Add(new VodSession(clientId, Text(c, "content_name") ?? "A film"));
            }
        }

        return new DispatcharrStatus(limit, inUse + vod.Count, live) { Names = names, Vod = vod };
    }

    /// <summary>Sends a JSON request to Dispatcharr's API (POST, PATCH...) and returns its answer (an empty object when there's none).</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The path, from /api/.</param>
    /// <param name="body">The body, serialised as JSON.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <param name="timeout">How long to wait (30 seconds if not given).</param>
    public async Task<JsonDocument> SendJsonAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken, TimeSpan? timeout = null)
    {
        using var client = httpClientFactory.CreateClient();
        client.Timeout = timeout ?? TimeSpan.FromSeconds(30);
        using var request = new HttpRequestMessage(method, BaseUrl + path);
        request.Headers.Add("X-API-Key", ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{method} {path} answered {(int)response.StatusCode}: {(text.Length > 200 ? text[..200] : text)}");
        }

        return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
    }

    /// <summary>
    /// Dispatcharr channels (uuid, lower case) that play through a delay-buffer stream profile (reservoarr): they take
    /// about half a minute to start, so the guide's mini-preview skips them. Set by hand or by Stingray Scanner for a
    /// chronically stuttering channel. Cached for two minutes; empty when Dispatcharr isn't linked or can't be reached.
    /// </summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The buffered channels.</returns>
    public async Task<HashSet<string>> BufferedChannelsAsync(CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return [];
        }

        if (_buffered is not null && DateTimeOffset.UtcNow - _bufferedAt < BufferedFor)
        {
            return _buffered;
        }

        try
        {
            var bufferProfiles = BufferProfileIds(await GetAllAsync("/api/core/streamprofiles/", cancellationToken).ConfigureAwait(false));
            var channels = bufferProfiles.Count == 0
                ? []
                : await GetAllAsync("/api/channels/channels/", cancellationToken).ConfigureAwait(false);
            _buffered = BufferedChannels(channels, bufferProfiles);
            _bufferedAt = DateTimeOffset.UtcNow;
            return _buffered;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or UriFormatException)
        {
            logger.LogDebug("Stingray: couldn't read Dispatcharr's buffered channels: {Message}", ex.Message);
            return _buffered ?? [];
        }
    }

    /// <summary>Ids of the stream profiles that run a delay buffer (reservoarr / delaybuf), from /api/core/streamprofiles/.</summary>
    /// <param name="profiles">The profiles.</param>
    /// <returns>Their ids.</returns>
    public static HashSet<int> BufferProfileIds(IEnumerable<JsonElement> profiles)
    {
        var ids = new HashSet<int>();
        foreach (var p in profiles)
        {
            var text = string.Join(' ', new[] { "name", "command", "parameters" }
                .Select(k => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null));
            if ((text.Contains("reservoarr", StringComparison.OrdinalIgnoreCase) || text.Contains("delaybuf", StringComparison.OrdinalIgnoreCase))
                && Int(p, "id") is { } number)
            {
                ids.Add(number);
            }
        }

        return ids;
    }

    /// <summary>The uuids of the channels whose (effective) stream profile is one of the buffer profiles.</summary>
    /// <param name="channels">Dispatcharr's channels.</param>
    /// <param name="bufferProfiles">The buffer profile ids.</param>
    /// <returns>The uuids, lower case.</returns>
    public static HashSet<string> BufferedChannels(IEnumerable<JsonElement> channels, HashSet<int> bufferProfiles)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in channels)
        {
            // The effective profile takes overrides into account; older Dispatcharr only has stream_profile_id
            // (null = the instance default; TryGetInt32 throws on null, so check the kind first)
            var profile = Int(c, "effective_stream_profile_id") ?? Int(c, "stream_profile_id") ?? -1;
            if (bufferProfiles.Contains(profile) && c.TryGetProperty("uuid", out var uuid) && uuid.ValueKind == JsonValueKind.String)
            {
                set.Add(uuid.GetString()!.ToLowerInvariant());
            }
        }

        return set;
    }

    private static int? Int(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    /// <summary>Every item of a Dispatcharr list, following its pages when it has them.</summary>
    /// <param name="path">The list's path, with any filters (page_size is added).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The items.</returns>
    public async Task<List<JsonElement>> GetAllAsync(string path, CancellationToken cancellationToken)
    {
        var items = new List<JsonElement>();
        var page = 1;
        while (page < 200)
        {
            var sep = path.Contains('?', StringComparison.Ordinal) ? '&' : '?';
            using var doc = await GetJsonAsync($"{path}{sep}page_size=1000&page={page}", cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                items.AddRange(root.EnumerateArray().Select(e => e.Clone()));
                break;
            }

            if (root.TryGetProperty("results", out var results))
            {
                items.AddRange(results.EnumerateArray().Select(e => e.Clone()));
            }

            if (!root.TryGetProperty("next", out var next) || next.ValueKind != JsonValueKind.String)
            {
                break;
            }

            page++;
        }

        return items;
    }

    private async Task<JsonDocument> GetJsonAsync(string path, CancellationToken cancellationToken)
    {
        using var client = httpClientFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(10);
        using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + path);
        request.Headers.Add("X-API-Key", ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{path} answered {(int)response.StatusCode} (check the address and that the API key belongs to an administrator)");
        }

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static bool Flag(JsonElement element, string name, bool fallback) =>
        element.TryGetProperty(name, out var value) ? value.ValueKind != JsonValueKind.False : fallback;

    private static int Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;

    // Dispatcharr's stream addresses: .../proxy/ts/stream/<channel uuid>
    [GeneratedRegex("/proxy/(?:ts|hls)/stream/([0-9a-fA-F-]{36})", RegexOptions.IgnoreCase)]
    private static partial Regex DispatcharrChannel();
}
