using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Net;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Wizarr;

/// <summary>A Wizarr user: their media-server user name and when their access ends (null: never).</summary>
/// <param name="Username">The user name on the media server.</param>
/// <param name="Server">The Wizarr server it belongs to.</param>
/// <param name="ServerType">jellyfin, plex...</param>
/// <param name="Expires">When access ends, in UTC.</param>
public sealed record WizarrUser(string Username, string Server, string ServerType, DateTime? Expires);

/// <summary>Wizarr's answer: the JSON on success, or a message to show.</summary>
/// <param name="Status">HTTP status (0 when Wizarr could not be reached).</param>
/// <param name="Json">The body, when there is one.</param>
/// <param name="Error">What went wrong, in words.</param>
public sealed record WizarrReply(int Status, JsonNode? Json, string? Error)
{
    public bool Ok => Status is >= 200 and < 300;
}

/// <summary>
/// Optional link to Wizarr (invitations and access management, github.com/wizarrrr/wizarr), through its REST API with an
/// API key (X-API-Key). Used for access-ending notices and for making invitations from Stingray Web.
/// </summary>
public sealed class WizarrClient(IHttpClientFactory httpClientFactory, ILogger<WizarrClient> logger)
{
    private static readonly TimeSpan UsersFor = TimeSpan.FromMinutes(30);
    private readonly SemaphoreSlim _usersLock = new(1, 1);
    private List<WizarrUser> _users = [];
    private DateTimeOffset _usersAt;

    private static string BaseUrl => Normalize(Plugin.Instance?.Configuration.WizarrUrl);

    private static string ApiKey => (Plugin.Instance?.Configuration.WizarrApiKey ?? string.Empty).Trim();

    /// <summary>Gets a value indicating whether Wizarr's address and key are set.</summary>
    public bool IsConfigured => BaseUrl.Length > 0 && ApiKey.Length > 0;

    /// <summary>A Wizarr address as typed: a bare name gets http:// and Wizarr's own port (5690); a full address is kept.</summary>
    /// <param name="address">The address.</param>
    /// <returns>The address without a trailing slash, or empty.</returns>
    public static string Normalize(string? address)
    {
        var text = (address ?? string.Empty).Trim().TrimEnd('/');
        if (text.Length == 0)
        {
            return text;
        }

        if (text.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^4];
        }

        if (text.Contains("://", StringComparison.Ordinal))
        {
            return text;
        }

        return text.Contains(':', StringComparison.Ordinal) ? "http://" + text : $"http://{text}:5690";
    }

    /// <summary>The address guests open an invitation at: Wizarr's public address (or its address) plus the link's path.</summary>
    /// <param name="path">The link's path from Wizarr, such as /j/ABC123 (or a full address).</param>
    /// <returns>The full link.</returns>
    public static string InviteLink(string path)
    {
        if (path.Contains("://", StringComparison.Ordinal))
        {
            return path;
        }

        var configured = Plugin.Instance?.Configuration.WizarrPublicUrl;
        var root = string.IsNullOrWhiteSpace(configured) ? BaseUrl : configured.Trim().TrimEnd('/');
        return root + (path.StartsWith('/') ? path : "/" + path);
    }

    /// <summary>Calls Wizarr's API.</summary>
    /// <param name="method">GET or POST.</param>
    /// <param name="path">The path under /api, such as /users.</param>
    /// <param name="body">A JSON body, or null.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>Wizarr's answer.</returns>
    public async Task<WizarrReply> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return new WizarrReply(0, null, "Wizarr isn't set up on Stingray Server's page.");
        }

        try
        {
            var client = httpClientFactory.CreateClient(NamedClient.Default);
            client.Timeout = TimeSpan.FromSeconds(20);
            using var request = new HttpRequestMessage(method, BaseUrl + "/api" + path);
            request.Headers.Add("X-API-Key", ApiKey);
            request.Headers.Accept.ParseAdd("application/json");
            if (body is not null)
            {
                request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            }

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            JsonNode? json = null;
            try
            {
                json = string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
            }
            catch (System.Text.Json.JsonException)
            {
                // Not JSON (a sign-in page, an error page)
            }

            if (response.IsSuccessStatusCode)
            {
                return new WizarrReply((int)response.StatusCode, json, null);
            }

            var message = json?["error"]?.ToString() ?? json?["message"]?.ToString();
            var error = (int)response.StatusCode switch
            {
                401 or 403 => "Wizarr refused the API key.",
                404 => "Wizarr didn't recognise the request (is it up to date?).",
                _ => message ?? $"Wizarr said {(int)response.StatusCode}."
            };
            return new WizarrReply((int)response.StatusCode, json, error);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger.LogWarning("Could not reach Wizarr at {Url}: {Message}", BaseUrl, ex.Message);
            return new WizarrReply(0, null, "Couldn't reach Wizarr at " + BaseUrl + ".");
        }
    }

    /// <summary>Wizarr's users with their access end, cached for half an hour.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The users, or the last list when Wizarr doesn't answer.</returns>
    public async Task<IReadOnlyList<WizarrUser>> UsersAsync(CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return [];
        }

        if (DateTimeOffset.UtcNow - _usersAt < UsersFor)
        {
            return _users;
        }

        await _usersLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (DateTimeOffset.UtcNow - _usersAt < UsersFor)
            {
                return _users;
            }

            var reply = await SendAsync(HttpMethod.Get, "/users", null, cancellationToken).ConfigureAwait(false);
            if (reply.Ok && reply.Json?["users"] is JsonArray list)
            {
                _users = list.OfType<JsonObject>().Select(Parse).Where(u => u is not null).Select(u => u!).ToList();
            }

            // Asked again in half an hour either way, so a Wizarr that's down isn't asked on every notice check
            _usersAt = DateTimeOffset.UtcNow;
            return _users;
        }
        finally
        {
            _usersLock.Release();
        }
    }

    /// <summary>Forgets the cached users (after making an invitation, or when the settings change).</summary>
    public void Forget() => _usersAt = DateTimeOffset.MinValue;

    /// <summary>One user from Wizarr's /api/users list.</summary>
    /// <param name="node">The JSON object.</param>
    /// <returns>The user, or null without a user name.</returns>
    public static WizarrUser? Parse(JsonObject node)
    {
        var name = node["username"]?.ToString();
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        DateTime? expires = null;
        if (node["expires"]?.ToString() is { Length: > 0 } text
            && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var when))
        {
            expires = DateTime.SpecifyKind(when, DateTimeKind.Utc);
        }

        return new WizarrUser(name, node["server"]?.ToString() ?? string.Empty, node["server_type"]?.ToString() ?? string.Empty, expires);
    }

    /// <summary>When a Jellyfin user's access ends, by user name (Jellyfin servers in Wizarr only); null when never or not in Wizarr.</summary>
    /// <param name="users">Wizarr's users.</param>
    /// <param name="jellyfinName">The Jellyfin user name.</param>
    /// <returns>The soonest end, or null.</returns>
    public static DateTime? ExpiryFor(IEnumerable<WizarrUser> users, string jellyfinName) => users
        .Where(u => string.Equals(u.Username, jellyfinName, StringComparison.OrdinalIgnoreCase)
            && (u.ServerType.Length == 0 || string.Equals(u.ServerType, "jellyfin", StringComparison.OrdinalIgnoreCase))
            && u.Expires is not null)
        .Select(u => u.Expires)
        .OrderBy(e => e)
        .FirstOrDefault();

    /// <summary>The notice text for access ending, or null when it isn't within the warning days.</summary>
    /// <param name="expires">When access ends (UTC).</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="warnDays">How many days ahead to warn.</param>
    /// <param name="serverName">The server's name.</param>
    /// <returns>The text, or null.</returns>
    public static string? ExpiryText(DateTime expires, DateTime now, int warnDays, string serverName)
    {
        var left = expires - now;
        if (left <= TimeSpan.Zero || left > TimeSpan.FromDays(Math.Max(1, warnDays)))
        {
            return null;
        }

        var days = (int)Math.Ceiling(left.TotalDays);
        var when = days <= 1 ? "within a day" : $"in {days} days";
        return $"Your access to {serverName} ends {when} ({expires:MMMM d}). Ask the server's owner if you'd like it extended.";
    }
}
