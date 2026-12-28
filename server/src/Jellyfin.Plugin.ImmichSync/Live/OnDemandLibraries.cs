using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// On-demand libraries: films and series from a TV service, as .strm files (each a link to the provider's stream,
/// written by a plugin such as Xtream Library or Dispatcharr's VOD to Media Library). Found by looking: a library
/// whose films and episodes are mostly .strm files is one. Rechecked every 30 minutes.
/// </summary>
public sealed class OnDemandLibraries(ILibraryManager libraryManager)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(30);
    private readonly object _lock = new();
    private IReadOnlyList<Library> _cached = [];
    private DateTime _cachedAt = DateTime.MinValue;

    /// <summary>An on-demand library.</summary>
    /// <param name="Id">The library's id.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="Options">Its options (for the Doctor).</param>
    /// <param name="Locations">Its folders.</param>
    public sealed record Library(Guid Id, string Name, LibraryOptions? Options, IReadOnlyList<string> Locations);

    /// <summary>Whether a sample of a library's file paths is mostly .strm: at least half, from at least 3.</summary>
    /// <param name="paths">File paths of some of its films and episodes.</param>
    /// <returns>Whether it's an on-demand library.</returns>
    public static bool LooksOnDemand(IReadOnlyCollection<string?> paths)
    {
        var files = paths.Where(p => !string.IsNullOrEmpty(p)).ToList();
        return files.Count >= 3 && files.Count(p => p!.EndsWith(".strm", StringComparison.OrdinalIgnoreCase)) * 2 >= files.Count;
    }

    /// <summary>Gets the on-demand libraries.</summary>
    /// <returns>The libraries.</returns>
    public IReadOnlyList<Library> Get()
    {
        lock (_lock)
        {
            if (DateTime.UtcNow - _cachedAt < CacheFor)
            {
                return _cached;
            }
        }

        var found = new List<Library>();
        foreach (var folder in libraryManager.GetVirtualFolders())
        {
            if (!Guid.TryParse(folder.ItemId, out var id))
            {
                continue;
            }

            var sample = libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
                AncestorIds = [id],
                Recursive = true,
                IsVirtualItem = false,
                Limit = 40
            }).Select(i => i.Path).ToList();
            if (LooksOnDemand(sample))
            {
                found.Add(new Library(id, folder.Name, folder.LibraryOptions, folder.Locations ?? []));
            }
        }

        lock (_lock)
        {
            _cached = found;
            _cachedAt = DateTime.UtcNow;
        }

        return found;
    }

    /// <summary>Whether a path is in an on-demand library (a series' folder, or a film's .strm file).</summary>
    /// <param name="path">The path.</param>
    /// <returns>Whether it is.</returns>
    public bool InOnDemand(string? path) =>
        !string.IsNullOrEmpty(path) && (path.EndsWith(".strm", StringComparison.OrdinalIgnoreCase)
            || Get().Any(l => l.Locations.Any(loc => path.StartsWith(loc.TrimEnd('/', '\\') + "/", StringComparison.Ordinal) || path.StartsWith(loc.TrimEnd('/', '\\') + "\\", StringComparison.Ordinal))));

    /// <summary>Films or series with a TMDB id, split into on-demand copies and the library's own.</summary>
    /// <param name="tmdbId">The TMDB id.</param>
    /// <param name="series">Series rather than films.</param>
    /// <returns>The on-demand copy and the own copy, each or null.</returns>
    public (BaseItem? OnDemand, BaseItem? Own) ByTmdb(string tmdbId, bool series)
    {
        var items = libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [series ? BaseItemKind.Series : BaseItemKind.Movie],
            HasAnyProviderId = new Dictionary<string, string> { ["Tmdb"] = tmdbId },
            Recursive = true,
            IsVirtualItem = false
        });
        return (items.FirstOrDefault(i => InOnDemand(i.Path)), items.FirstOrDefault(i => !InOnDemand(i.Path)));
    }

    /// <summary>The other copy of a film or series: the library's own for an on-demand one, or the on-demand one.</summary>
    /// <param name="itemId">A film or series.</param>
    /// <returns>The other copy and whether the item itself is on demand, or null.</returns>
    public (BaseItem Twin, bool IsOnDemand)? Twin(Guid itemId)
    {
        var item = libraryManager.GetItemById(itemId);
        if (item is null || item.GetProviderId("Tmdb") is not { Length: > 0 } tmdb || item is not (MediaBrowser.Controller.Entities.Movies.Movie or MediaBrowser.Controller.Entities.TV.Series))
        {
            return null;
        }

        var onDemand = InOnDemand(item.Path);
        var (vod, own) = ByTmdb(tmdb, item is MediaBrowser.Controller.Entities.TV.Series);
        var twin = onDemand ? own : vod;
        return twin is null || twin.Id == item.Id ? null : (twin, onDemand);
    }

    /// <summary>Whether an item is on demand (a .strm file).</summary>
    /// <param name="itemId">The item.</param>
    /// <returns>Whether it is.</returns>
    public bool IsOnDemand(Guid itemId) =>
        libraryManager.GetItemById(itemId)?.Path is { } path && path.EndsWith(".strm", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The library ids a person's "hide from new arrivals" list should have: with on-demand ones added or taken away.
    /// </summary>
    /// <param name="current">The list now.</param>
    /// <param name="onDemand">The on-demand libraries' ids.</param>
    /// <param name="hide">Whether to hide them.</param>
    /// <returns>The new list.</returns>
    public static string[] LatestExcludes(IEnumerable<string>? current, IEnumerable<Guid> onDemand, bool hide)
    {
        var ids = onDemand.Select(g => g.ToString("N")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = (current ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Replace("-", string.Empty, StringComparison.Ordinal)).ToList();
        list.RemoveAll(ids.Contains);
        if (hide)
        {
            list.AddRange(ids);
        }

        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
