using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Jellyfin.Plugin.ImmichSync.Live;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.LiveTv;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Multiview;

/// <summary>A live Multiview: its channels come from the shared channel pool; this adds the combined grid.</summary>
public sealed class LiveSession
{
    public required Guid Id { get; init; }

    public required string Folder { get; init; }

    public List<Guid> Channels { get; set; } = [];

    /// <summary>Gets or sets the channels the grid was last built with, in order.</summary>
    public List<Guid> GridChannels { get; set; } = [];

    public Process? Grid { get; set; }

    public int GridRevision { get; set; }

    /// <summary>Gets or sets what went wrong with the last change, if it went only partly well.</summary>
    public string? Warning { get; set; }

    /// <summary>Gets or sets which channel the sound comes from (an index into Channels).</summary>
    public int Audio { get; set; }

    /// <summary>Gets or sets a value indicating whether the grid carries every channel's sound as its own soundtrack.</summary>
    public bool AllAudio { get; set; }

    /// <summary>Gets or sets the layout the grid was last built with.</summary>
    public MultiviewLayout? GridLayout { get; set; }

    /// <summary>Gets the channels this Multiview started recording (stopped with it).</summary>
    public HashSet<Guid> Recording { get; } = [];

    public DateTimeOffset LastRequest { get; set; } = DateTimeOffset.UtcNow;

    public SemaphoreSlim Lock { get; } = new(1, 1);

    public string Holder => $"mv:{Id:N}";
}

/// <summary>
/// Multiview that keeps its channels open: Stingray can switch between the grid and any one channel
/// without re-tuning, pause and rewind within the buffer, and record a channel from the buffer onward.
/// The channels are the shared pool's, so a channel already open (on any TV) joins at once, and the
/// channels stay open for a while after Multiview ends.
/// </summary>
public sealed class LiveMultiviewService : IDisposable
{
    private const int MaxSessions = 2;
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<Guid, LiveSession> _sessions = new();
    private readonly ChannelPool _pool;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IApplicationPaths _paths;
    private readonly IServerConfigurationManager _config;
    private readonly ILogger<LiveMultiviewService> _logger;
    private readonly Timer _reaper;

    public LiveMultiviewService(
        ChannelPool pool,
        IMediaEncoder mediaEncoder,
        IApplicationPaths paths,
        IServerConfigurationManager config,
        ILogger<LiveMultiviewService> logger)
    {
        _pool = pool;
        _mediaEncoder = mediaEncoder;
        _paths = paths;
        _config = config;
        _logger = logger;
        _reaper = new Timer(_ => StopIdleSessions(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));

        // No session survives a restart: remove what earlier runs left behind
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Could not remove old Multiview files in {Folder}: {Message}", Root, ex.Message);
        }
    }

    private string Root => Path.Combine(_paths.TempDirectory, "stingray-live");

    private static int BufferSegments => Math.Clamp(Plugin.Instance?.Configuration.MultiviewBufferMinutes ?? 30, 1, 240) * 60 / ChannelPool.SegmentSeconds;

    public LiveSession? Get(Guid id) => _sessions.TryGetValue(id, out var session) ? session : null;

    public ChannelPool Pool => _pool;

    public async Task<LiveSession> StartOrUpdateAsync(Guid? sessionId, IReadOnlyList<Guid> channels, MultiviewLayout layout, int audioFrom, CancellationToken cancellationToken, Viewer? who = null)
    {
        if (channels.Count < 2 || channels.Count > 4)
        {
            throw new ArgumentException("Multiview needs two to four channels.", nameof(channels));
        }

        LiveSession session;
        if (sessionId is { } existingId && _sessions.TryGetValue(existingId, out var existing))
        {
            session = existing;
        }
        else
        {
            foreach (var old in _sessions.Values.OrderBy(s => s.LastRequest).Take(Math.Max(0, _sessions.Count - MaxSessions + 1)))
            {
                Stop(old.Id);
            }

            var id = Guid.NewGuid();
            session = new LiveSession { Id = id, Folder = Path.Combine(Root, id.ToString("N")) };
            Directory.CreateDirectory(session.Folder);
            _sessions[id] = session;
        }

        await session.Lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            session.LastRequest = DateTimeOffset.UtcNow;
            layout = MultiviewLayouts.Fit(layout, channels.Count);

            // Channels no longer shown are let go (they stay open in the pool for a while)
            foreach (var gone in session.Channels.Where(c => !channels.Contains(c)).ToList())
            {
                _pool.Release(gone, session.Holder);
            }

            // If the channel meant to have the sound is left out, the sound stays where it was
            var previousAudio = session.Channels.Count > 0 ? session.Channels[Math.Clamp(session.Audio, 0, session.Channels.Count - 1)] : (Guid?)null;
            session.Channels = channels.ToList();
            session.Warning = null;
            var audioChannel = channels[Math.Clamp(audioFrom, 0, channels.Count - 1)];

            // Every channel at once; one that never delivers is left out, so it doesn't end the whole Multiview
            var keep = ChannelPool.DefaultKeepOpen;
            var results = await Task.WhenAll(channels.Select(async c =>
            {
                try
                {
                    await _pool.AcquireAsync(c, session.Holder, keep, expires: false, cancellationToken, who).ConfigureAwait(false);
                    return (Channel: c, Error: (string?)null);
                }
                catch (InvalidOperationException ex)
                {
                    return (Channel: c, Error: ex.Message);
                }
                catch (ArgumentException ex)
                {
                    return (Channel: c, Error: ex.Message);
                }
            })).ConfigureAwait(false);

            var failed = results.Where(r => r.Error is not null).ToList();
            if (failed.Count > 0)
            {
                session.Channels = session.Channels.Except(failed.Select(f => f.Channel)).ToList();
                var reasons = string.Join(" ", failed.Select(f => f.Error).Distinct());
                _logger.LogInformation("Live Multiview {Id}: left out {Count} channel(s): {Reasons}", session.Id, failed.Count, reasons);
                if (session.Channels.Count < 2)
                {
                    Stop(session.Id);
                    throw new InvalidOperationException(reasons);
                }

                session.Warning = reasons.Replace(" didn't start.", " didn't start, so it was left out.", StringComparison.Ordinal);
                layout = MultiviewLayouts.Fit(layout, session.Channels.Count);
            }

            session.Audio = session.Channels.IndexOf(audioChannel);
            if (session.Audio < 0 && previousAudio is { } before)
            {
                session.Audio = session.Channels.IndexOf(before);
            }

            session.Audio = Math.Max(0, session.Audio);

            // Only the sound changed and the grid already carries every channel's sound: the TV switches
            // soundtracks itself, so the picture keeps playing without a gap
            if (session.AllAudio && session.Grid is { HasExited: false } && session.GridLayout == layout && failed.Count == 0
                && session.GridChannels.SequenceEqual(session.Channels))
            {
                _logger.LogInformation("Live Multiview {Id}: sound from channel {Audio}, no rebuild", session.Id, session.Audio);
                return session;
            }

            // The grid reads the pool's copies, not the sources: changing the layout or the sound only rebuilds
            // the picture, without tuning any channel again
            if (session.Grid is { HasExited: false } oldGrid)
            {
                ChannelPool.Kill(oldGrid);
            }

            session.GridRevision++;
            var gridFolder = Path.Combine(session.Folder, $"grid{session.GridRevision}");
            Directory.CreateDirectory(gridFolder);
            var inputs = session.Channels.Select(c => Path.Combine(_pool.Get(c)!.Folder, "index.m3u8")).ToList();
            var encoder = VideoEncoder.FromJellyfin(_config);
            session.AllAudio = true;
            session.GridLayout = layout;
            session.GridChannels = session.Channels.ToList();
            session.Grid = StartFfmpeg(GridArguments(inputs, layout, session.Audio, gridFolder, encoder, session.AllAudio), $"grid {session.Id:N}");
            _logger.LogInformation("Live Multiview {Id}: {Channels}, {Layout}", session.Id, string.Join(" + ", session.Channels), layout);

            for (var i = 0; i < 120; i++)
            {
                if (GridReady(gridFolder, session.AllAudio))
                {
                    return session;
                }

                if (session.Grid.HasExited)
                {
                    if (session.AllAudio)
                    {
                        // A channel without any sound can't have its own soundtrack: one soundtrack, as before
                        _logger.LogInformation("Live Multiview {Id}: separate soundtracks didn't start; using one soundtrack", session.Id);
                        session.AllAudio = false;
                        session.Grid = StartFfmpeg(GridArguments(inputs, layout, session.Audio, gridFolder, encoder, false), $"grid {session.Id:N}");
                        await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    if (encoder.Kind == VideoEncoder.Cpu)
                    {
                        break;
                    }

                    // The GPU encoder wouldn't start: the CPU instead
                    _logger.LogWarning("Live Multiview {Id}: the {Encoder} encoder didn't start; using the CPU", session.Id, encoder);
                    Diagnostics.Health.Record("encoder", encoder.Kind, "Multiview");
                    encoder = EncoderChoice.Cpu;
                    session.Grid = StartFfmpeg(GridArguments(inputs, layout, session.Audio, gridFolder, encoder, session.AllAudio), $"grid {session.Id:N}");
                }

                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            }

            if (session.Grid.HasExited || !GridReady(gridFolder, session.AllAudio))
            {
                Stop(session.Id);
                throw new InvalidOperationException("The combined stream did not start. One of the channels may be off the air.");
            }

            return session;
        }
        finally
        {
            session.Lock.Release();
        }
    }

    public string GridPath(LiveSession session) => $"grid{session.GridRevision}/" + (session.AllAudio ? MultiviewService.MasterPlaylist : "index.m3u8");

    /// <summary>Whether a grid has its playlists and a couple of segments.</summary>
    public static bool GridReady(string folder, bool allAudio) =>
        allAudio
            ? File.Exists(Path.Combine(folder, MultiviewService.MasterPlaylist)) && File.Exists(Path.Combine(folder, "v.m3u8")) && Directory.GetFiles(folder, "v*.ts").Length >= 2
            : ChannelPool.IsReady(folder);

    public string StartRecording(LiveSession session, Guid channelId)
    {
        if (!session.Channels.Contains(channelId) || _pool.Get(channelId) is not { } channel)
        {
            throw new ArgumentException("That channel is not in this Multiview.", nameof(channelId));
        }

        var file = _pool.StartRecording(channel, RecordingsFolder());
        session.Recording.Add(channelId);
        return file;
    }

    public void StopRecording(LiveSession session, Guid channelId)
    {
        session.Recording.Remove(channelId);
        if (_pool.Get(channelId) is { } channel)
        {
            _pool.FinishRecording(channel);
        }
    }

    public bool IsRecording(Guid channelId) => _pool.Get(channelId)?.IsRecording == true;

    public void Stop(Guid id)
    {
        if (!_sessions.TryRemove(id, out var session))
        {
            return;
        }

        if (session.Grid is not null)
        {
            ChannelPool.Kill(session.Grid);
        }

        // Leaving Multiview ends its recordings (as before); its channels stay open in the pool for a while
        foreach (var channelId in session.Recording)
        {
            if (_pool.Get(channelId) is { } channel)
            {
                _pool.FinishRecording(channel);
            }
        }

        _pool.ReleaseAll(session.Holder);
        _pool.DeleteFolder(session.Folder);
        _logger.LogInformation("Live Multiview {Id} stopped", id);
    }

    public void Dispose()
    {
        _reaper.Dispose();
        foreach (var id in _sessions.Keys)
        {
            Stop(id);
        }
    }

    /// <summary>ffmpeg arguments for one channel (see <see cref="ChannelPool.TapArguments"/>).</summary>
    public static IReadOnlyList<string> TapArguments(string url, string folder, bool copyVideo, int bufferSegments) =>
        ChannelPool.TapArguments(url, folder, copyVideo, bufferSegments);

    /// <summary>The live grid's ffmpeg arguments (public for tests).</summary>
    public static IReadOnlyList<string> GridArguments(IReadOnlyList<string> urls, MultiviewLayout layout, int audioFrom, string folder, EncoderChoice encoder, bool allAudio)
    {
        // The single-use Multiview's arguments, with a long rolling buffer instead of a few segments
        var args = MultiviewService.BuildArguments(urls, layout, audioFrom, folder, encoder, allAudio).ToList();
        var listSize = args.IndexOf("-hls_list_size");
        args[listSize + 1] = BufferSegments.ToString(CultureInfo.InvariantCulture);
        var segment = args.IndexOf("-hls_segment_filename");
        args[segment + 1] = Path.Combine(folder, allAudio ? "%v%06d.ts" : "seg%06d.ts");
        args[^1] = Path.Combine(folder, allAudio ? "%v.m3u8" : "index.m3u8");
        return args;
    }

    private Process StartFfmpeg(IReadOnlyList<string> arguments, string label)
    {
        var start = new ProcessStartInfo(_mediaEncoder.EncoderPath)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("ffmpeg did not start.");
        _ = Task.Run(async () =>
        {
            try
            {
                while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
                {
                    _logger.LogDebug("Live Multiview {Label}: {Line}", label, line);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException)
            {
            }
        });
        return process;
    }

    /// <summary>
    /// Jellyfin's own Live TV recording folder (Dashboard > Live TV > DVR). Stingray Server doesn't change
    /// how Jellyfin works: if that folder isn't set, or Jellyfin's user can't write to it, recording fails
    /// with a message saying so.
    /// </summary>
    private string RecordingsFolder()
    {
        if (_config.GetConfiguration("livetv") is not LiveTvOptions live || string.IsNullOrWhiteSpace(live.RecordingPath))
        {
            throw new InvalidOperationException("No recording folder is set in Jellyfin (Dashboard > Live TV > DVR).");
        }

        if (!IsWritable(live.RecordingPath))
        {
            throw new InvalidOperationException($"Jellyfin can't write to its recording folder ({live.RecordingPath}). Give the user Jellyfin runs as write access to it.");
        }

        return live.RecordingPath;
    }

    private static bool IsWritable(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, $".stingray-{Guid.NewGuid():N}");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void StopIdleSessions()
    {
        foreach (var session in _sessions.Values)
        {
            // A recording keeps going in the pool by itself; the Multiview ends when nobody watches it
            if (DateTimeOffset.UtcNow - session.LastRequest > IdleTimeout)
            {
                session.Recording.Clear();
                Stop(session.Id);
            }
        }
    }
}
