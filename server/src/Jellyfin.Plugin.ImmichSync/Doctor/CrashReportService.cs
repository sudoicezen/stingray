using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Doctor;

/// <summary>A crash a TV reported (its own log is scrubbed of addresses and tokens before it's sent).</summary>
public sealed record CrashReport(DateTimeOffset At, string Device, string User, string ExitCode, string AppVersion, string Model, string Firmware, string Log);

/// <summary>Keeps the last 50 crash reports from Stingray TVs, and writes each one to Jellyfin's log.</summary>
public sealed class CrashReportService
{
    private readonly object _lock = new();
    private readonly string _file;
    private readonly ILogger<CrashReportService> _logger;
    private List<CrashReport> _reports;

    public CrashReportService(IApplicationPaths paths, ILogger<CrashReportService> logger)
    {
        _logger = logger;
        _file = Path.Combine(paths.PluginConfigurationsPath, "Stingray", "crash-reports.json");
        _reports = Load();
    }

    public IReadOnlyList<CrashReport> Recent(TimeSpan span)
    {
        lock (_lock)
        {
            var from = DateTimeOffset.UtcNow - span;
            return _reports.Where(r => r.At >= from).OrderByDescending(r => r.At).ToList();
        }
    }

    public void Add(CrashReport report)
    {
        var clean = report with { Log = report.Log.Length > 4000 ? report.Log[^4000..] : report.Log };
        _logger.LogWarning("Stingray crashed on {Device} ({Model}, Roku OS {Firmware}, Stingray {Version}): {ExitCode}. Its log:\n{Log}", clean.Device, clean.Model, clean.Firmware, clean.AppVersion, clean.ExitCode, clean.Log);
        lock (_lock)
        {
            _reports.Add(clean);
            if (_reports.Count > 50)
            {
                _reports = _reports.OrderByDescending(r => r.At).Take(50).ToList();
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.WriteAllText(_file, JsonSerializer.Serialize(_reports));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Could not save {File}", _file);
            }
        }
    }

    private List<CrashReport> Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                return JsonSerializer.Deserialize<List<CrashReport>>(File.ReadAllText(_file)) ?? [];
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not read {File}", _file);
        }

        return [];
    }
}
