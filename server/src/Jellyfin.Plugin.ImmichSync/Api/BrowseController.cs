using System.Collections.Concurrent;
using Jellyfin.Plugin.ImmichSync.Immich;
using Jellyfin.Plugin.ImmichSync.Sync;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// Lets apps (Stingray on Roku) browse the shared albums straight from Immich, through Jellyfin.
/// Lists need a signed-in Jellyfin user; the image and video links they hand out are signed, because
/// TV image loaders cannot send Jellyfin's auth header.
/// </summary>
[ApiController]
[Route("ImmichSync/Browse")]
public class BrowseController(ImmichClient immich) : ControllerBase
{
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(5);
    private static readonly ConcurrentDictionary<string, (DateTimeOffset Loaded, IReadOnlyList<ImmichAsset> Assets)> AssetCache = new();

    /// <summary>
    /// The album share links the admin saved, for any signed-in user. Stingray loads the albums straight
    /// from Immich with them, so users don't have to type links on a TV remote. A share link is already
    /// meant to be shared; this only hands it to people who can sign in to this server.
    /// </summary>
    /// <returns>The links, one string each.</returns>
    [HttpGet("Links")]
    [Authorize]
    public ActionResult<string[]> GetLinks()
    {
        var links = Plugin.Instance?.Configuration.ShareLinks ?? [];
        return links.Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
    }

    [HttpGet("Albums")]
    [Authorize]
    public async Task<ActionResult> GetAlbums(CancellationToken cancellationToken)
    {
        var config = Plugin.Instance!.Configuration;
        var albums = new List<object>();
        foreach (var link in ShareLink.ParseValid(config.ShareLinks))
        {
            try
            {
                var album = await immich.GetAlbumAsync(link, cancellationToken).ConfigureAwait(false);
                var assets = await GetAssetsAsync(link, album.Id, cancellationToken).ConfigureAwait(false);
                var cover = assets.FirstOrDefault(a => a.Type == "IMAGE") ?? assets.FirstOrDefault();
                albums.Add(new
                {
                    LinkId = link.Id,
                    album.AlbumName,
                    Photos = assets.Count(a => a.Type == "IMAGE"),
                    Videos = assets.Count(a => a.Type == "VIDEO"),
                    Cover = cover is null ? null : ImageUrl(link.Id, cover.Id, "preview")
                });
            }
            catch (ShareLinkException ex)
            {
                albums.Add(new { LinkId = link.Id, AlbumName = (string?)null, Error = ex.Message });
            }
        }

        return Ok(albums);
    }

    /// <summary>Photos and videos of one album, newest first, as Immich shows them.</summary>
    [HttpGet("Albums/{linkId}/Assets")]
    [Authorize]
    public async Task<ActionResult> GetAlbumAssets(string linkId, CancellationToken cancellationToken)
    {
        var link = FindLink(linkId);
        if (link is null)
        {
            return NotFound();
        }

        var album = await immich.GetAlbumAsync(link, cancellationToken).ConfigureAwait(false);
        var assets = await GetAssetsAsync(link, album.Id, cancellationToken).ConfigureAwait(false);
        // Links are relative: the app adds the server address it already uses (works behind proxies too)
        var serverUrl = string.Empty;
        var secret = Plugin.Instance!.Configuration.StreamSecret;
        return Ok(new
        {
            album.AlbumName,
            Items = assets.Select(a => new
            {
                a.Id,
                a.Type,
                Date = a.LocalDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
                Thumbnail = ImageUrl(link.Id, a.Id, "thumbnail"),
                Preview = ImageUrl(link.Id, a.Id, "preview"),
                Video = a.Type == "VIDEO" ? StreamLinks.Create(serverUrl, secret, link.Id, a.Id) : null
            })
        });
    }

    /// <summary>
    /// "On this day": photos and videos from the shared albums taken on this date (month and day, give or take the
    /// set number of days) in earlier years, newest year first. The TV sends its own date, so time zones agree.
    /// Addresses are relative to this server (it fetches the pictures from Immich), so they work wherever the TV is.
    /// </summary>
    /// <returns>Items with how many years ago, or an empty list.</returns>
    [HttpGet("OnThisDay")]
    [Authorize]
    public async Task<ActionResult> GetOnThisDay([FromQuery] int month, [FromQuery] int day, [FromQuery] int year, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance!.Configuration;
        if (!config.OnThisDayEnabled || month is < 1 or > 12 || day is < 1 or > 31)
        {
            return Ok(Array.Empty<object>());
        }

        var window = Math.Clamp(config.OnThisDayDays, 0, 7);
        var found = new Dictionary<Guid, (ImmichAsset Asset, ShareLink Link, string Album)>();
        foreach (var link in ShareLink.ParseValid(config.ShareLinks))
        {
            try
            {
                var album = await immich.GetAlbumAsync(link, cancellationToken).ConfigureAwait(false);
                foreach (var asset in await GetAssetsAsync(link, album.Id, cancellationToken).ConfigureAwait(false))
                {
                    if (asset.LocalDateTime.Year < year && OnThisDay.Matches(asset.LocalDateTime, month, day, window))
                    {
                        found.TryAdd(asset.Id, (asset, link, album.AlbumName));
                    }
                }
            }
            catch (ShareLinkException)
            {
                // A broken link only leaves its album out
            }
        }

        var secret = config.StreamSecret;
        var items = found.Values
            .OrderByDescending(f => f.Asset.LocalDateTime)
            .Take(Math.Clamp(config.OnThisDayMax, 1, 500))
            .Select(f => new
            {
                f.Asset.Id,
                f.Asset.Type,
                Date = f.Asset.LocalDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
                YearsAgo = year - f.Asset.LocalDateTime.Year,
                f.Album,
                Thumbnail = ImageUrl(f.Link.Id, f.Asset.Id, "thumbnail"),
                Preview = ImageUrl(f.Link.Id, f.Asset.Id, "preview"),
                Video = f.Asset.Type == "VIDEO" ? StreamLinks.Create(string.Empty, secret, f.Link.Id, f.Asset.Id) : null
            });
        return Ok(items);
    }

    [HttpGet("Images/{linkId}/{assetId:guid}/{size}/{signature}/image.jpg")]
    [AllowAnonymous]
    public async Task<IActionResult> GetImage(string linkId, Guid assetId, string size, string signature)
    {
        var link = FindLink(linkId);
        if (link is null || size is not ("thumbnail" or "preview")
            || !StreamLinks.IsValid(Plugin.Instance!.Configuration.StreamSecret, linkId, assetId, signature))
        {
            return NotFound();
        }

        using var upstream = await immich.GetImageAsync(link, assetId, size, HttpContext.RequestAborted).ConfigureAwait(false);
        if (!upstream.IsSuccessStatusCode)
        {
            return StatusCode((int)upstream.StatusCode);
        }

        var bytes = await upstream.Content.ReadAsByteArrayAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(bytes, upstream.Content.Headers.ContentType?.ToString() ?? "image/jpeg");
    }

    private static ShareLink? FindLink(string linkId) =>
        ShareLink.ParseValid(Plugin.Instance!.Configuration.ShareLinks).FirstOrDefault(l => l.Id == linkId);

    private static string ImageUrl(string linkId, Guid assetId, string size) =>
        $"/ImmichSync/Browse/Images/{linkId}/{assetId:D}/{size}/"
        + $"{StreamLinks.Sign(Plugin.Instance!.Configuration.StreamSecret, linkId, assetId)}/image.jpg";

    /// <summary>Album contents, newest first, without hidden items or the moving half of live photos. Cached briefly.</summary>
    private async Task<IReadOnlyList<ImmichAsset>> GetAssetsAsync(ShareLink link, Guid albumId, CancellationToken cancellationToken)
    {
        if (AssetCache.TryGetValue(link.Id, out var cached) && DateTimeOffset.UtcNow - cached.Loaded < CacheTime)
        {
            return cached.Assets;
        }

        var all = await immich.GetAlbumAssetsAsync(link, albumId, cancellationToken).ConfigureAwait(false);
        var liveParts = all.Where(a => a.LivePhotoVideoId is not null).Select(a => a.LivePhotoVideoId!.Value).ToHashSet();
        var visible = all
            .Where(a => a.Visibility is not ("locked" or "hidden") && !liveParts.Contains(a.Id))
            .Where(a => a.Type is "IMAGE" or "VIDEO")
            .OrderByDescending(a => a.LocalDateTime)
            .ToList();
        AssetCache[link.Id] = (DateTimeOffset.UtcNow, visible);
        return visible;
    }
}
