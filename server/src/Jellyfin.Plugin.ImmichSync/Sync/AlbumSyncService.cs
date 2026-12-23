using System.Net;
using Jellyfin.Plugin.ImmichSync.Immich;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Sync;

public class AlbumSyncService(
    ImmichClient immich,
    ILibraryManager libraryManager,
    IServerApplicationHost applicationHost,
    IConfigurationManager configurationManager,
    ILogger<AlbumSyncService> logger)
{
    private const int ParallelDownloads = 4;

    /// <summary>Holds the id of the link a folder belongs to, so a link that stops working never loses its photos.</summary>
    private const string MarkerFile = ".immich-link";

    public async Task SyncAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var plugin = Plugin.Instance!;
        var config = plugin.Configuration;
        Directory.CreateDirectory(plugin.SyncRoot);

        // Jellyfin does not scan an empty library folder, so without this file the photos of the last
        // removed link would stay listed.
        var readme = Path.Combine(plugin.SyncRoot, "README.txt");
        if (!File.Exists(readme))
        {
            await File.WriteAllTextAsync(
                readme,
                "Managed by the Immich Sync plugin. Keep this file: Jellyfin ignores changes in an empty library folder.\n",
                cancellationToken).ConfigureAwait(false);
        }

        var problems = new List<string>();
        var changes = 0;
        var failures = 0;

        // A link the administrator removed takes its photos with it. An unreadable link blocks this,
        // because it may be a damaged copy of one that was working.
        var links = ShareLink.ParseValid(config.ShareLinks).DistinctBy(l => l.Id).ToList();
        if (ShareLink.ParseValid(config.ShareLinks).Count() == config.ShareLinks.Length)
        {
            var linkIds = links.Select(l => l.Id).ToHashSet();
            changes += DeleteFolders(plugin.SyncRoot, (_, owner) => !linkIds.Contains(owner));
        }
        else
        {
            problems.Add("At least one entry is not an Immich share link. See the plugin's settings page.");
        }

        var done = 0;
        foreach (var link in links)
        {
            var name = $"Link {link.Id}";
            try
            {
                var album = await immich.GetAlbumAsync(link, cancellationToken).ConfigureAwait(false);
                name = album.AlbumName;
                var assets = await immich.GetAlbumAssetsAsync(link, album.Id, cancellationToken).ConfigureAwait(false);

                var folder = PickFolder(plugin.SyncRoot, album.AlbumName, link.Id);
                var (changed, failed) = await SyncAlbumAsync(folder, link, assets, cancellationToken).ConfigureAwait(false);
                changes += changed + DeleteFolders(plugin.SyncRoot, (path, owner) => owner == link.Id && path != folder);
                failures += failed;
            }
            catch (Exception ex) when (ex is ShareLinkException or HttpRequestException or InvalidDataException or System.Text.Json.JsonException)
            {
                logger.LogError(ex, "Could not read Immich album {Album}. Any photos already copied were kept.", name);
                problems.Add($"{name}: {ex.Message}");
            }

            progress.Report(100.0 * ++done / links.Count);
        }

        logger.LogInformation("Immich sync finished: {Albums} links, {Changes} files changed, {Failures} files failed.", links.Count, changes, failures);

        if (changes > 0)
        {
            if (libraryManager.GetVirtualFolders().Any(f => f.Locations.Any(l => IsSamePath(l, plugin.SyncRoot))))
            {
                libraryManager.QueueLibraryScan();
            }
            else
            {
                logger.LogWarning("No library uses {Folder} yet. Add it as a 'Home Videos and Photos' library.", plugin.SyncRoot);
            }
        }

        if (problems.Count > 0)
        {
            // Makes the scheduled task show as failed, with the reason.
            throw new ShareLinkException(string.Join(" | ", problems));
        }
    }

    /// <summary>Uses the album's name, or adds the link id when another link already owns that folder.</summary>
    public static string PickFolder(string root, string albumName, string linkId)
    {
        var folder = Path.Combine(root, FileNames.AlbumFolder(albumName));
        return !Directory.Exists(folder) || ReadOwner(folder) == linkId ? folder : $"{folder} ({linkId})";
    }

    /// <summary>Removes this plugin's files from matching folders. Folders without a marker are never touched.</summary>
    public static int DeleteFolders(string root, Func<string, string, bool> shouldDelete)
    {
        var deleted = 0;
        foreach (var directory in Directory.GetDirectories(root))
        {
            if (ReadOwner(directory) is not { } owner || !shouldDelete(directory, owner))
            {
                continue;
            }

            deleted += DeleteOwnedFiles(directory, []);
            File.Delete(Path.Combine(directory, MarkerFile));
            if (!Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }

        return deleted;
    }

    public static void ClaimFolder(string directory, string linkId)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, MarkerFile), linkId);
    }

    private static string? ReadOwner(string directory)
    {
        var marker = Path.Combine(directory, MarkerFile);
        return File.Exists(marker) ? File.ReadAllText(marker).Trim() : null;
    }

    private static bool IsSamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.Ordinal);

    private static int DeleteOwnedFiles(string directory, HashSet<string> keep)
    {
        var deleted = 0;
        foreach (var file in Directory.GetFiles(directory))
        {
            var baseName = FileNames.OwnedBaseName(Path.GetFileName(file));
            if (baseName is not null && (!keep.Contains(baseName) || file.EndsWith(".part", StringComparison.Ordinal)))
            {
                File.Delete(file);
                deleted++;
            }
        }

        return deleted;
    }

    private async Task<(int Changed, int Failed)> SyncAlbumAsync(
        string directory, ShareLink link, IReadOnlyList<ImmichAsset> allAssets, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance!.Configuration;

        // Visibility is missing when the link hides metadata, so the moving half of a live photo is also matched by id.
        var liveParts = allAssets.Where(a => a.LivePhotoVideoId is not null).Select(a => a.LivePhotoVideoId!.Value).ToHashSet();
        var assets = allAssets
            .Where(a => a.Visibility is not ("locked" or "hidden") && !liveParts.Contains(a.Id))
            .Where(a => a.Type == "IMAGE" || (a.Type == "VIDEO" && config.SyncVideos))
            .ToList();

        ClaimFolder(directory, link.Id);
        var names = assets.Select(a => FileNames.BaseName(a.Id, a.LocalDateTime)).ToHashSet(StringComparer.Ordinal);
        var changed = DeleteOwnedFiles(directory, names);
        var failed = 0;
        var serverUrl = GetServerUrl(config.JellyfinUrl);

        await Parallel.ForEachAsync(
            assets,
            new ParallelOptions { MaxDegreeOfParallelism = ParallelDownloads, CancellationToken = cancellationToken },
            async (asset, token) =>
            {
                try
                {
                    if (await SyncAssetAsync(directory, link, asset, serverUrl, config.StreamSecret, token).ConfigureAwait(false))
                    {
                        Interlocked.Increment(ref changed);
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or NotSupportedException)
                {
                    Interlocked.Increment(ref failed);
                    logger.LogWarning("Skipped Immich asset {AssetId}: {Reason}", asset.Id, ex.Message);
                }
            }).ConfigureAwait(false);

        return (changed, failed);
    }

    private async Task<bool> SyncAssetAsync(string directory, ShareLink link, ImmichAsset asset, string serverUrl, string secret, CancellationToken cancellationToken)
    {
        var baseName = FileNames.BaseName(asset.Id, asset.LocalDateTime);
        if (asset.Type == "IMAGE")
        {
            return await SyncPreviewAsync(directory, baseName, link, asset, cancellationToken).ConfigureAwait(false);
        }

        var changed = false;
        var strmPath = Path.Combine(directory, baseName + ".strm");
        var videoUrl = StreamLinks.Create(serverUrl, secret, link.Id, asset.Id);
        if (!File.Exists(strmPath) || await File.ReadAllTextAsync(strmPath, cancellationToken).ConfigureAwait(false) != videoUrl)
        {
            await File.WriteAllTextAsync(strmPath, videoUrl, cancellationToken).ConfigureAwait(false);
            changed = true;
        }

        return await SyncPreviewAsync(directory, baseName + "-poster", link, asset, cancellationToken).ConfigureAwait(false) || changed;
    }

    private async Task<bool> SyncPreviewAsync(string directory, string name, ShareLink link, ImmichAsset asset, CancellationToken cancellationToken)
    {
        var revision = FileNames.Revision(asset.UpdatedAt, asset.Thumbhash);
        var existing = new[] { ".jpg", ".webp", ".png" }.Select(e => Path.Combine(directory, name + e)).Where(File.Exists).ToList();
        if (existing.Count == 1 && File.GetLastWriteTimeUtc(existing[0]) == revision)
        {
            return false;
        }

        using var response = await immich.GetPreviewAsync(link, asset.Id, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new IOException("Immich has no preview for it yet.");
        }

        response.EnsureSuccessStatusCode();
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        var extension = FileNames.ImageExtension(mediaType)
            ?? throw new NotSupportedException($"Jellyfin cannot show {mediaType} previews. Set Immich's preview format to JPEG or WebP.");

        var target = Path.Combine(directory, name + extension);
        var partial = Path.Combine(directory, name + ".part");
        var stream = File.Create(partial);
        await using (stream.ConfigureAwait(false))
        {
            await response.Content.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
        }

        File.SetLastWriteTimeUtc(partial, revision);
        File.Move(partial, target, overwrite: true);
        foreach (var old in existing.Where(e => e != target))
        {
            File.Delete(old);
        }

        return true;
    }

    private string GetServerUrl(string configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Address.Normalize(configured, 8096);
        }

        // Jellyfin opens the link itself, and the Roku app replaces loopback with the server address.
        var baseUrl = configurationManager.GetNetworkConfiguration().BaseUrl.Trim('/');
        return $"http://127.0.0.1:{applicationHost.HttpPort}" + (baseUrl.Length == 0 ? string.Empty : "/" + baseUrl);
    }
}
