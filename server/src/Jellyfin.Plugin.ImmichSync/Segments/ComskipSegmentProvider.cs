using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaSegments;
using MediaBrowser.Model;
using MediaBrowser.Model.MediaSegments;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Segments;

/// <summary>
/// Advert markers from Comskip. When a recording (or any video) has a Comskip .edl file beside it, its advert
/// breaks become Jellyfin "Commercial" segments, which the apps skip or offer to skip (Stingray: Settings >
/// Playback > Media Segment Actions > Commercial Segments). Without .edl files this does nothing. Stingray Server
/// doesn't run Comskip; run it separately (for example in its own container) on the recordings folder.
/// </summary>
public sealed class ComskipSegmentProvider(ILibraryManager library, ILogger<ComskipSegmentProvider> logger) : IMediaSegmentProvider
{
    public string Name => "Stingray: Comskip advert markers";

    public ValueTask<bool> Supports(BaseItem item) =>
        ValueTask.FromResult(Plugin.Instance?.Configuration.ComskipMarkers != false && EdlFor(item.Path) is not null);

    public Task<IReadOnlyList<MediaSegmentDto>> GetMediaSegments(MediaSegmentGenerationRequest request, CancellationToken cancellationToken)
    {
        IReadOnlyList<MediaSegmentDto> none = [];
        if (Plugin.Instance?.Configuration.ComskipMarkers == false || library.GetItemById(request.ItemId) is not { } item || EdlFor(item.Path) is not { } edl)
        {
            return Task.FromResult(none);
        }

        try
        {
            var segments = Edl.Parse(File.ReadAllLines(edl))
                .Select(b => new MediaSegmentDto { ItemId = request.ItemId, Type = MediaSegmentType.Commercial, StartTicks = b.Start, EndTicks = b.End })
                .ToList();
            logger.LogInformation("{Count} advert breaks from Comskip for {Name}", segments.Count, item.Name);
            return Task.FromResult<IReadOnlyList<MediaSegmentDto>>(segments);
        }
        catch (IOException ex)
        {
            logger.LogWarning(ex, "Could not read {File}", edl);
            return Task.FromResult(none);
        }
    }

    /// <summary>Nothing to clean up: the .edl files belong to Comskip.</summary>
    public Task CleanupExtractedData(Guid itemId, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>The .edl beside a video ("show.ts" -> "show.edl"), or null.</summary>
    public static string? EdlFor(string? videoPath)
    {
        if (string.IsNullOrEmpty(videoPath))
        {
            return null;
        }

        var edl = Path.ChangeExtension(videoPath, ".edl");
        return File.Exists(edl) ? edl : null;
    }
}

/// <summary>Reads EDL files (Comskip's advert lists). No Jellyfin types, so it can be tested on its own.</summary>
public static class Edl
{
    /// <summary>
    /// Advert breaks from an EDL: "start end type" in seconds, one per line. Types 0 (cut) and 3 (commercial break)
    /// are what Comskip writes for adverts; mutes (1) and scene markers (2) are left out. Breaks under a second are
    /// dropped, and overlapping ones joined.
    /// </summary>
    public static List<(long Start, long End)> Parse(IEnumerable<string> lines)
    {
        var breaks = new List<(long Start, long End)>();
        foreach (var line in lines)
        {
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2
                || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var start)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var end))
            {
                continue;
            }

            var type = parts.Length > 2 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var t) ? t : 0;
            if (type is not (0 or 3) || end - start < 1 || start < 0)
            {
                continue;
            }

            breaks.Add(((long)Math.Round(start * TimeSpan.TicksPerSecond), (long)Math.Round(end * TimeSpan.TicksPerSecond)));
        }

        var joined = new List<(long Start, long End)>();
        foreach (var b in breaks.OrderBy(b => b.Start))
        {
            if (joined.Count > 0 && b.Start <= joined[^1].End)
            {
                joined[^1] = (joined[^1].Start, Math.Max(joined[^1].End, b.End));
            }
            else
            {
                joined.Add(b);
            }
        }

        return joined;
    }
}
