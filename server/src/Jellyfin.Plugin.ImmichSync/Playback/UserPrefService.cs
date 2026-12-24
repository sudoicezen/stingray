using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Playback;

/// <summary>
/// Per-person Stingray data kept on the server so it follows them to every TV: their Stingray settings (layout,
/// theme...) and the channels they've hidden. One JSON object per user, a few named parts in it.
/// </summary>
public sealed class UserPrefService
{
    /// <summary>The parts a TV may store, and the most each may hold.</summary>
    public static readonly IReadOnlyDictionary<string, int> Parts = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["settings"] = 32 * 1024,
        ["hiddenChannels"] = 64 * 1024,
        ["wishlist"] = 32 * 1024
    };

    private readonly object _lock = new();
    private readonly string _file;
    private readonly ILogger<UserPrefService> _logger;
    private Dictionary<string, Dictionary<string, JsonNode?>> _people;

    public UserPrefService(IApplicationPaths paths, ILogger<UserPrefService> logger)
    {
        _logger = logger;
        _file = Path.Combine(paths.PluginConfigurationsPath, "Stingray", "user-prefs.json");
        _people = Load();
    }

    /// <summary>Whether a value may be stored as that part: a known part, valid JSON, not too big.</summary>
    /// <param name="part">The part's name.</param>
    /// <param name="json">The value as JSON text.</param>
    /// <returns>The parsed value, or null when it may not be stored.</returns>
    public static JsonNode? Check(string part, string? json)
    {
        if (!Parts.TryGetValue(part, out var max) || string.IsNullOrEmpty(json) || json.Length > max)
        {
            return null;
        }

        try
        {
            var node = JsonNode.Parse(json);
            if (part == "wishlist")
            {
                node = CanonicalWishes(node);
            }

            // Settings are an object of simple values; hidden channels a list of ids
            return part switch
            {
                "settings" when node is JsonObject o && o.All(kv => kv.Value is null or JsonValue) => node,
                "hiddenChannels" when node is JsonArray a && a.All(v => v is JsonValue jv && jv.TryGetValue<string>(out var s) && Guid.TryParse(s, out _)) => node,
                // Titles from Seerr not in the library yet: { TmdbId, Type (movie or tv), Title, Year, Poster }
                "wishlist" when node is JsonArray w && w.Count <= 100 && w.All(IsWish) => node,
                _ => null
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static readonly string[] WishKeys = ["TmdbId", "Type", "Title", "Year", "Poster"];

    // Roku's FormatJson may write keys in lower case: give the known ones their usual capitals
    private static JsonNode? CanonicalWishes(JsonNode? node)
    {
        if (node is not JsonArray list)
        {
            return node;
        }

        var result = new JsonArray();
        foreach (var item in list)
        {
            if (item is not JsonObject o)
            {
                result.Add(item?.DeepClone());
                continue;
            }

            var copy = new JsonObject();
            foreach (var (key, value) in o)
            {
                var name = WishKeys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) ?? key;
                copy[name] = value?.DeepClone();
            }

            result.Add(copy);
        }

        return result;
    }

    private static bool IsWish(JsonNode? node) =>
        node is JsonObject o
        && o["TmdbId"] is JsonValue id && id.TryGetValue<int>(out var tmdb) && tmdb > 0
        && o["Type"] is JsonValue t && t.TryGetValue<string>(out var type) && type is "movie" or "tv"
        && o.All(kv => kv.Key is "TmdbId" or "Type" or "Title" or "Year" or "Poster" && kv.Value is JsonValue)
        && (o["Poster"] is not JsonValue p || !p.TryGetValue<string>(out var poster) || poster.Length == 0 || poster.StartsWith("https://image.tmdb.org/", StringComparison.Ordinal));

    public JsonNode? Get(Guid user, string part)
    {
        lock (_lock)
        {
            return _people.TryGetValue(user.ToString("N"), out var parts) && parts.TryGetValue(part, out var value) ? value?.DeepClone() : null;
        }
    }

    public void Set(Guid user, string part, JsonNode value)
    {
        lock (_lock)
        {
            var key = user.ToString("N");
            if (!_people.TryGetValue(key, out var parts))
            {
                parts = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
                _people[key] = parts;
            }

            parts[part] = value.DeepClone();
            Save();
        }
    }

    /// <summary>Everything kept, for the settings backup.</summary>
    /// <returns>A copy.</returns>
    public JsonObject Export()
    {
        lock (_lock)
        {
            var all = new JsonObject();
            foreach (var (user, parts) in _people)
            {
                var o = new JsonObject();
                foreach (var (part, value) in parts)
                {
                    o[part] = value?.DeepClone();
                }

                all[user] = o;
            }

            return all;
        }
    }

    /// <summary>Replaces everything kept, from a settings backup.</summary>
    /// <param name="all">What Export gave.</param>
    public void Import(JsonObject all)
    {
        lock (_lock)
        {
            _people = all.Where(kv => kv.Value is JsonObject)
                .ToDictionary(kv => kv.Key, kv => ((JsonObject)kv.Value!).Where(p => Parts.ContainsKey(p.Key)).ToDictionary(p => p.Key, p => p.Value?.DeepClone(), StringComparer.Ordinal));
            Save();
        }
    }

    private Dictionary<string, Dictionary<string, JsonNode?>> Load()
    {
        try
        {
            if (File.Exists(_file) && JsonNode.Parse(File.ReadAllText(_file)) is JsonObject all)
            {
                return all.Where(kv => kv.Value is JsonObject)
                    .ToDictionary(kv => kv.Key, kv => ((JsonObject)kv.Value!).ToDictionary(p => p.Key, p => p.Value?.DeepClone(), StringComparer.Ordinal));
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not read {File}; starting afresh", _file);
        }

        return [];
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, Export().ToJsonString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save {File}", _file);
        }
    }
}
