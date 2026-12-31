using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Rokus;
using Jellyfin.Plugin.ImmichSync.Updates;
using MediaBrowser.Controller.Session;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>For the settings page: Stingray updates, the house's Rokus, adding one by address, and installing the app on them.</summary>
[ApiController]
[Route("Stingray")]
[Authorize(Policy = "RequiresElevation")]
public class UpdatesController(UpdateService updates, RokuEcp ecp, RokuInstaller installer, DevPasswordStore passwords, ISessionManager sessions, AutoInstallService autoInstall, RokuScanner scanner, MediaBrowser.Common.Configuration.IConfigurationManager configuration) : ControllerBase
{
    /// <summary>What to install: which Rokus, the developer password (empty uses the saved one), and whether to save it.</summary>
    public sealed record InstallBody(List<string> Ips, string? Password, bool Remember);

    /// <summary>The newest release, the dropped app, this plugin's version, and each Roku's Stingray version.</summary>
    /// <returns>The update state.</returns>
    [HttpGet("Updates")]
    public async Task<ActionResult> Get()
    {
        var latest = updates.Latest;
        var dropped = updates.Dropped();
        var newestApp = new[] { latest?.App, dropped?.Version }.Where(v => v is not null).Max();
        var server = ReleaseInfo.Parse(Plugin.Instance?.Version.ToString());
        var rokus = await Task.WhenAll(RokuDirectory.Known(sessions).Select(async r =>
        {
            var who = await ecp.IdentifyAsync(r.Ip, HttpContext.RequestAborted).ConfigureAwait(false);
            var version = who is null ? null : await ecp.DevAppVersionAsync(r.Ip, HttpContext.RequestAborted).ConfigureAwait(false);
            var installed = ReleaseInfo.Parse(version);
            return new
            {
                r.Ip,
                Name = who?.Name ?? r.Name,
                Reachable = who is not null,
                DeveloperMode = who?.DeveloperMode ?? false,
                Version = version,
                Behind = installed is null || ReleaseInfo.IsNewer(installed, newestApp),
                r.Added,
                Auto = autoInstall.LastResult.TryGetValue(r.Ip, out var last) ? last : null
            };
        })).ConfigureAwait(false);

        return Ok(new
        {
            AppLatest = latest?.App.ToString(3),
            ServerLatest = latest?.Server?.ToString(3),
            ServerInstalled = server?.ToString(3),
            ServerBehind = ReleaseInfo.IsNewer(server, latest?.Server),
            ReleaseUrl = latest?.Url,
            CheckedAt = latest?.CheckedAt,
            Dropped = dropped?.Version.ToString(3),
            DropFolder = updates.AppFolder,
            NewestApp = newestApp?.ToString(3),
            PasswordSaved = passwords.HasSaved,
            ServerTime = DateTime.Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            ScanSuggestions = RokuScanner.Suggest(rokus.Select(r => r.Ip)),
            Rokus = rokus.OrderBy(r => r.Name),
            AndroidLatest = updates.NewestAndroid()?.ToString(3),
            // Android TVs can't be asked over the network like a Roku: the ones seen lately, from Jellyfin's sessions
            AndroidTvs = AndroidTvs(updates.NewestAndroid())
        });
    }

    /// <summary>Checks GitHub now.</summary>
    /// <returns>The update state.</returns>
    [HttpPost("Updates/Check")]
    public async Task<ActionResult> Check()
    {
        await updates.CheckAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        await updates.CheckAndroidAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        return await Get().ConfigureAwait(false);
    }

    /// <summary>Adds a Roku by address (a new or replacement TV), after checking it is one.</summary>
    /// <returns>Its name, or why not.</returns>
    [HttpPost("Rokus/Add")]
    public async Task<ActionResult> Add([FromQuery] string ip)
    {
        ip = (ip ?? string.Empty).Trim();
        if (!RokuEcp.IsAddress(ip))
        {
            return BadRequest(new { Message = "Type the Roku's address, such as 192.168.1.50 (Roku: Settings > Network > About)." });
        }

        if (await ecp.IdentifyAsync(ip, HttpContext.RequestAborted).ConfigureAwait(false) is not { } who)
        {
            return BadRequest(new { Message = $"No Roku answered at {ip}. Check the address, and that Settings > System > Advanced system settings > Control by mobile apps is set to Permissive." });
        }

        var config = Plugin.Instance!.Configuration;
        if (!config.RokuDevices.Contains(ip))
        {
            config.RokuDevices.Add(ip);
            Plugin.Instance.SaveConfiguration();
        }

        return Ok(new { Ip = ip, who.Name, who.DeveloperMode });
    }

    /// <summary>Scans a range of addresses for Rokus (Roku's own discovery doesn't cross networks).</summary>
    /// <returns>The Rokus found, and whether each is already known.</returns>
    [HttpPost("Rokus/Scan")]
    public async Task<ActionResult> Scan([FromQuery] string range)
    {
        if (RokuScanner.Expand(range) is not { } addresses)
        {
            return BadRequest(new { Message = $"Give a range such as 192.168.50.0/24 or 192.168.50.10-200 (at most {RokuScanner.MaxAddresses} addresses)." });
        }

        var found = await scanner.ScanAsync(addresses, HttpContext.RequestAborted).ConfigureAwait(false);
        var known = RokuDirectory.Known(sessions).Select(r => r.Ip).ToHashSet();
        return Ok(new { Scanned = addresses.Count, Found = found.Select(f => new { f.Ip, f.Name, f.DeveloperMode, Known = known.Contains(f.Ip) }) });
    }

    /// <summary>Starts scanning the whole network in the background: the known Rokus' networks, then Jellyfin's LAN networks.</summary>
    /// <returns>The scan's state.</returns>
    [HttpPost("Rokus/ScanAll")]
    public ActionResult ScanAll()
    {
        var ranges = RokuScanner.WholeNetwork(RokuDirectory.Known(sessions).Select(r => r.Ip), LanSubnets());
        if (ranges.Count == 0)
        {
            return BadRequest(new { Message = "No networks to scan: set your LAN networks in Dashboard > Networking, or scan a range below." });
        }

        scanner.StartWholeNetwork(ranges);
        return ScanAllStatus();
    }

    /// <summary>How far the whole-network scan has got, and the Rokus found so far.</summary>
    /// <returns>The scan's state, or Running false when none has run.</returns>
    [HttpGet("Rokus/ScanAll")]
    public ActionResult ScanAllStatus()
    {
        var plan = RokuScanner.WholeNetwork(RokuDirectory.Known(sessions).Select(r => r.Ip), LanSubnets());
        if (scanner.Job is not { } job)
        {
            return Ok(new { Running = false, Started = false, Plan = plan });
        }

        var known = RokuDirectory.Known(sessions).Select(r => r.Ip).ToHashSet();
        return Ok(new
        {
            Running = !job.Finished,
            Started = true,
            Plan = plan,
            job.Ranges,
            Done = job.DoneCount,
            job.Total,
            Found = job.Found.OrderBy(f => Version.TryParse(f.Ip, out var v) ? v : new Version()).Select(f => new { f.Ip, f.Name, f.DeveloperMode, Known = known.Contains(f.Ip) })
        });
    }

    /// <summary>Stops the whole-network scan.</summary>
    /// <returns>Nothing.</returns>
    [HttpDelete("Rokus/ScanAll")]
    public ActionResult StopScanAll()
    {
        scanner.Job?.Cancel.Cancel();
        return NoContent();
    }

    private List<object> AndroidTvs(Version? newest) => sessions.Sessions
        .Where(x => (x.Client ?? string.Empty).StartsWith("Stingray Android TV", StringComparison.Ordinal)
            && !(x.Client ?? string.Empty).Contains("(debug)", StringComparison.Ordinal))
        .GroupBy(x => x.DeviceId)
        .Select(g => g.OrderByDescending(x => x.LastActivityDate).First())
        .Select(x => (object)new
        {
            Name = x.DeviceName,
            Version = x.ApplicationVersion,
            Behind = ReleaseInfo.IsNewer(ReleaseInfo.Parse(x.ApplicationVersion), newest),
            LastSeen = x.LastActivityDate
        })
        .ToList();

    private string[] LanSubnets() => (configuration.GetConfiguration("network") as MediaBrowser.Common.Net.NetworkConfiguration)?.LocalNetworkSubnets ?? [];

    /// <summary>Forgets a Roku (also untick it for the home screen).</summary>
    /// <returns>Nothing.</returns>
    [HttpDelete("Rokus/{ip}")]
    public ActionResult Remove(string ip)
    {
        var config = Plugin.Instance!.Configuration;
        if (config.RokuDevices.Remove(ip) | config.HomeScreenRokus.Remove(ip))
        {
            Plugin.Instance.SaveConfiguration();
        }

        return NoContent();
    }

    /// <summary>Installs the newest Stingray app (dropped or from GitHub) on the chosen Rokus.</summary>
    /// <returns>What happened on each.</returns>
    [HttpPost("Rokus/Install")]
    public async Task<ActionResult> Install([FromBody] InstallBody body)
    {
        var password = string.IsNullOrEmpty(body.Password) ? passwords.Load() : body.Password;
        if (string.IsNullOrEmpty(password))
        {
            return BadRequest(new { Message = "Enter the Rokus' developer password (the one set when developer mode was turned on)." });
        }

        var ips = (body.Ips ?? []).Where(RokuEcp.IsAddress).Distinct().ToList();
        if (ips.Count == 0)
        {
            return BadRequest(new { Message = "Choose at least one Roku." });
        }

        (byte[] Zip, Version Version, string From)? app;
        try
        {
            app = await updates.AppZipAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.IO.IOException)
        {
            return StatusCode(502, new { Message = "Couldn't get the app: " + ex.Message });
        }

        if (app is not { } got)
        {
            return BadRequest(new { Message = $"No app to install: GitHub couldn't be reached and no stingray.zip is in {updates.AppFolder}." });
        }

        var results = new List<InstallResult>();
        foreach (var ip in ips)
        {
            results.Add(await installer.InstallAsync(ip, got.Zip, password, HttpContext.RequestAborted).ConfigureAwait(false));
        }

        // Only a password that worked is kept
        if (body.Remember && !string.IsNullOrEmpty(body.Password) && results.Any(r => r.Ok))
        {
            passwords.Save(body.Password);
        }

        return Ok(new { Version = got.Version.ToString(3), got.From, Results = results });
    }

    /// <summary>Forgets the saved developer password.</summary>
    /// <returns>Nothing.</returns>
    [HttpDelete("Rokus/Password")]
    public ActionResult ForgetPassword()
    {
        passwords.Forget();
        return NoContent();
    }
}
