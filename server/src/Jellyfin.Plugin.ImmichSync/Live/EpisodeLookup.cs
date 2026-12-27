using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.LiveTv;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// What Stingray shows about episodes beyond Jellyfin's own data: which recordings came out incomplete (judged
/// against how long that show's airings run in the guide), and for a guide entry whether the library has the episode
/// and the episode's other airings with what's set to record. Matching as the episode guard's (<see cref="EpisodeGuardPlan"/>).
/// </summary>
public sealed class EpisodeLookup(ILibraryManager libraryManager, ILiveTvManager liveTvManager, IConfigurationManager configurationManager)
{
    /// <summary>A recording that holds too little of its programme; HaveComplete when a full copy of the episode is in a library.</summary>
    public sealed record Incomplete(Guid Id, int RecordedMinutes, int ExpectedMinutes, bool HaveComplete = false);

    /// <summary>One airing of an episode.</summary>
    public sealed record AiringInfo(string ProgramId, DateTime Start, DateTime End, string? ChannelName, string? ChannelNumber, string? TimerId, string? TimerStatus, bool IsThis);

    /// <summary>An episode as seen from one of its guide entries.</summary>
    public sealed record EpisodeInfo(bool InLibrary, bool IncompleteCopy, IReadOnlyList<AiringInfo> Airings);

    /// <summary>Recordings in the recordings folders holding under 80% of what that show's airings run.</summary>
    public IReadOnlyList<Incomplete> FindIncomplete()
    {
        var folders = EpisodeGuard.RecordingFolders(configurationManager);
        var items = libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Episode, BaseItemKind.Movie, BaseItemKind.Video],
                IsVirtualItem = false,
                Recursive = true
            })
            .Where(i => !string.IsNullOrEmpty(i.Path) && folders.Any(f => i.Path.StartsWith(f, StringComparison.Ordinal)) && i.RunTimeTicks is > 0)
            .ToList();
        var expected = new Dictionary<string, TimeSpan?>(StringComparer.OrdinalIgnoreCase);
        var libraries = new Dictionary<string, ILookup<string, EpisodeGuardPlan.LibraryEpisode>>(StringComparer.OrdinalIgnoreCase);
        var result = new List<Incomplete>();
        foreach (var item in items)
        {
            var name = item is Episode e ? e.SeriesName : item.Name;
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            if (!expected.TryGetValue(name, out var length))
            {
                expected[name] = length = TypicalAiring(name);
            }

            var recorded = TimeSpan.FromTicks(item.RunTimeTicks!.Value);
            if (length is { } full && EpisodeGuardPlan.IsIncomplete(recorded, full))
            {
                result.Add(new Incomplete(item.Id, (int)recorded.TotalMinutes, (int)Math.Round(full.TotalMinutes), HaveComplete(item, name, full, libraries)));
            }
        }

        return result;
    }

    // Whether a full copy of this incomplete recording's episode is in a library (a whole recording, or a copy in
    // another library, the same show under another name included): then the incomplete one can go
    private bool HaveComplete(BaseItem item, string name, TimeSpan full, Dictionary<string, ILookup<string, EpisodeGuardPlan.LibraryEpisode>> libraries)
    {
        if (item is not Episode episode || (episode.IndexNumber is null && string.IsNullOrEmpty(episode.Name)))
        {
            return false;
        }

        var key = EpisodeGuardPlan.Normalise(name);
        if (!libraries.TryGetValue(key, out var library))
        {
            libraries[key] = library = EpisodeGuardPlan.Index(LibraryEpisodes(libraryManager, EpisodeGuard.RecordingFolders(configurationManager), [key]));
        }

        var start = DateTime.UtcNow;
        var airing = new EpisodeGuardPlan.Airing(string.Empty, null, null, EpisodeGuardPlan.New, start, start + full, name, episode.ParentIndexNumber, episode.IndexNumber, episode.IndexNumber is null ? episode.Name : null);
        return EpisodeGuardPlan.InLibrary(airing, library);
    }

    /// <summary>How long a show's airings in the guide usually run (the median), or null when it has none.</summary>
    private TimeSpan? TypicalAiring(string name)
    {
        var lengths = Programmes(name, null).Select(p => (p.EndDate ?? p.StartDate) - p.StartDate).Where(l => l > TimeSpan.Zero).OrderBy(l => l).ToList();
        return lengths.Count == 0 ? null : lengths[lengths.Count / 2];
    }

    private IEnumerable<LiveTvProgram> Programmes(string name, DateTime? endingAfter) =>
        libraryManager.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.LiveTvProgram],
                Name = name,
                MinEndDate = endingAfter,
                Limit = 500
            })
            .OfType<LiveTvProgram>();

    /// <summary>The episode a guide entry shows: in the library or not, and its airings from now on.</summary>
    public async Task<EpisodeInfo?> GetEpisodeAsync(Guid programId, CancellationToken cancellationToken)
    {
        if (libraryManager.GetItemById(programId) is not LiveTvProgram program || string.IsNullOrEmpty(program.Name))
        {
            return null;
        }

        var keys = EpisodeGuardPlan.Keys(program.Name, program.ParentIndexNumber, program.IndexNumber, program.EpisodeTitle);
        var library = EpisodeGuardPlan.Index(LibraryEpisodes(libraryManager, EpisodeGuard.RecordingFolders(configurationManager), [EpisodeGuardPlan.Normalise(program.Name)]));
        var self = new EpisodeGuardPlan.Airing(string.Empty, null, null, EpisodeGuardPlan.New, program.StartDate, program.EndDate ?? program.StartDate, program.Name, program.ParentIndexNumber, program.IndexNumber, program.EpisodeTitle);
        var inLibrary = keys.Count > 0 && EpisodeGuardPlan.InLibrary(self, library);
        var stub = !inLibrary && keys.Count > 0 && EpisodeGuardPlan.AnyCopy(self, library);

        var airings = new List<AiringInfo>();
        if (keys.Count > 0)
        {
            var timers = (await liveTvManager.GetTimers(new TimerQuery(), cancellationToken).ConfigureAwait(false)).Items
                .Where(t => !string.IsNullOrEmpty(t.ProgramId))
                .GroupBy(t => t.ProgramId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var channels = new Dictionary<Guid, LiveTvChannel?>();
            foreach (var p in Programmes(program.Name, DateTime.UtcNow).Where(p => EpisodeGuardPlan.Keys(p.Name, p.ParentIndexNumber, p.IndexNumber, p.EpisodeTitle).Intersect(keys).Any()).OrderBy(p => p.StartDate))
            {
                if (!channels.TryGetValue(p.ChannelId, out var channel))
                {
                    channels[p.ChannelId] = channel = libraryManager.GetItemById(p.ChannelId) as LiveTvChannel;
                }

                var id = p.Id.ToString("N", CultureInfo.InvariantCulture);
                timers.TryGetValue(id, out var timer);
                airings.Add(new AiringInfo(id, p.StartDate, p.EndDate ?? p.StartDate, channel?.Name, channel?.Number, timer?.Id, timer?.Status.ToString(), p.Id == program.Id));
                if (airings.Count == 30)
                {
                    break;
                }
            }
        }

        return new EpisodeInfo(inLibrary, stub, airings);
    }

    /// <summary>The library's episodes of these series (by normalised name), marking those in the recordings folders.</summary>
    public static List<EpisodeGuardPlan.LibraryEpisode> LibraryEpisodes(ILibraryManager libraryManager, IReadOnlyList<string> folders, ICollection<string> names)
    {
        var result = new List<EpisodeGuardPlan.LibraryEpisode>();
        if (names.Count == 0)
        {
            return result;
        }

        var shows = libraryManager.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Series], Recursive = true })
            .ToList();
        var byName = shows.Where(s => names.Contains(EpisodeGuardPlan.Normalise(s.Name))).ToList();

        // The same show can be in the library under another name ("Harry Potter" from the TV library, "Harry Potter and
        // the Philosopher's Stone" as the guide calls it): a series sharing an IMDb, TVDB or TMDB number with one matched
        // by name counts too, its episodes filed under the matched name.
        var matched = byName.Select(s => (Show: s, Name: s.Name)).ToList();
        foreach (var other in shows.Where(s => !byName.Contains(s)))
        {
            var twin = byName.FirstOrDefault(s => EpisodeGuardPlan.SameShow(s.ProviderIds, other.ProviderIds));
            if (twin is not null)
            {
                matched.Add((other, twin.Name));
            }
        }

        foreach (var (show, seriesName) in matched)
        {
            var episodes = libraryManager.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Episode], AncestorIds = [show.Id], IsVirtualItem = false, Recursive = true });
            foreach (var e in episodes.OfType<Episode>())
            {
                var length = e.RunTimeTicks is > 0 ? TimeSpan.FromTicks(e.RunTimeTicks.Value) : (TimeSpan?)null;
                var isRecording = !string.IsNullOrEmpty(e.Path) && folders.Any(f => e.Path.StartsWith(f, StringComparison.Ordinal));
                result.Add(new EpisodeGuardPlan.LibraryEpisode(seriesName, e.ParentIndexNumber, e.IndexNumber, e.Name, length, isRecording));
            }
        }

        return result;
    }
}
