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
/// The Get Stingray page: a server owner sends people one link (/Stingray/Get) that says what Stingray is and how to
/// put it on a Roku, with a download that opens on this server (it carries the server's address in
/// stingray-server.json, read once at Stingray's first start). Open to anyone with the link while it's switched on.
/// </summary>
[ApiController]
[Route("Stingray/Get")]
[AllowAnonymous]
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

    private static bool Enabled => Plugin.Instance?.Configuration.GetPageEnabled != false;

    /// <summary>The page.</summary>
    /// <returns>HTML.</returns>
    [HttpGet]
    [Produces("text/html")]
    public ActionResult Page()
    {
        if (!Enabled)
        {
            return NotFound();
        }

        var address = PublicAddress();
        var name = string.IsNullOrWhiteSpace(host.FriendlyName) ? "this Jellyfin server" : host.FriendlyName;
        var version = updates.NewestApp()?.ToString(3);
        return Content(GetPage.Html(name, address, version, Repo, Raw, $"{Request.PathBase}/Stingray/Get/stingray.zip", quickConnect.IsEnabled), "text/html; charset=utf-8");
    }

    /// <summary>Stingray, opening on this server the first time.</summary>
    /// <returns>The zip, or 404.</returns>
    [HttpGet("stingray.zip")]
    public async Task<ActionResult> Package()
    {
        if (!Enabled)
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

/// <summary>The Get Stingray page's HTML (kept apart so it can be tested).</summary>
public static class GetPage
{
    /// <summary>Builds the page.</summary>
    /// <param name="serverName">The server's name.</param>
    /// <param name="address">Its public address.</param>
    /// <param name="version">The Stingray it hands out, or null.</param>
    /// <param name="repo">The repository.</param>
    /// <param name="raw">Where the install scripts are.</param>
    /// <param name="downloadHref">The download's path on this server.</param>
    /// <param name="quickConnect">Whether the server has Quick Connect on (sign in with a code from a phone).</param>
    /// <returns>HTML.</returns>
    public static string Html(string serverName, string address, string? version, string repo, string raw, string downloadHref, bool quickConnect = false)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var server = E(serverName);
        var addr = E(address);
        var sh = E($"curl -fsSL {raw}/tools/install.sh | bash -s -- --from {address}");
        var ps = E($"& ([scriptblock]::Create((irm {raw}/tools/install.ps1))) -From {address}");
        var download = version is null
            ? "<p class=\"warn\">This server has no copy of Stingray to hand out yet. Try again later, or get it from <a href=\"" + E(repo) + "/releases/latest\">GitHub</a>.</p>"
            : "<p><a class=\"button\" href=\"" + E(downloadHref) + "\" download>Download Stingray " + E(version) + "</a></p>";
        var signIn = quickConnect
            ? "<h2>4. Sign in without typing</h2><div class=\"box\"><ol><li>On the TV, Stingray shows " + server + "'s sign-in: choose <b>Quick Connect</b>. It shows a six-character code.</li><li>On your phone or computer, open <a href=\"" + addr + "\">" + addr + "</a>, sign in, then your profile picture &gt; <b>Quick Connect</b>, and type the code.</li><li>The TV signs in. No password typed with the remote.</li></ol></div>"
            : "<h2>4. Sign in</h2><p>Stingray opens on " + server + "'s sign-in: pick your name and type your password.</p>";
        return $$"""
<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Get Stingray for your Roku</title>
<style>
body{font-family:system-ui,-apple-system,"Segoe UI",Roboto,sans-serif;background:#101418;color:#e8eaed;margin:0;line-height:1.55}
main{max-width:46rem;margin:0 auto;padding:2rem 1.25rem 4rem}
h1{font-size:1.9rem;margin:.2rem 0 .4rem}h2{font-size:1.2rem;margin:2rem 0 .5rem}
.lead{color:#b8c0c8;font-size:1.05rem}.muted{color:#9aa3ab;font-size:.92rem}
ol li{margin:.45rem 0}code,kbd{background:#1d242b;border-radius:4px;padding:.1rem .35rem;font-size:.92em}
pre{background:#1d242b;border-radius:8px;padding:.8rem;overflow-x:auto;white-space:pre-wrap;word-break:break-all}
.button{display:inline-block;background:#3b82f6;color:#fff;text-decoration:none;font-weight:600;padding:.75rem 1.3rem;border-radius:8px;margin:.3rem 0}
.box{background:#161c22;border:1px solid #26303a;border-radius:10px;padding:1rem 1.2rem;margin:1rem 0}
.warn{color:#f5b041}a{color:#7cb3ff}
</style></head><body><main>
<h1>Stingray for Roku</h1>
<p class="lead">A free, open-source app for watching <b>{{server}}</b> on a Roku: a living-room look, a channel guide, recordings, and more. It opens on <b>{{addr}}</b>, so there is nothing to type but your Jellyfin sign-in.</p>
<p class="muted">Stingray isn't in Roku's store: it goes on your Roku in developer mode, which takes about five minutes once. After that it updates itself from this server.</p>

<h2>1. Turn on developer mode</h2>
<div class="box"><ol>
<li>On the Roku remote press: <kbd>Home</kbd> 3 times, <kbd>Up</kbd> 2 times, then <kbd>Right</kbd> <kbd>Left</kbd> <kbd>Right</kbd> <kbd>Left</kbd> <kbd>Right</kbd>.</li>
<li>Choose <b>Enable installer and restart</b>, agree, and <b>choose a password</b>. Write it down: you need it in step 3 and for updates.</li>
<li>Note the address the screen shows, such as <code>http://192.168.1.50</code>. (Later: Roku <b>Settings &gt; Network &gt; About</b>.)</li>
</ol></div>

<h2>2. Download Stingray</h2>
{{download}}
<p class="muted">On a computer or phone on the same Wi-Fi as the Roku.</p>

<h2>3. Put it on the Roku</h2>
<div class="box"><ol>
<li>In a browser on that computer or phone, open the Roku's address from step 1.</li>
<li>Sign in as <code>rokudev</code> with the password you chose.</li>
<li>Press <b>Upload</b>, pick the <code>stingray.zip</code> you downloaded, and press <b>Install</b>. Stingray opens on the TV.</li>
</ol></div>

{{signIn}}

<h2>Or with one command</h2>
<p class="muted">On a computer on the same network as the Roku. The script finds your Roku, asks for the developer password (it doesn't keep it), and installs this server's Stingray. <a href="{{E(repo)}}/blob/stingray/tools">Read the scripts first</a> if you like.</p>
<p><b>Mac or Linux</b> (Terminal):</p><pre>{{sh}}</pre>
<p><b>Windows</b> (PowerShell):</p><pre>{{ps}}</pre>

<h2>Afterwards</h2>
<p>Stingray offers new versions itself when it starts, and <b>Settings &gt; Profile &amp; Notices &gt; Update Stingray</b> checks any time. More about Stingray: <a href="{{E(repo)}}">{{E(repo)}}</a>.</p>

<h2>On a computer or phone</h2>
<p><a href="{{addr}}/Stingray/Companion">Stingray Web</a> has the guide, Game Day, your teams and local channels, recordings and requests, and sends what you pick to your TV. Sign in with the same Jellyfin account.</p>
</main></body></html>
""";
    }
}
