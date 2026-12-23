using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Seerr;

/// <summary>A Seerr user, found by their Jellyfin user id.</summary>
/// <param name="Id">Seerr's user id (sent as X-API-User).</param>
/// <param name="Name">Display name.</param>
/// <param name="Permissions">Seerr's permission bits.</param>
public sealed record SeerrUser(int Id, string Name, long Permissions)
{
    public const long Admin = 2;
    public const long ManageRequests = 16;
    public const long Request = 32;
    public const long RequestMovie = 262144;
    public const long RequestTv = 524288;

    public bool Has(long permission) => (Permissions & Admin) != 0 || (Permissions & permission) != 0;

    public bool CanManage => Has(ManageRequests);

    public bool CanRequestMovies => Has(Request) || Has(RequestMovie);

    public bool CanRequestShows => Has(Request) || Has(RequestTv);
}

/// <summary>Seerr's answer: the JSON on success, or a message to show.</summary>
/// <param name="Status">HTTP status (0 when Seerr could not be reached).</param>
/// <param name="Json">The body, when there is one.</param>
/// <param name="Error">What went wrong, in words.</param>
public sealed record SeerrReply(int Status, JsonNode? Json, string? Error)
{
    public bool Ok => Status is >= 200 and < 300;
}

/// <summary>
/// Optional link to Seerr (Overseerr / Jellyseerr). Stingray Server keeps Seerr's API key and acts as the person using
/// the TV (Seerr's X-API-User header, found by their Jellyfin user id), so nobody signs in on the TV and Seerr's own
/// permissions and request limits apply to each person.
/// </summary>
public sealed class SeerrClient(IHttpClientFactory httpClientFactory, ILogger<SeerrClient> logger)
{
    private static readonly TimeSpan UsersFor = TimeSpan.FromMinutes(5);
    private readonly SemaphoreSlim _usersLock = new(1, 1);
    private Dictionary<string, SeerrUser> _users = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _usersAt;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (JsonNode Node, DateTimeOffset At)> _details = new();
    private static readonly TimeSpan DetailsFor = TimeSpan.FromHours(1);

    /// <summary>A film's or show's details (title, poster), cached for an hour: Seerr's request list has no titles.</summary>
    public async Task<JsonNode?> GetDetailsAsync(string type, int tmdbId, int? asUser, CancellationToken cancellationToken)
    {
        var key = $"{type}/{tmdbId}";
        if (_details.TryGetValue(key, out var cached) && DateTimeOffset.UtcNow - cached.At < DetailsFor)
        {
            return cached.Node;
        }

        var reply = await GetAsync($"/{type}/{tmdbId}", asUser, cancellationToken).ConfigureAwait(false);
        if (reply.Ok && reply.Json is not null)
        {
            RememberDetails(type, tmdbId, reply.Json);
            return reply.Json;
        }

        return null;
    }

    public void RememberDetails(string type, int tmdbId, JsonNode details) => _details[$"{type}/{tmdbId}"] = (details, DateTimeOffset.UtcNow);

    private static string BaseUrl => Normalize(Plugin.Instance?.Configuration.SeerrUrl);

    private static string ApiKey => (Plugin.Instance?.Configuration.SeerrApiKey ?? string.Empty).Trim();

    public bool IsConfigured => BaseUrl.Length > 0 && ApiKey.Length > 0;

    /// <summary>
    /// The address as given, completed: "jellyseerr" (a Docker container on the same network as Jellyfin) becomes
    /// http://jellyseerr:5055, Seerr's own port; "host:5055" becomes http://host:5055.
    /// </summary>
    public static string Normalize(string? address)
    {
        var text = (address ?? string.Empty).Trim().TrimEnd('/');
        if (text.Length == 0)
        {
            return text;
        }

        // Only a bare name or address gets Seerr's own port; a full address (https://requests.example.com) is kept
        var bare = !text.Contains("://", StringComparison.Ordinal);
        if (bare)
        {
            text = "http://" + text;
        }

        if (text.EndsWith("/api/v1", StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^7];
        }

        return bare && Uri.TryCreate(text, UriKind.Absolute, out var uri) && !text[7..].Contains(':', StringComparison.Ordinal)
            ? $"{uri.Scheme}://{uri.Host}:5055{uri.AbsolutePath.TrimEnd('/')}"
            : text;
    }

    /// <summary>Seerr wants every reserved character escaped in search text, ' ! ( ) * included.</summary>
    public static string EscapeQuery(string text)
    {
        var escaped = Uri.EscapeDataString(text);
        var sb = new StringBuilder(escaped.Length);
        foreach (var c in escaped)
        {
            sb.Append(c switch
            {
                '\'' => "%27",
                '!' => "%21",
                '(' => "%28",
                ')' => "%29",
                '*' => "%2A",
                _ => c.ToString()
            });
        }

        return sb.ToString();
    }

    /// <summary>Calls Seerr's API (path after /api/v1), as the given Seerr user or as Seerr's first administrator.</summary>
    public async Task<SeerrReply> SendAsync(HttpMethod method, string path, int? asUser, object? body, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return new SeerrReply(503, null, "Seerr isn't linked. An administrator can link it in Jellyfin: Dashboard > Plugins > Stingray Server.");
        }

        try
        {
            using var request = new HttpRequestMessage(method, BaseUrl + "/api/v1" + path);
            request.Headers.Add("X-Api-Key", ApiKey);
            if (asUser is { } user)
            {
                request.Headers.Add("X-API-User", user.ToString(CultureInfo.InvariantCulture));
            }

            if (body is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            }

            using var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(20);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            JsonNode? json = null;
            try
            {
                json = text.Length > 0 ? JsonNode.Parse(text) : null;
            }
            catch (JsonException)
            {
            }

            if (response.IsSuccessStatusCode)
            {
                return new SeerrReply((int)response.StatusCode, json, null);
            }

            var message = json?["message"]?.GetValue<string>() ?? json?["error"]?.GetValue<string>() ?? response.ReasonPhrase ?? "error";
            logger.LogWarning("Seerr {Method} {Path}: {Status} {Message}", method, path, (int)response.StatusCode, message);
            return new SeerrReply((int)response.StatusCode, json, $"Seerr said: {message}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or UriFormatException)
        {
            logger.LogWarning("Seerr at {Url} could not be reached: {Message}", BaseUrl, ex.Message);
            return new SeerrReply(0, null, $"Seerr could not be reached ({ex.Message}).");
        }
    }

    public Task<SeerrReply> GetAsync(string path, int? asUser, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, path, asUser, null, cancellationToken);

    /// <summary>Finds the Seerr user for a Jellyfin user (Seerr keeps each imported user's Jellyfin id).</summary>
    public async Task<SeerrUser?> FindUserAsync(Guid jellyfinUserId, CancellationToken cancellationToken)
    {
        var key = jellyfinUserId.ToString("N");
        if (DateTimeOffset.UtcNow - _usersAt < UsersFor && _users.TryGetValue(key, out var known))
        {
            return known;
        }

        await _usersLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Someone new may have been imported since: reload once when not found
            if (DateTimeOffset.UtcNow - _usersAt >= UsersFor || !_users.ContainsKey(key))
            {
                var reply = await GetAsync("/user?take=1000&skip=0", null, cancellationToken).ConfigureAwait(false);
                if (reply.Ok && reply.Json?["results"] is JsonArray results)
                {
                    _users = ParseUsers(results);
                    _usersAt = DateTimeOffset.UtcNow;
                }
            }

            return _users.TryGetValue(key, out var user) ? user : null;
        }
        finally
        {
            _usersLock.Release();
        }
    }

    /// <summary>Seerr's users by Jellyfin user id (without dashes, any case).</summary>
    public static Dictionary<string, SeerrUser> ParseUsers(JsonArray results)
    {
        var users = new Dictionary<string, SeerrUser>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in results)
        {
            var jellyfinId = node?["jellyfinUserId"]?.GetValue<string>();
            var id = node?["id"]?.GetValue<int>();
            if (string.IsNullOrEmpty(jellyfinId) || id is null)
            {
                continue;
            }

            var name = node?["displayName"]?.GetValue<string>() ?? node?["jellyfinUsername"]?.GetValue<string>() ?? "user";
            var permissions = node?["permissions"]?.GetValue<long>() ?? 0;
            users[jellyfinId.Replace("-", string.Empty, StringComparison.Ordinal)] = new SeerrUser(id.Value, name, permissions);
        }

        return users;
    }

    /// <summary>Checks the link and writes the result to Jellyfin's log; returns a one-line summary.</summary>
    public async Task<string> CheckAsync(CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return "Seerr is not linked (no address or API key).";
        }

        var status = await GetAsync("/status", null, cancellationToken).ConfigureAwait(false);
        if (!status.Ok)
        {
            var failed = $"Seerr at {BaseUrl} could not be reached: {status.Error}";
            logger.LogWarning("{Message}", failed);
            return failed;
        }

        var users = await GetAsync("/user?take=1000&skip=0", null, cancellationToken).ConfigureAwait(false);
        if (users.Status is (int)HttpStatusCode.Forbidden or (int)HttpStatusCode.Unauthorized)
        {
            return $"Seerr at {BaseUrl} answered, but refused the API key. Copy it again from Seerr: Settings > General > API Key.";
        }

        var parsed = users.Json?["results"] is JsonArray list ? ParseUsers(list) : new Dictionary<string, SeerrUser>();
        _usersAt = DateTimeOffset.MinValue;
        var managers = parsed.Values.Where(u => u.CanManage).Select(u => u.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var message = $"Seerr {status.Json?["version"]?.GetValue<string>()} at {BaseUrl}: linked, {parsed.Count} users with Jellyfin accounts; "
            + (managers.Count == 0 ? "nobody may approve requests." : $"may approve requests: {string.Join(", ", managers)}.");
        logger.LogInformation("{Message}", message);
        return message;
    }
}
