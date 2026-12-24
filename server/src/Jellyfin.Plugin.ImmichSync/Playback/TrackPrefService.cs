using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Playback;

/// <summary>A person's audio and subtitle choice for one show: languages (ISO 639-2, such as "jpn"), or "off" for no subtitles.</summary>
public sealed record TrackPref(string? Audio, string? Subtitle);

/// <summary>Remembers audio and subtitle languages per user and show, so every episode (on every TV) starts that way.</summary>
public sealed class TrackPrefService
{
    private readonly object _lock = new();
    private readonly string _file;
    private readonly ILogger<TrackPrefService> _logger;
    private Dictionary<string, TrackPref> _prefs;

    public TrackPrefService(IApplicationPaths paths, ILogger<TrackPrefService> logger)
    {
        _logger = logger;
        _file = Path.Combine(paths.PluginConfigurationsPath, "Stingray", "track-prefs.json");
        _prefs = Load();
    }

    /// <summary>A language code as stored: 2 to 8 letters, lower case, with ":forced" for a forced subtitle track (only the parts in another language); "off" for subtitles off; null if not valid.</summary>
    /// <param name="value">What the TV sent.</param>
    /// <param name="allowOff">Whether "off" is allowed (subtitles).</param>
    /// <returns>The cleaned value, or null.</returns>
    public static string? Clean(string? value, bool allowOff)
    {
        var v = (value ?? string.Empty).Trim().ToLowerInvariant();
        if (allowOff && v == "off")
        {
            return v;
        }

        var forced = allowOff && v.EndsWith(":forced", StringComparison.Ordinal);
        if (forced)
        {
            v = v[..^7];
        }

        if (v.Length is < 2 or > 8)
        {
            return null;
        }

        foreach (var c in v)
        {
            if (c is not (>= 'a' and <= 'z') and not '-')
            {
                return null;
            }
        }

        return forced ? v + ":forced" : v;
    }

    public TrackPref? Get(Guid user, Guid series)
    {
        lock (_lock)
        {
            return _prefs.TryGetValue(Key(user, series), out var pref) ? pref : null;
        }
    }

    /// <summary>Saves what was chosen; a null part keeps what was saved before.</summary>
    public TrackPref Set(Guid user, Guid series, string? audio, string? subtitle)
    {
        lock (_lock)
        {
            var key = Key(user, series);
            _prefs.TryGetValue(key, out var old);
            var pref = new TrackPref(Clean(audio, false) ?? old?.Audio, Clean(subtitle, true) ?? old?.Subtitle);
            _prefs[key] = pref;
            Save();
            return pref;
        }
    }

    public void Forget(Guid user, Guid series)
    {
        lock (_lock)
        {
            if (_prefs.Remove(Key(user, series)))
            {
                Save();
            }
        }
    }

    private static string Key(Guid user, Guid series) => user.ToString("N") + "|" + series.ToString("N");

    private Dictionary<string, TrackPref> Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                return JsonSerializer.Deserialize<Dictionary<string, TrackPref>>(File.ReadAllText(_file)) ?? [];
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
            File.WriteAllText(_file, JsonSerializer.Serialize(_prefs));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save {File}", _file);
        }
    }
}
