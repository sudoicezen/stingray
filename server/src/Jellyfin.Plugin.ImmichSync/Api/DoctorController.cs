using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Diagnostics;
using Jellyfin.Plugin.ImmichSync.Doctor;
using Jellyfin.Plugin.ImmichSync.Live;
using Jellyfin.Plugin.ImmichSync.Playback;
using Jellyfin.Plugin.ImmichSync.Rokus;
using Jellyfin.Plugin.ImmichSync.Updates;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>Crash reports from TVs, the doctor check, and the settings backup.</summary>
[ApiController]
[Route("Stingray")]
public class DoctorController(
    CrashReportService crashes,
    RokuEcp ecp,
    ISessionManager sessions,
    UpdateService updates,
    DispatcharrClient dispatcharr,
    UserPrefService userPrefs,
    IApplicationPaths paths,
    MediaBrowser.Controller.Library.ILibraryManager library,
    MediaBrowser.Controller.MediaSegments.IMediaSegmentManager segments,
    MediaBrowser.Controller.LiveTv.ILiveTvManager liveTv,
    MediaBrowser.Common.Configuration.IConfigurationManager configurationManager,
    Live.OnDemandLibraries onDemandLibraries,
    MediaBrowser.Common.Plugins.IPluginManager pluginManager) : ControllerBase
{
    /// <summary>What a TV sends after a crash (its log already scrubbed of addresses and tokens).</summary>
    public sealed record CrashBody(string? ExitCode, string? When, string? AppVersion, string? Model, string? Firmware, string? Log);

    /// <summary>A TV reports that Stingray crashed in its last session.</summary>
    /// <returns>Nothing.</returns>
    [HttpPost("CrashReports")]
    [Authorize]
    public ActionResult Crash([FromBody] CrashBody body)
    {
        static string Cut(string? s, int max) => (s ?? string.Empty).Length > max ? s![..max] : s ?? string.Empty;
        crashes.Add(new CrashReport(
            DateTimeOffset.UtcNow,
            Cut(User.FindFirst("Jellyfin-Device")?.Value, 80),
            Cut(User.FindFirst("Jellyfin-UserName")?.Value ?? User.Identity?.Name, 80),
            Cut(body.ExitCode, 80),
            Cut(body.AppVersion, 20),
            Cut(body.Model, 40),
            Cut(body.Firmware, 20),
            Cut(body.Log, 4000)));
        return NoContent();
    }

    /// <summary>The doctor check: what isn't working, and how to fix it.</summary>
    /// <returns>Findings, problems first.</returns>
    [HttpGet("Doctor")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> Doctor()
    {
        var ct = HttpContext.RequestAborted;
        var findings = new List<Finding>();
        var newestApp = new[] { updates.Latest?.App, updates.Dropped()?.Version }.Where(v => v is not null).Max();

        var looks = await Task.WhenAll(RokuDirectory.Known(sessions).Select(async r =>
        {
            var who = await ecp.IdentifyAsync(r.Ip, ct).ConfigureAwait(false);
            if (who is null)
            {
                return new RokuLook(r.Ip, r.Name, false, string.Empty, false, null);
            }

            var mode = await ecp.ControlModeAsync(r.Ip, ct).ConfigureAwait(false);
            var version = ReleaseInfo.Parse(await ecp.DevAppVersionAsync(r.Ip, ct).ConfigureAwait(false));
            return new RokuLook(r.Ip, who.Value.Name, true, mode, who.Value.DeveloperMode, version);
        })).ConfigureAwait(false);
        findings.AddRange(DoctorRules.Rokus(looks, newestApp));

        if (dispatcharr.IsConfigured && await dispatcharr.GetStatusAsync(ct).ConfigureAwait(false) is null)
        {
            findings.Add(new Finding("problem", "Dispatcharr isn't answering.", "Check it's running, and the address and API key on the Live TV tab (press Test the Dispatcharr link)."));
        }

        findings.AddRange(SkipIntroFindings());
        try
        {
            findings.AddRange(DoctorRules.LiveTv(await LookAtLiveTvAsync(ct).ConfigureAwait(false)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            findings.Add(new Finding("warning", "The doctor couldn't look at Live TV.", ex.Message));
        }

        try
        {
            var onDemand = onDemandLibraries.Get();
            var introSkipper = pluginManager.Plugins.Any(p => p.Name.Contains("Intro Skipper", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("IntroSkipper", StringComparison.OrdinalIgnoreCase));
            findings.AddRange(DoctorRules.OnDemand(onDemand.Select(l => (l.Name, l.Options?.EnableTrickplayImageExtraction == true || l.Options?.ExtractTrickplayImagesDuringLibraryScan == true, l.Options?.EnableChapterImageExtraction == true || l.Options?.ExtractChapterImagesDuringLibraryScan == true)), introSkipper));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            findings.Add(new Finding("warning", "The doctor couldn't look at the on-demand libraries.", ex.Message));
        }

        findings.AddRange(DoctorRules.Events(Health.Since(TimeSpan.FromDays(1))));
        findings.AddRange(DoctorRules.Crashes(crashes.Recent(TimeSpan.FromDays(7))));

        var config = Plugin.Instance?.Configuration;
        if (config?.UpdateCheckEnabled != false && updates.Latest is null && DateTimeOffset.UtcNow - updates.StartedAt > TimeSpan.FromMinutes(10))
        {
            findings.Add(new Finding("warning", "Stingray Server couldn't ask GitHub for the newest release yet.", "The server needs to reach api.github.com, or drop stingray.zip into the app folder (TVs tab)."));
        }

        var server = ReleaseInfo.Parse(Plugin.Instance?.Version.ToString());
        if (ReleaseInfo.IsNewer(server, updates.Latest?.Server))
        {
            findings.Add(new Finding("warning", $"Stingray Server {updates.Latest!.Server!.ToString(3)} is out (this server has {server!.ToString(3)}).", "Dashboard > Plugins: update it (or Scheduled Tasks > Update Plugins), then restart Jellyfin."));
        }

        if (config?.StreamGuardEnabled == false)
        {
            findings.Add(new Finding("warning", "Video and audio streams answer without a sign-in.", "Jellyfin's stream addresses need no sign-in, and an item's id can be worked out from its file path, so anyone who reaches this server could watch a title whose path they guess. Plugin page > TVs > Stream sign-in: turn it on (add exceptions for players that need them), then restart Jellyfin."));
        }

        var folder = Path.GetFileName(Path.GetDirectoryName(Plugin.Instance?.AssemblyFilePath ?? string.Empty) ?? string.Empty);
        if (DoctorRules.InstalledByHand(folder) is { } byHand)
        {
            findings.Add(byHand);
        }

        if (findings.Count == 0)
        {
            findings.Add(new Finding("ok", "Everything looks fine.", string.Empty));
        }

        return Ok(findings.OrderBy(f => f.Level switch { "problem" => 0, "warning" => 1, _ => 2 }));
    }

    // The 30 newest episodes of each TV library: do any have intro or credits markers?
    private IEnumerable<Finding> SkipIntroFindings()
    {
        var found = new List<Finding>();
        foreach (var folder in library.GetVirtualFolders().Where(f => f.CollectionType == MediaBrowser.Model.Entities.CollectionTypeOptions.tvshows))
        {
            if (!Guid.TryParse(folder.ItemId, out var folderId))
            {
                continue;
            }

            var episodes = library.GetItemList(new MediaBrowser.Controller.Entities.InternalItemsQuery
            {
                IncludeItemTypes = [Jellyfin.Data.Enums.BaseItemKind.Episode],
                AncestorIds = [folderId],
                Recursive = true,
                OrderBy = [(Jellyfin.Data.Enums.ItemSortBy.DateCreated, Jellyfin.Database.Implementations.Enums.SortOrder.Descending)],
                Limit = 30
            });
            if (episodes.Count == 0)
            {
                continue;
            }

            var marked = episodes.Count(e => segments.HasSegments(e.Id));
            var providers = segments.GetSupportedProviders(episodes[0]).Count();
            if (DoctorRules.SkipIntro(folder.Name, episodes.Count, marked, providers) is { } finding)
            {
                found.Add(finding);
            }
        }

        return found;
    }

    /// <summary>A backup of Stingray Server's settings and per-person data, as one file (the Roku developer password isn't in it).</summary>
    /// <returns>JSON to download.</returns>
    [HttpGet("Backup")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult Backup()
    {
        var folder = Path.Combine(paths.PluginConfigurationsPath, "Stingray");
        var files = new JsonObject();
        foreach (var name in BackupFiles)
        {
            var path = Path.Combine(folder, name);
            if (System.IO.File.Exists(path))
            {
                try
                {
                    files[name] = JsonNode.Parse(System.IO.File.ReadAllText(path));
                }
                catch (JsonException)
                {
                }
            }
        }

        var backup = new JsonObject
        {
            ["Kind"] = "Stingray Server backup",
            ["Version"] = Plugin.Instance?.Version.ToString(),
            ["Made"] = DateTimeOffset.UtcNow.ToString("O"),
            ["Settings"] = JsonSerializer.SerializeToNode(Plugin.Instance?.Configuration),
            ["UserPrefs"] = userPrefs.Export(),
            ["Files"] = files
        };
        Response.Headers.ContentDisposition = $"attachment; filename=\"stingray-server-backup-{DateTime.Now:yyyy-MM-dd}.json\"";
        return Content(backup.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), "application/json");
    }

    /// <summary>Restores a backup made by Backup: settings, per-person data and saved lists.</summary>
    /// <returns>Nothing, or why not.</returns>
    [HttpPost("Restore")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> Restore()
    {
        using var reader = new StreamReader(Request.Body);
        var text = await reader.ReadToEndAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        JsonObject? backup;
        try
        {
            backup = JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            backup = null;
        }

        if (backup is null || (string?)backup["Kind"] != "Stingray Server backup" || backup["Settings"] is not JsonObject settings)
        {
            return BadRequest(new { Message = "That isn't a Stingray Server backup." });
        }

        var restored = settings.Deserialize<Configuration.PluginConfiguration>();
        if (restored is null || Plugin.Instance is null)
        {
            return BadRequest(new { Message = "The backup's settings couldn't be read." });
        }

        Plugin.Instance.UpdateConfiguration(restored);
        if (backup["UserPrefs"] is JsonObject prefs)
        {
            userPrefs.Import(prefs);
        }

        if (backup["Files"] is JsonObject files)
        {
            var folder = Path.Combine(paths.PluginConfigurationsPath, "Stingray");
            Directory.CreateDirectory(folder);
            foreach (var (name, value) in files)
            {
                if (BackupFiles.Contains(name) && value is not null)
                {
                    await System.IO.File.WriteAllTextAsync(Path.Combine(folder, name), value.ToJsonString(), HttpContext.RequestAborted).ConfigureAwait(false);
                }
            }
        }

        return Ok(new { Message = "Restored. Restart Jellyfin so every part picks up the restored data." });
    }

    // Saved lists in plugins/configurations/Stingray that belong in a backup (not crash reports or the password)
    private static readonly HashSet<string> BackupFiles = new(StringComparer.Ordinal)
    {
        "multiview-presets.json", "reminders.json", "track-prefs.json"
    };

    /// <summary>Gathers what the Live TV checklist looks at.</summary>
    /// <summary>The Live TV set-up as a checklist, for the plugin page.</summary>
    /// <returns>The steps.</returns>
    [HttpGet("Live/Checklist")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<ActionResult> LiveTvChecklist()
    {
        var options = configurationManager.GetConfiguration<MediaBrowser.Model.LiveTv.LiveTvOptions>("livetv");
        var look = await LookAtLiveTvAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        return Ok(DoctorRules.LiveTvChecklist(look, !string.IsNullOrWhiteSpace(options.RecordingPath), dispatcharr.IsConfigured));
    }

    private async Task<LiveTvLook> LookAtLiveTvAsync(System.Threading.CancellationToken ct)
    {
        var options = configurationManager.GetConfiguration<MediaBrowser.Model.LiveTv.LiveTvOptions>("livetv");
        var tunerTags = Live.ChannelTagger.TunerTags(Plugin.Instance?.Configuration ?? new Configuration.PluginConfiguration());
        var tuners = (options.TunerHosts ?? []).Select(t => (t.FriendlyName ?? t.Url ?? t.Type ?? "tuner", tunerTags.TryGetValue(t.Id ?? string.Empty, out var tags) ? tags.Count : 0)).ToList();
        var channels = library.GetItemList(new MediaBrowser.Controller.Entities.InternalItemsQuery { IncludeItemTypes = [Jellyfin.Data.Enums.BaseItemKind.LiveTvChannel] })
            .OfType<MediaBrowser.Controller.LiveTv.LiveTvChannel>()
            .ToList();
        var now = DateTime.UtcNow;
        var withGuide = library.GetItemList(new MediaBrowser.Controller.Entities.InternalItemsQuery
            {
                IncludeItemTypes = [Jellyfin.Data.Enums.BaseItemKind.LiveTvProgram],
                MinEndDate = now,
                MaxStartDate = now.AddHours(24)
            })
            .OfType<MediaBrowser.Controller.LiveTv.LiveTvProgram>()
            .Select(p => p.ChannelId)
            .ToHashSet();
        // Channel ids carry the tuner they come from (m3u_<tuner>...): duplicates count within one tuner
        var duplicates = channels
            .GroupBy(c => ((c.ExternalId ?? string.Empty).Length > 36 ? c.ExternalId![..36] : string.Empty) + "|" + (c.Name ?? string.Empty).Trim().ToLowerInvariant())
            .Where(g => g.Count() > 1 && !string.IsNullOrWhiteSpace(g.First().Name))
            .Select(g => (g.First().Name!, g.Count()))
            .OrderByDescending(d => d.Item2)
            .ToList();
        var series = (await liveTv.GetSeriesTimers(new MediaBrowser.Model.LiveTv.SeriesTimerQuery(), ct).ConfigureAwait(false)).Items;
        return new LiveTvLook(
            tuners,
            (options.ListingProviders ?? []).Length,
            channels.Count,
            channels.Count(c => !withGuide.Contains(c.Id)),
            channels.Count(c => !c.HasImage(MediaBrowser.Model.Entities.ImageType.Primary, 0)),
            duplicates,
            series.Where(s => !s.RecordNewOnly && !s.SkipEpisodesInLibrary).Select(s => s.Name).ToList(),
            series.Count(s => s.SkipEpisodesInLibrary),
            Plugin.Instance?.Configuration.EpisodeGuardEnabled != false);
    }
}
