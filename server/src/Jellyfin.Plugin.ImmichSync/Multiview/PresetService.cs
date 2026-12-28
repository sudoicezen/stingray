using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Multiview;

/// <summary>One channel in a saved Multiview line-up.</summary>
public sealed record PresetChannel(string Id, string Title);

/// <summary>A saved Multiview line-up: its name, two to four channels, the layout and whose sound plays.</summary>
public sealed record MultiviewPreset(string Id, string Name, List<PresetChannel> Channels, string Layout, int Audio);

/// <summary>Multiview presets per Jellyfin user, kept on disk, so every TV the person uses has them.</summary>
public sealed class PresetService
{
    private readonly object _lock = new();
    private readonly string _file;
    private readonly ILogger<PresetService> _logger;
    private Dictionary<string, List<MultiviewPreset>> _people;

    public PresetService(IApplicationPaths paths, ILogger<PresetService> logger)
    {
        _logger = logger;
        _file = Path.Combine(paths.PluginConfigurationsPath, "Stingray", "multiview-presets.json");
        _people = Load();
    }

    public const int MaxPresets = 20;

    public IReadOnlyList<MultiviewPreset> List(Guid user)
    {
        lock (_lock)
        {
            return _people.TryGetValue(user.ToString("N"), out var list) ? [.. list] : [];
        }
    }

    /// <summary>Saves a line-up; one with the same name is replaced. Null when it isn't valid or there are too many.</summary>
    public MultiviewPreset? Save(Guid user, string name, List<PresetChannel> channels, string layout, int audio)
    {
        var clean = (name ?? string.Empty).Trim();
        if (clean.Length is 0 or > 40 || channels.Count is < 2 or > 4 || channels.Any(c => !Guid.TryParse(c.Id, out _)))
        {
            return null;
        }

        lock (_lock)
        {
            var key = user.ToString("N");
            if (!_people.TryGetValue(key, out var list))
            {
                list = [];
                _people[key] = list;
            }

            list.RemoveAll(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase));
            if (list.Count >= MaxPresets)
            {
                return null;
            }

            var preset = new MultiviewPreset(Guid.NewGuid().ToString("N")[..12], clean, channels, MultiviewLayouts.Name(MultiviewLayouts.Parse(layout)), Math.Clamp(audio, 0, channels.Count - 1));
            list.Add(preset);
            Save();
            return preset;
        }
    }

    public void Delete(Guid user, string id)
    {
        lock (_lock)
        {
            if (_people.TryGetValue(user.ToString("N"), out var list) && list.RemoveAll(p => p.Id == id) > 0)
            {
                Save();
            }
        }
    }

    private Dictionary<string, List<MultiviewPreset>> Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                return JsonSerializer.Deserialize<Dictionary<string, List<MultiviewPreset>>>(File.ReadAllText(_file)) ?? [];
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
            File.WriteAllText(_file, JsonSerializer.Serialize(_people));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save {File}", _file);
        }
    }
}
