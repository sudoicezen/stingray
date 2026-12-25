using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.LiveTv;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// The episode guard (see <see cref="EpisodeGuardPlan"/>): series recordings set to skip episodes already in the
/// library record each episode once. Every 10 minutes, and 30 seconds after a recording is scheduled or cancelled.
/// It also makes cancelled series episodes really not record: Jellyfin 12 marks one Cancelled but leaves its start
/// timer running, and it records anyway unless Jellyfin restarts first; saving the timer again stops it.
/// Every airing it cancels or brings back goes into the recording history (why it won't record), for Stingray.
/// </summary>
public sealed class EpisodeGuard(
    ILiveTvManager liveTvManager,
    ILibraryManager libraryManager,
    IConfigurationManager configurationManager,
    ILogger<EpisodeGuard> logger) : BackgroundService
{
    private const int HistoryLength = 300;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly HashSet<string> _disarmed = new(StringComparer.OrdinalIgnoreCase);
    private State? _state;

    /// <summary>Gets what the last pass did.</summary>
    public string LastResult { get; private set; } = string.Empty;

    /// <summary>One airing the guard cancelled or brought back.</summary>
    public sealed class HistoryEntry
    {
        public DateTime At { get; set; }

        public string Action { get; set; } = string.Empty;

        public string Reason { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string? EpisodeTitle { get; set; }

        public int? Season { get; set; }

        public int? Episode { get; set; }

        public DateTime Start { get; set; }

        public string? ChannelName { get; set; }

        public string? ProgramId { get; set; }
    }

    /// <summary>What the guard remembers between passes and restarts.</summary>
    public sealed class State
    {
        /// <summary>Gets or sets guide entries cancelled (id → end), never cancelled twice.</summary>
        public Dictionary<string, DateTime> Cancelled { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets or sets guide entries scheduled again (id → end): each episode is brought back once.</summary>
        public Dictionary<string, DateTime> Restored { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets or sets the airing kept per episode key.</summary>
        public Dictionary<string, KeptAiring> Kept { get; set; } = new(StringComparer.Ordinal);

        /// <summary>Gets or sets the newest decisions first.</summary>
        public List<HistoryEntry> History { get; set; } = [];
    }

    /// <summary>An airing kept for an episode.</summary>
    public sealed class KeptAiring
    {
        public string TimerId { get; set; } = string.Empty;

        public DateTime End { get; set; }
    }

    /// <summary>Gets the recording history, newest first.</summary>
    public IReadOnlyList<HistoryEntry> History => LoadState().History;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        liveTvManager.TimerCreated += (_, _) => Wake();
        liveTvManager.SeriesTimerCreated += (_, _) => Wake();
        liveTvManager.TimerCancelled += (_, _) => Wake();
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(120), stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RunAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Stingray: the episode guard couldn't check the recordings");
                }

                // Every 10 minutes, or 30 seconds after a change to the schedule
                if (await _wake.WaitAsync(TimeSpan.FromMinutes(10), stoppingToken).ConfigureAwait(false))
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken).ConfigureAwait(false);
                    while (_wake.CurrentCount > 0)
                    {
                        await _wake.WaitAsync(stoppingToken).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Wake()
    {
        if (_wake.CurrentCount == 0)
        {
            try
            {
                _wake.Release();
            }
            catch (SemaphoreFullException)
            {
            }
        }
    }

    /// <summary>One pass.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (Plugin.Instance?.Configuration.EpisodeGuardEnabled == false)
        {
            LastResult = "Off.";
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = DateTime.UtcNow;
            var series = (await liveTvManager.GetSeriesTimers(new SeriesTimerQuery(), cancellationToken).ConfigureAwait(false)).Items;
            var timers = (await liveTvManager.GetTimers(new TimerQuery(), cancellationToken).ConfigureAwait(false)).Items;

            // Cancelled series episodes, whoever cancelled them: stop their start timers (once each per run)
            var disarmed = 0;
            foreach (var t in timers.Where(t => t.Status == RecordingStatus.Cancelled && !string.IsNullOrEmpty(t.SeriesTimerId) && t.StartDate > now && !_disarmed.Contains(t.Id)))
            {
                if (await DisarmAsync(t, cancellationToken).ConfigureAwait(false))
                {
                    disarmed++;
                }
            }

            var guarded = series.Where(s => s.SkipEpisodesInLibrary).Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var state = LoadState();
            if (guarded.Count == 0)
            {
                LastResult = disarmed > 0 ? $"No series recordings skip episodes you have. Stopped {disarmed} cancelled episode(s) recording." : "No series recordings skip episodes you have.";
                return;
            }

            var airings = timers.Select(ToAiring).ToList();
            var names = airings.Where(a => a.FromSeries && guarded.Contains(a.SeriesTimerId!)).Select(a => EpisodeGuardPlan.Normalise(a.Series)).Where(n => n.Length > 0).ToHashSet();
            var library = EpisodeGuardPlan.Index(LibraryEpisodes(names));
            var keptBefore = state.Kept.ToDictionary(kv => kv.Key, kv => (kv.Value.TimerId, kv.Value.End), StringComparer.Ordinal);
            var decisions = EpisodeGuardPlan.Plan(airings, guarded, library, state.Cancelled.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase), keptBefore, now, state.Restored.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase));
            var dtoById = timers.ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);

            var cancelled = 0;
            foreach (var (airing, reason) in decisions.Cancel)
            {
                var dto = dtoById[airing.Id];
                try
                {
                    await liveTvManager.CancelTimer(airing.Id).ConfigureAwait(false);
                    await DisarmAsync(dto, cancellationToken).ConfigureAwait(false);
                    if (airing.ProgramId is not null)
                    {
                        state.Cancelled[airing.ProgramId] = airing.End;
                    }

                    AddHistory(state, dto, "Not recording", reason);
                    cancelled++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Stingray: couldn't cancel the recording of {Name} at {Start:u}", airing.Series, airing.Start);
                }
            }

            var restored = 0;
            foreach (var airing in decisions.Restore)
            {
                var dto = dtoById[airing.Id];
                try
                {
                    // Jellyfin schedules a cancelled guide entry again as a one-off
                    await liveTvManager.CreateTimer(dto, cancellationToken).ConfigureAwait(false);
                    if (airing.ProgramId is not null)
                    {
                        state.Restored[airing.ProgramId] = airing.End;
                    }

                    var stub = EpisodeGuardPlan.AnyCopy(airing, library);
                    AddHistory(state, dto, "Recording", stub ? "only an incomplete copy is in the library, so this airing will record" : "the airing chosen before didn't record, so this one will");
                    restored++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Stingray: couldn't schedule {Name} at {Start:u} again", airing.Series, airing.Start);
                }
            }

            state.Kept = decisions.Kept.ToDictionary(kv => kv.Key, kv => new KeptAiring { TimerId = kv.Value.TimerId, End = kv.Value.End }, StringComparer.Ordinal);
            // Forget guide entries long gone
            foreach (var id in state.Cancelled.Where(kv => kv.Value < now.AddDays(-2)).Select(kv => kv.Key).ToList())
            {
                state.Cancelled.Remove(id);
            }

            foreach (var id in state.Restored.Where(kv => kv.Value < now.AddDays(-2)).Select(kv => kv.Key).ToList())
            {
                state.Restored.Remove(id);
            }

            SaveState(state);
            LastResult = $"{guarded.Count} series recording(s) skip episodes you have; {decisions.Kept.Count} episode(s) to record. This pass: {cancelled} airing(s) not recorded, {restored} brought back, {disarmed} cancelled episode(s) stopped.";
            if (cancelled + restored > 0)
            {
                logger.LogInformation("Stingray: {Result}", LastResult);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Saves a cancelled series episode again, which stops the start timer Jellyfin left running.</summary>
    private async Task<bool> DisarmAsync(TimerInfoDto timer, CancellationToken cancellationToken)
    {
        try
        {
            await liveTvManager.UpdateTimer(timer, cancellationToken).ConfigureAwait(false);
            _disarmed.Add(timer.Id);
            return true;
        }
        catch (MediaBrowser.Common.Extensions.ResourceNotFoundException)
        {
            _disarmed.Add(timer.Id);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Stingray: couldn't stop cancelled recording {Name} at {Start:u}", timer.Name, timer.StartDate);
            return false;
        }
    }

    private static EpisodeGuardPlan.Airing ToAiring(TimerInfoDto t)
    {
        var p = t.ProgramInfo;
        return new EpisodeGuardPlan.Airing(
            t.Id,
            t.SeriesTimerId,
            t.ProgramId,
            t.Status.ToString(),
            t.StartDate,
            t.EndDate,
            p?.Name ?? t.Name,
            p?.ParentIndexNumber,
            p?.IndexNumber,
            p?.EpisodeTitle);
    }

    /// <summary>The library's episodes of these series (by normalised name), marking those in the recordings folders.</summary>
    private List<EpisodeGuardPlan.LibraryEpisode> LibraryEpisodes(HashSet<string> names)
    {
        var result = new List<EpisodeGuardPlan.LibraryEpisode>();
        if (names.Count == 0)
        {
            return result;
        }

        var folders = RecordingFolders();
        var shows = libraryManager.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Series], Recursive = true })
            .Where(s => names.Contains(EpisodeGuardPlan.Normalise(s.Name)))
            .ToList();
        foreach (var show in shows)
        {
            var episodes = libraryManager.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.Episode], AncestorIds = [show.Id], IsVirtualItem = false, Recursive = true });
            foreach (var e in episodes.OfType<Episode>())
            {
                var length = e.RunTimeTicks is > 0 ? TimeSpan.FromTicks(e.RunTimeTicks.Value) : (TimeSpan?)null;
                var isRecording = !string.IsNullOrEmpty(e.Path) && folders.Any(f => e.Path.StartsWith(f, StringComparison.Ordinal));
                result.Add(new EpisodeGuardPlan.LibraryEpisode(show.Name, e.ParentIndexNumber, e.IndexNumber, e.Name, length, isRecording));
            }
        }

        return result;
    }

    private List<string> RecordingFolders()
    {
        var options = configurationManager.GetConfiguration<LiveTvOptions>("livetv");
        var folders = new[] { options.RecordingPath, options.SeriesRecordingPath, options.MovieRecordingPath }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!)
            .ToList();
        if (folders.Count == 0)
        {
            folders.Add(Path.Combine(configurationManager.CommonApplicationPaths.DataPath, "livetv", "recordings"));
        }

        return folders.Select(f => Path.TrimEndingDirectorySeparator(f) + Path.DirectorySeparatorChar).ToList();
    }

    private static void AddHistory(State state, TimerInfoDto dto, string action, string reason)
    {
        state.History.Insert(0, new HistoryEntry
        {
            At = DateTime.UtcNow,
            Action = action,
            Reason = reason,
            Name = dto.ProgramInfo?.Name ?? dto.Name ?? string.Empty,
            EpisodeTitle = dto.ProgramInfo?.EpisodeTitle,
            Season = dto.ProgramInfo?.ParentIndexNumber,
            Episode = dto.ProgramInfo?.IndexNumber,
            Start = dto.StartDate,
            ChannelName = dto.ChannelName,
            ProgramId = dto.ProgramId
        });
        if (state.History.Count > HistoryLength)
        {
            state.History.RemoveRange(HistoryLength, state.History.Count - HistoryLength);
        }
    }

    private static string StatePath() => Path.Combine(Plugin.Instance?.DataFolderPath ?? Path.GetTempPath(), "episode-guard.json");

    private State LoadState()
    {
        if (_state is not null)
        {
            return _state;
        }

        try
        {
            var path = StatePath();
            _state = File.Exists(path) ? JsonSerializer.Deserialize<State>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Stingray: couldn't read the episode guard's notes; starting afresh");
        }

        _state ??= new State();
        // Case-insensitive lookups after reading back
        _state.Cancelled = new Dictionary<string, DateTime>(_state.Cancelled, StringComparer.OrdinalIgnoreCase);
        _state.Restored = new Dictionary<string, DateTime>(_state.Restored ?? [], StringComparer.OrdinalIgnoreCase);
        return _state;
    }

    private void SaveState(State state)
    {
        try
        {
            var path = StatePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(state));
            File.Move(temp, path, true);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Stingray: couldn't save the episode guard's notes");
        }
    }
}
