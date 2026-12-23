using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Jellyfin.Plugin.ImmichSync.Seerr;

/// <summary>A film or show as the TV shows it.</summary>
public sealed record SeerrTitle(
    int TmdbId,
    string Type,
    string Title,
    string Year,
    string Overview,
    string Poster,
    string Backdrop,
    double Rating,
    string Status,
    string? JellyfinId,
    string Progress = "");

/// <summary>A request as the TV shows it.</summary>
public sealed record SeerrRequest(
    int Id,
    string Status,
    string Type,
    int TmdbId,
    string Title,
    string Year,
    string Poster,
    string Who,
    string Seasons,
    string Availability,
    string? JellyfinId,
    string Added,
    string Progress = "");

/// <summary>Turns Seerr's JSON into the short shapes the TV uses.</summary>
public static class SeerrShapes
{
    private const string PosterBase = "https://image.tmdb.org/t/p/w342";
    private const string BackdropBase = "https://image.tmdb.org/t/p/w1280";

    /// <summary>Seerr's media status (1 unknown, 2 pending, 3 processing, 4 partly available, 5 available, 6 blocklisted, 7 deleted), in words.</summary>
    public static string MediaStatus(int? status) => status switch
    {
        2 => "Requested",
        3 => "Processing",
        4 => "Partly available",
        5 => "Available",
        6 => "Blocked",
        _ => string.Empty
    };

    /// <summary>Seerr's request status (1 pending, 2 approved, 3 declined, 4 failed, 5 completed), in words.</summary>
    public static string RequestStatus(int? status) => status switch
    {
        1 => "Pending approval",
        2 => "Approved",
        3 => "Declined",
        4 => "Failed",
        5 => "Completed",
        _ => string.Empty
    };

    public static string Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;

    public static int? Int(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    public static double Number(JsonNode? node) => node is JsonValue value && value.TryGetValue<double>(out var number) ? number : 0;

    public static string Image(string baseUrl, JsonNode? path)
    {
        var text = Text(path);
        return text.Length == 0 ? string.Empty : baseUrl + text;
    }

    /// <summary>
    /// Download progress from Seerr's mediaInfo.downloadStatus (filled in from Radarr and Sonarr), in words:
    /// "Downloading · 43% · about 20 min left". Empty when nothing is downloading.
    /// </summary>
    public static string Progress(JsonNode? media, DateTimeOffset? now = null)
    {
        if (media?["downloadStatus"] is not JsonArray items || items.Count == 0)
        {
            return string.Empty;
        }

        double size = 0, left = 0;
        DateTimeOffset? finish = null;
        var states = new List<string>();
        foreach (var item in items)
        {
            size += Number(item?["size"]);
            left += Number(item?["sizeLeft"]);
            var state = Text(item?["status"]);
            if (state.Length > 0)
            {
                states.Add(state);
            }

            if (DateTimeOffset.TryParse(Text(item?["estimatedCompletionTime"]), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when)
                && (finish is null || when > finish))
            {
                finish = when;
            }
        }

        // One word for the whole: downloading wins, then queued, then whatever Radarr/Sonarr said
        var word = states.Contains("downloading", StringComparer.OrdinalIgnoreCase) ? "Downloading"
            : states.Contains("queued", StringComparer.OrdinalIgnoreCase) ? "Queued"
            : states.Count > 0 ? char.ToUpperInvariant(states[0][0]) + states[0][1..]
            : "Downloading";
        var parts = new List<string> { word };
        if (size > 0)
        {
            var percent = (int)Math.Clamp(Math.Floor((size - left) / size * 100), 0, 100);
            parts.Add(percent.ToString(CultureInfo.InvariantCulture) + "%");
        }

        if (items.Count > 1)
        {
            parts.Add(items.Count.ToString(CultureInfo.InvariantCulture) + " files");
        }

        if (finish is { } end)
        {
            var minutes = (int)Math.Ceiling((end - (now ?? DateTimeOffset.UtcNow)).TotalMinutes);
            if (minutes > 0)
            {
                parts.Add(minutes < 60 ? $"about {minutes} min left"
                    : minutes < 48 * 60 ? $"about {Math.Round(minutes / 60.0, minutes < 600 ? 1 : 0).ToString(CultureInfo.InvariantCulture)} h left"
                    : $"about {minutes / 1440} days left");
            }
        }

        return string.Join(" · ", parts);
    }

    public static string YearOf(string date) => date.Length >= 4 ? date[..4] : string.Empty;

    /// <summary>A search, discover or details result. Null for people and anything else that isn't a film or show.</summary>
    public static SeerrTitle? Title(JsonNode? node, string? type = null)
    {
        if (node is null)
        {
            return null;
        }

        type ??= Text(node["mediaType"]);
        if (type is not ("movie" or "tv"))
        {
            return null;
        }

        var media = node["mediaInfo"];
        var jellyfinId = Text(media?["jellyfinMediaId"]);
        return new SeerrTitle(
            Int(node["id"]) ?? 0,
            type,
            type == "movie" ? Text(node["title"]) : Text(node["name"]),
            YearOf(type == "movie" ? Text(node["releaseDate"]) : Text(node["firstAirDate"])),
            Text(node["overview"]),
            Image(PosterBase, node["posterPath"]),
            Image(BackdropBase, node["backdropPath"]),
            Math.Round(Number(node["voteAverage"]), 1),
            MediaStatus(Int(media?["status"])),
            jellyfinId.Length > 0 ? jellyfinId : null,
            Progress(media));
    }

    public static List<SeerrTitle> Titles(JsonNode? page)
    {
        var titles = new List<SeerrTitle>();
        if (page?["results"] is JsonArray results)
        {
            foreach (var node in results)
            {
                if (Title(node) is { } title && title.TmdbId > 0)
                {
                    titles.Add(title);
                }
            }
        }

        return titles;
    }

    /// <summary>A request. Seerr's request list has no titles, so the caller passes the film or show's details (may be null).</summary>
    public static SeerrRequest Request(JsonNode node, JsonNode? details)
    {
        var media = node["media"];
        var type = Text(media?["mediaType"]);
        if (type.Length == 0)
        {
            type = Text(node["type"]);
        }

        var seasons = node["seasons"] is JsonArray list
            ? string.Join(", ", list.Select(s => Int(s?["seasonNumber"])).OfType<int>().Order().Select(n => n.ToString(CultureInfo.InvariantCulture)))
            : string.Empty;
        var jellyfinId = Text(media?["jellyfinMediaId"]);
        var title = details is null ? null : Title(details, type);
        return new SeerrRequest(
            Int(node["id"]) ?? 0,
            RequestStatus(Int(node["status"])),
            type,
            Int(media?["tmdbId"]) ?? 0,
            title?.Title ?? "Untitled",
            title?.Year ?? string.Empty,
            title?.Poster ?? string.Empty,
            Text(node["requestedBy"]?["displayName"]),
            seasons,
            MediaStatus(Int(media?["status"])),
            jellyfinId.Length > 0 ? jellyfinId : null,
            Text(node["createdAt"]),
            Progress(media));
    }
}
