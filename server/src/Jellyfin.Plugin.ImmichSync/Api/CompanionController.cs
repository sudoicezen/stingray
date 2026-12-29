using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// Stingray Web: the companion web pages (guide, Game Day, teams, local channels, recordings, requests, settings).
/// The page and its files are open to anyone; everything they show comes from the Jellyfin and Stingray APIs with the
/// person's own Jellyfin sign-in, made in the browser.
/// </summary>
[ApiController]
[Route("Stingray/Companion")]
[AllowAnonymous]
public class CompanionController : ControllerBase
{
    private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["index.html"] = "text/html; charset=utf-8",
        ["app.js"] = "text/javascript; charset=utf-8",
        ["app.css"] = "text/css; charset=utf-8",
        ["icon.svg"] = "image/svg+xml",
        ["manifest.webmanifest"] = "application/manifest+json",
        ["sw.js"] = "text/javascript; charset=utf-8",
        ["icon-192.png"] = "image/png",
        ["icon-512.png"] = "image/png",
        ["apple-touch-icon.png"] = "image/png"
    };

    /// <summary>The companion page, at /Stingray/ (its files stay under /Stingray/Companion/).</summary>
    /// <returns>HTML.</returns>
    [HttpGet("/Stingray")]
    public ActionResult Page()
    {
        // Opened as a folder, /Stingray/, so the page's own links (Companion/app.js...) resolve
        if (!(Request.Path.Value ?? string.Empty).EndsWith('/'))
        {
            return Redirect($"{Request.PathBase}{Request.Path}/{Request.QueryString}");
        }

        return Serve("index.html");
    }

    /// <summary>The first address the page had: goes to /Stingray/.</summary>
    /// <returns>A redirect.</returns>
    [HttpGet]
    public ActionResult OldAddress() => Redirect($"{Request.PathBase}/Stingray/{Request.QueryString}");

    /// <summary>One of the companion page's files.</summary>
    /// <param name="file">index.html, app.js, app.css or icon.svg.</param>
    /// <returns>The file.</returns>
    [HttpGet("{file}")]
    public ActionResult File([FromRoute] string file) => Serve(file);

    private ActionResult Serve(string file)
    {
        if (!Files.TryGetValue(file, out var type))
        {
            return NotFound();
        }

        var stream = typeof(Plugin).Assembly.GetManifestResourceStream($"{typeof(Plugin).Namespace}.Companion.{file}");
        if (stream is null)
        {
            return NotFound();
        }

        if (type == "image/png")
        {
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            stream.Dispose();
            Response.Headers.CacheControl = "public, max-age=86400";
            return File(copy.ToArray(), type);
        }

        if (file == "sw.js")
        {
            // The worker lives with the page's files but looks after the whole app at /Stingray/
            Response.Headers["Service-Worker-Allowed"] = $"{Request.PathBase}/Stingray/";
        }

        using var reader = new StreamReader(stream);
        // Always the copy that came with this version of the plugin
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Referrer-Policy"] = "same-origin";
        if (file == "index.html")
        {
            Response.Headers["X-Frame-Options"] = "DENY";
        }

        var text = reader.ReadToEnd();
        if (file == "index.html")
        {
            // The page asks for its files with this version in their address, so an update never shows an old copy
            text = text.Replace("{{v}}", typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "0", StringComparison.Ordinal);
        }

        return Content(text, type);
    }
}
