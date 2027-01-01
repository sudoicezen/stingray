using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.ImmichSync.Live;
using Jellyfin.Plugin.ImmichSync.Stations;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.LiveTv;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Jellyfin.Plugin.ImmichSync.Security;

/// <summary>
/// Stations are Live TV channels, but the owner doesn't want them mixed up with real TV: they stay out of search and
/// out of the recommended-programme lists ("On Now"), and can't be recorded. Enforced here, in front of Jellyfin's own
/// endpoints, so every app (Jellyfin's web page included) follows it. Pure parts are public for tests.
/// </summary>
public static class StationGate
{
    /// <summary>Whether a request's answer should have stations taken out: a search, or the recommended programmes.</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The path.</param>
    /// <param name="query">The query string keys.</param>
    /// <returns>True when it should.</returns>
    public static bool FiltersAnswer(string method, string? path, IEnumerable<string> query)
    {
        if (!HttpMethods.IsGet(method) || string.IsNullOrEmpty(path))
        {
            return false;
        }

        return query.Any(k => string.Equals(k, "searchTerm", StringComparison.OrdinalIgnoreCase))
            || path.EndsWith("/LiveTv/Programs/Recommended", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/Search/Hints", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether a request asks to record (a programme, or a series).</summary>
    /// <param name="method">The HTTP method.</param>
    /// <param name="path">The path.</param>
    /// <returns>True when it does.</returns>
    public static bool IsRecording(string method, string? path) =>
        HttpMethods.IsPost(method) && path is not null
        && (path.EndsWith("/LiveTv/Timers", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/LiveTv/SeriesTimers", StringComparison.OrdinalIgnoreCase));

    /// <summary>Takes stations (their channels and their programmes) out of a JSON answer's item list ("Items" or
    /// "SearchHints"), fixing its count. Returns null when nothing was taken out.</summary>
    /// <param name="json">The answer.</param>
    /// <param name="stations">Station channel ids (no dashes, lower case).</param>
    /// <returns>The new answer, or null.</returns>
    public static string? Without(string json, IReadOnlySet<string> stations)
    {
        if (stations.Count == 0 || string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        JsonArray? list = root as JsonArray;
        var key = root is JsonObject o ? new[] { "Items", "SearchHints" }.FirstOrDefault(k => o[k] is JsonArray) : null;
        if (key is not null)
        {
            list = (JsonArray)root![key]!;
        }

        if (list is null)
        {
            return null;
        }

        var drop = list.Where(n => n is JsonObject item && (Has(item, "ChannelId", stations) || Has(item, "Id", stations) || Has(item, "ItemId", stations))).ToList();
        if (drop.Count == 0)
        {
            return null;
        }

        foreach (var n in drop)
        {
            list.Remove(n);
        }

        if (root is JsonObject obj && obj["TotalRecordCount"] is JsonValue total && total.TryGetValue<int>(out var count))
        {
            obj["TotalRecordCount"] = Math.Max(0, count - drop.Count);
        }

        return root!.ToJsonString();
    }

    /// <summary>The channel a recording request names, from its body (ChannelId), or null.</summary>
    /// <param name="body">The request body.</param>
    /// <returns>The channel id (no dashes, lower case), or null.</returns>
    public static string? ChannelOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("ChannelId", out var c) && c.ValueKind == JsonValueKind.String
                ? Normal(c.GetString())
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>An id without dashes, lower case.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The plain id.</returns>
    public static string Normal(string? id) => (id ?? string.Empty).Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

    private static bool Has(JsonObject item, string field, IReadOnlySet<string> ids) =>
        item[field] is JsonValue v && v.TryGetValue<string>(out var s) && ids.Contains(Normal(s));
}

/// <summary>Adds <see cref="StationGate"/> to Jellyfin's request pipeline.</summary>
public sealed class StationGateStartupFilter : IStartupFilter
{
    /// <inheritdoc />
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.UseMiddleware<StationGateMiddleware>();
        next(app);
    };
}

/// <summary>The gate itself.</summary>
public sealed class StationGateMiddleware(RequestDelegate next)
{
    private static readonly object Lock = new();
    private static HashSet<string> _ids = [];
    private static DateTime _idsAt = DateTime.MinValue;

    /// <summary>Filters searches and recommendations, refuses recordings of stations.</summary>
    /// <param name="context">The request.</param>
    /// <param name="library">The library (the station channels).</param>
    /// <param name="configuration">Jellyfin's configuration (the stations tuner).</param>
    /// <returns>A task.</returns>
    public async Task InvokeAsync(HttpContext context, ILibraryManager library, IConfigurationManager configuration)
    {
        var request = context.Request;
        var path = request.Path.Value;
        var filters = StationGate.FiltersAnswer(request.Method, path, request.Query.Keys);
        var records = StationGate.IsRecording(request.Method, path);
        if ((!filters && !records) || Plugin.Instance is null)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        var stations = StationChannels(library, configuration);
        if (stations.Count == 0)
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        if (records)
        {
            request.EnableBuffering();
            string body;
            using (var reader = new StreamReader(request.Body, leaveOpen: true))
            {
                body = await reader.ReadToEndAsync(context.RequestAborted).ConfigureAwait(false);
            }

            request.Body.Position = 0;
            var channel = StationGate.ChannelOf(body);
            if (channel is null && request.Query.TryGetValue("programId", out var programId))
            {
                channel = ProgramChannel(library, programId.ToString());
            }

            if (channel is not null && stations.Contains(channel))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync("{\"error\":\"Stations can't be recorded: everything on them is already in your library.\"}").ConfigureAwait(false);
                return;
            }

            await next(context).ConfigureAwait(false);
            return;
        }

        // A search or recommendations: take the answer uncompressed, drop stations, pass it on
        request.Headers.Remove("Accept-Encoding");
        var original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = original;
        }

        buffer.Position = 0;
        var isJson = (context.Response.ContentType ?? string.Empty).Contains("json", StringComparison.OrdinalIgnoreCase);
        if (isJson && context.Response.StatusCode == 200)
        {
            var text = await new StreamReader(buffer).ReadToEndAsync(context.RequestAborted).ConfigureAwait(false);
            if (StationGate.Without(text, stations) is { } filtered)
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(filtered);
                context.Response.ContentLength = bytes.Length;
                await original.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
                return;
            }

            buffer.Position = 0;
        }

        await buffer.CopyToAsync(original, context.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>The station channels' ids (no dashes, lower case), read at most every two minutes.</summary>
    /// <param name="library">The library.</param>
    /// <param name="configuration">Jellyfin's configuration.</param>
    /// <returns>The ids.</returns>
    public static HashSet<string> StationChannels(ILibraryManager library, IConfigurationManager configuration)
    {
        lock (Lock)
        {
            if (DateTime.UtcNow - _idsAt < TimeSpan.FromMinutes(2))
            {
                return _ids;
            }
        }

        var ids = new HashSet<string>();
        var tuner = (configuration.GetConfiguration<LiveTvOptions>("livetv").TunerHosts ?? [])
            .FirstOrDefault(h => (h.Url ?? string.Empty).Contains(StationTuner.PathPrefix, StringComparison.OrdinalIgnoreCase));
        if (tuner is not null)
        {
            var prefix = ChannelTagPlan.ChannelIdPrefix(tuner.Type, tuner.Url);
            foreach (var channel in library.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.LiveTvChannel] }))
            {
                if ((channel.ExternalId ?? string.Empty).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    ids.Add(StationGate.Normal(channel.Id.ToString("N")));
                }
            }
        }

        lock (Lock)
        {
            _ids = ids;
            _idsAt = DateTime.UtcNow;
        }

        return ids;
    }

    private static string? ProgramChannel(ILibraryManager library, string programId) =>
        Guid.TryParse(programId, out var id) && library.GetItemById(id) is LiveTvProgram program ? StationGate.Normal(program.ChannelId.ToString("N")) : null;
}
