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
        ["icon.svg"] = "image/svg+xml"
    };

    /// <summary>The companion page.</summary>
    /// <returns>HTML.</returns>
    [HttpGet]
    public ActionResult Page()
    {
        // The page's files are named relative to it, so it must be opened as a folder: /Stingray/Companion/
        if (!(Request.Path.Value ?? string.Empty).EndsWith('/'))
        {
            return Redirect($"{Request.PathBase}{Request.Path}/{Request.QueryString}");
        }

        return Serve("index.html");
    }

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

        using var reader = new StreamReader(stream);
        // Always the copy that came with this version of the plugin
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Referrer-Policy"] = "same-origin";
        if (file == "index.html")
        {
            Response.Headers["X-Frame-Options"] = "DENY";
        }

        return Content(reader.ReadToEnd(), type);
    }
}
