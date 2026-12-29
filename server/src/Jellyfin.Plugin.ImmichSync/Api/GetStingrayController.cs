using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Updates;
using MediaBrowser.Controller;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// Get Stingray: a server owner sends people one link (/Stingray/Get). It opens Stingray Web's "Get the TV app" tab
/// (after signing in), which says how to put Stingray on a Roku, with a download that opens on this server (it carries
/// the server's address in stingray-server.json, read once at Stingray's first start). The download itself is open to
/// anyone while it's switched on, because the one-command installer fetches it without signing in.
/// </summary>
[ApiController]
[Route("Stingray/Get")]
[Authorize]
public class GetStingrayController(UpdateService updates, IServerApplicationHost host, MediaBrowser.Controller.QuickConnect.IQuickConnect quickConnect) : ControllerBase
{
    private const string Repo = "https://github.com/sudoicezen/stingray";
    private const string Raw = "https://raw.githubusercontent.com/sudoicezen/stingray/stingray";

    /// <summary>The address people elsewhere reach this server at: the one set on the plugin page, else this request's.</summary>
    /// <returns>The address, without a trailing slash.</returns>
    private string PublicAddress()
    {
        var set = Plugin.Instance?.Configuration.PublicServerUrl;
        if (!string.IsNullOrWhiteSpace(set) && Uri.TryCreate(set.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return uri.ToString().TrimEnd('/');
        }

        return $"{Request.Scheme}://{Request.Host}{Request.PathBase}".TrimEnd('/');
    }

    // The Get page is a tab of Stingray Web, so it goes with it; the download alone stays for the one-command installer
    private static bool Enabled => Plugin.Instance?.Configuration.GetPageEnabled != false && CompanionController.Enabled;

    private static bool DownloadEnabled => Plugin.Instance?.Configuration.GetPageEnabled != false;

    /// <summary>The link people are sent: Stingray Web's "Get the TV app" tab (sign-in first).</summary>
    /// <returns>A redirect.</returns>
    [HttpGet]
    [AllowAnonymous]
    public ActionResult Page() => Enabled ? Redirect($"{Request.PathBase}/Stingray/#/get") : NotFound();

    /// <summary>What Stingray Web's "Get the TV app" tab shows: this server's name and address, the Stingray it hands
    /// out, the install commands and whether Quick Connect is on.</summary>
    /// <returns>The details, or Enabled false.</returns>
    [HttpGet("Info")]
    public async Task<ActionResult> Info()
    {
        if (!Enabled)
        {
            return Ok(new { Enabled = false });
        }

        // Just after a restart the server hasn't asked GitHub yet
        await updates.FreshLatestAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        var address = PublicAddress();
        return Ok(new
        {
            Enabled = true,
            ServerName = string.IsNullOrWhiteSpace(host.FriendlyName) ? "this Jellyfin server" : host.FriendlyName,
            Address = address,
            Version = updates.NewestApp()?.ToString(3),
            Download = $"{Request.PathBase}/Stingray/Get/stingray.zip",
            Sh = GetPage.ShCommand(Raw, address),
            Ps = GetPage.PsCommand(Raw, address),
            QuickConnect = quickConnect.IsEnabled,
            Repo,
            Scripts = $"{Repo}/blob/stingray/tools"
        });
    }

    /// <summary>Stingray, opening on this server the first time.</summary>
    /// <returns>The zip, or 404.</returns>
    [HttpGet("stingray.zip")]
    [AllowAnonymous]
    public async Task<ActionResult> Package()
    {
        if (!DownloadEnabled)
        {
            return NotFound();
        }

        var app = await updates.AppZipAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        if (app is not { } a)
        {
            return NotFound("This server has no copy of Stingray to hand out yet (it gets one from GitHub).");
        }

        var name = string.IsNullOrWhiteSpace(host.FriendlyName) ? string.Empty : host.FriendlyName;
        return File(WithServer(a.Zip, PublicAddress(), name), "application/zip", "stingray.zip");
    }

    /// <summary>The app zip with stingray-server.json added: the server Stingray opens on the first time.</summary>
    /// <param name="zip">The app.</param>
    /// <param name="url">The server's address.</param>
    /// <param name="name">The server's name.</param>
    /// <returns>The new zip.</returns>
    public static byte[] WithServer(byte[] zip, string url, string name)
    {
        using var stream = new MemoryStream();
        stream.Write(zip, 0, zip.Length);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            archive.GetEntry("stingray-server.json")?.Delete();
            var entry = archive.CreateEntry("stingray-server.json", CompressionLevel.Optimal);
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(JsonSerializer.Serialize(new { url, name }));
        }

        return stream.ToArray();
    }
}

/// <summary>The install commands Get Stingray shows (kept apart so they can be tested).</summary>
public static class GetPage
{
    /// <summary>The one-line install for Mac and Linux.</summary>
    /// <param name="raw">Where the install scripts are.</param>
    /// <param name="address">The server's public address.</param>
    /// <returns>The command.</returns>
    public static string ShCommand(string raw, string address) => $"curl -fsSL {raw}/tools/install.sh | bash -s -- --from {address}";

    /// <summary>The one-line install for Windows PowerShell.</summary>
    /// <param name="raw">Where the install scripts are.</param>
    /// <param name="address">The server's public address.</param>
    /// <returns>The command.</returns>
    public static string PsCommand(string raw, string address) => $"& ([scriptblock]::Create((irm {raw}/tools/install.ps1))) -From {address}";
}
