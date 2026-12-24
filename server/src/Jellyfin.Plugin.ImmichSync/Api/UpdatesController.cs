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
public class UpdatesController(UpdateService updates, RokuEcp ecp, RokuInstaller installer, DevPasswordStore passwords, ISessionManager sessions) : ControllerBase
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
        var rokus = await Task.WhenAll(KnownRokus().Select(async r =>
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
                r.Added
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
            Rokus = rokus.OrderBy(r => r.Name)
        });
    }

    /// <summary>Checks GitHub now.</summary>
    /// <returns>The update state.</returns>
    [HttpPost("Updates/Check")]
    public async Task<ActionResult> Check()
    {
        await updates.CheckAsync(HttpContext.RequestAborted).ConfigureAwait(false);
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

    // Rokus Stingray has been used on lately, those ticked for the home screen, and those added by address
    private List<(string Ip, string Name, bool Added)> KnownRokus()
    {
        var config = Plugin.Instance?.Configuration;
        var list = sessions.Sessions
            .Where(s => s.Client == "Stingray" && RokuEcp.IsAddress(s.RemoteEndPoint))
            .GroupBy(s => s.RemoteEndPoint)
            .Select(g => (Ip: g.Key, Name: g.OrderByDescending(s => s.LastActivityDate).First().DeviceName, Added: false))
            .ToList();
        foreach (var ip in (config?.RokuDevices ?? []).Concat(config?.HomeScreenRokus ?? []))
        {
            if (list.All(r => r.Ip != ip))
            {
                list.Add((ip, string.Empty, config?.RokuDevices.Contains(ip) == true));
            }
            else if (config?.RokuDevices.Contains(ip) == true)
            {
                var i = list.FindIndex(r => r.Ip == ip);
                list[i] = (list[i].Ip, list[i].Name, true);
            }
        }

        return list;
    }
}
