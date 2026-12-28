using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MediaBrowser.Controller.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Security;

/// <summary>
/// Jellyfin answers its video and audio stream addresses (/Videos/{id}/stream, the HLS playlists and segments,
/// /Audio/{id}/stream...) without a sign-in, and an item's id is an MD5 of its type and file path, so anyone who reaches
/// the server and guesses a path can watch it. This puts a check in front of those addresses: a request needs a valid
/// Jellyfin sign-in (a user's token or an API key, however it's sent), or comes from the server itself or an address
/// on the exceptions list. On unless switched off on the plugin page.
/// </summary>
public static partial class StreamGuard
{
    /// <summary>Whether a request path is one of Jellyfin's stream addresses.</summary>
    /// <param name="path">The path, without the base URL.</param>
    /// <returns>Whether it's guarded.</returns>
    public static bool IsStreamPath(string? path) => !string.IsNullOrEmpty(path) && StreamPath().IsMatch(path);

    /// <summary>Whether an address is on the exceptions list (one IP or CIDR range per line or comma).</summary>
    /// <param name="address">The caller's address.</param>
    /// <param name="list">The list.</param>
    /// <returns>Whether it's excepted.</returns>
    public static bool IsExcepted(IPAddress? address, string? list)
    {
        if (address is null)
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        foreach (var entry in (list ?? string.Empty).Split(['\n', ',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (entry.Contains('/', StringComparison.Ordinal))
            {
                if (IPNetwork.TryParse(entry, out var network) && network.Contains(address))
                {
                    return true;
                }
            }
            else if (IPAddress.TryParse(entry, out var single) && single.Equals(address))
            {
                return true;
            }
        }

        return false;
    }

    // /Videos/{id}/stream, /Videos/{id}/stream.mkv, /Videos/{id}/master.m3u8, /Videos/{id}/main.m3u8,
    // /Videos/{id}/live.m3u8, /Videos/{id}/hls1/..., /Videos/{id}/hls/..., /Audio/{id}/stream..., /Audio/{id}/universal,
    // and the same for audio's HLS (any case)
    [GeneratedRegex(@"^/(videos|audio)/[^/]+/(stream(\.[a-z0-9]+)?|universal(\.[a-z0-9]+)?|master\.m3u8|main\.m3u8|live\.m3u8|hls1/.+|hls/.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StreamPath();
}

/// <summary>Adds <see cref="StreamGuard"/>'s check to Jellyfin's request pipeline, before Jellyfin's own endpoints.</summary>
public sealed class StreamGuardStartupFilter : IStartupFilter
{
    /// <inheritdoc />
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseMiddleware<StreamGuardMiddleware>();
        next(app);
    };
}

/// <summary>The check itself.</summary>
public sealed class StreamGuardMiddleware(RequestDelegate next, ILogger<StreamGuardMiddleware> logger)
{
    private static DateTime _lastLog = DateTime.MinValue;

    /// <summary>Lets a stream request through only with a valid sign-in (or from an excepted address).</summary>
    /// <param name="context">The request.</param>
    /// <param name="authorization">Jellyfin's sign-in reader.</param>
    /// <returns>A task.</returns>
    public async Task InvokeAsync(HttpContext context, IAuthorizationContext authorization)
    {
        var config = Plugin.Instance?.Configuration;
        if (config?.StreamGuardEnabled == false || !StreamGuard.IsStreamPath(context.Request.Path.Value)
            || StreamGuard.IsExcepted(context.Connection.RemoteIpAddress, config?.StreamGuardExceptions))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        // Older apps send the key as api_key, or in X-Emby-Token / X-MediaBrowser-Token, which Jellyfin 12 no longer
        // reads; hand it over in the current form, so a valid key passes however it's sent (and is still checked)
        if (!context.Request.Headers.ContainsKey("Authorization") && LegacyToken(context.Request) is { } legacy)
        {
            context.Request.Headers.Authorization = $"MediaBrowser Token=\"{legacy}\"";
        }

        var signedIn = false;
        try
        {
            var info = await authorization.GetAuthorizationInfo(context).ConfigureAwait(false);
            signedIn = info.IsAuthenticated;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            signedIn = false;
        }

        if (signedIn)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        if (DateTime.UtcNow - _lastLog > TimeSpan.FromMinutes(1))
        {
            _lastLog = DateTime.UtcNow;
            logger.LogWarning("Stingray: refused a stream request without a valid sign-in from {Address} ({Path}). Plugin page > Stream sign-in to change this.", context.Connection.RemoteIpAddress, context.Request.Path.Value);
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
    }

    private static string? LegacyToken(HttpRequest request)
    {
        foreach (var name in new[] { "X-Emby-Token", "X-MediaBrowser-Token" })
        {
            if (request.Headers.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return Clean(value.ToString());
            }
        }

        return request.Query.TryGetValue("api_key", out var key) && !string.IsNullOrWhiteSpace(key) ? Clean(key.ToString()) : null;
    }

    // A token is letters and digits; anything else can't be one (and mustn't reach the header)
    private static string? Clean(string token)
    {
        var t = token.Trim();
        return t.Length is > 0 and <= 128 && t.All(char.IsLetterOrDigit) ? t : null;
    }
}
