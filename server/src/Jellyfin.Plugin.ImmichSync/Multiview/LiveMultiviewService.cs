using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.LiveTv;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Multiview;

/// <summary>One channel of a live Multiview: a copy of its stream with a rolling buffer.</summary>
public sealed class ChannelTap
{
    public required Guid ChannelId { get; init; }

    public required string Name { get; init; }

    public required string Folder { get; init; }

    public required Process Ffmpeg { get; init; }

    public Process? Recorder { get; set; }

    public string? RecordingFile { get; set; }
}

/// <summary>A live Multiview: every channel tapped once and kept open, plus the combined grid.</summary>
public sealed class LiveSession
{
    public required Guid Id { get; init; }

    public required string Folder { get; init; }

    public Dictionary<Guid, ChannelTap> Taps { get; } = [];

    public List<Guid> Channels { get; set; } = [];

    public Process? Grid { get; set; }

    public int GridRevision { get; set; }

    /// <summary>Gets or sets what went wrong with the last change, if it went only partly well.</summary>
    public string? Warning { get; set; }

    /// <summary>Gets or sets which channel the sound comes from (an index into Channels).</summary>
    public int Audio { get; set; }

    public DateTimeOffset LastRequest { get; set; } = DateTimeOffset.UtcNow;

    public SemaphoreSlim Lock { get; } = new(1, 1);

    public bool IsRecording => Taps.Values.Any(t => t.Recorder is { HasExited: false });
}

/// <summary>
/// Multiview that keeps its channels open: Stingray can switch between the grid and any one channel
/// without re-tuning, pause and rewind within the buffer, and record a channel from the buffer onward.
/// </summary>
public sealed class LiveMultiviewService : IDisposable
{
    private const int MaxSessions = 2;
    private const int SegmentSeconds = 2;
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MaxRecording = TimeSpan.FromHours(4);

    private readonly ConcurrentDictionary<Guid, LiveSession> _sessions = new();
    private readonly MultiviewService _multiview;
    private readonly ILibraryManager _libraryManager;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IApplicationPaths _paths;
    private readonly IServerConfigurationManager _config;
    private readonly ILogger<LiveMultiviewService> _logger;
    private readonly Timer _reaper;

    public LiveMultiviewService(
        MultiviewService multiview,
        ILibraryManager libraryManager,
        IMediaEncoder mediaEncoder,
        IApplicationPaths paths,
        IServerConfigurationManager config,
        ILogger<LiveMultiviewService> logger)
    {
        _multiview = multiview;
        _libraryManager = libraryManager;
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

    private static int BufferSegments => Math.Clamp(Plugin.Instance?.Configuration.MultiviewBufferMinutes ?? 30, 1, 240) * 60 / SegmentSeconds;

    public LiveSession? Get(Guid id) => _sessions.TryGetValue(id, out var session) ? session : null;

    /// <summary>Starts a session, or changes the channels, layout or sound of one that is running.</summary>
    public async Task<LiveSession> StartOrUpdateAsync(Guid? sessionId, IReadOnlyList<Guid> channels, MultiviewLayout layout, int audioFrom, CancellationToken cancellationToken)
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
            if (channels.Count > 2)
            {
                layout = MultiviewLayout.Quad;
            }

            // Channels no longer shown stop (unless they are recording); new ones are tapped
            foreach (var gone in session.Taps.Keys.Where(c => !channels.Contains(c)).ToList())
            {
                if (session.Taps[gone].Recorder is not { HasExited: false })
                {
                    StopTap(session.Taps[gone]);
                    session.Taps.Remove(gone);
                }
            }

            var urls = new List<string>();
            foreach (var channel in channels)
            {
                var url = await _multiview.GetStreamUrlAsync(channel, cancellationToken).ConfigureAwait(false);
                urls.Add(url);
                if (!session.Taps.ContainsKey(channel))
                {
                    session.Taps[channel] = StartTap(session, channel, url);
                }
            }

            session.Channels = channels.ToList();
            session.Warning = null;
            var audioChannel = channels[Math.Clamp(audioFrom, 0, channels.Count - 1)];

            // First wait until every channel delivers (some sources take up to two minutes). A channel whose
            // copy stops (a source the copy can't handle) is started again, converted instead of copied.
            var retried = new HashSet<Guid>();
            for (var i = 0; i < 300 && !session.Channels.All(c => IsReady(session.Taps[c].Folder)); i++)
            {
                for (var c = 0; c < session.Channels.Count; c++)
                {
                    var channel = session.Channels[c];
                    var tap = session.Taps[channel];
                    if (tap.Ffmpeg.HasExited && retried.Add(channel))
                    {
                        _logger.LogInformation("Live Multiview {Id}: copying {Channel} failed, converting it instead", session.Id, tap.Name);
                        session.Taps[channel] = StartTap(session, channel, urls[c], copyVideo: false);
                    }
                }

                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            }

            // A channel that never delivered is left out, so one bad channel doesn't end the whole Multiview
            var failed = session.Channels.Where(c => !IsReady(session.Taps[c].Folder)).ToList();
            if (failed.Count > 0)
            {
                var names = string.Join(", ", failed.Select(c => session.Taps[c].Name));
                _logger.LogInformation("Live Multiview {Id}: {Names} did not start, leaving out", session.Id, names);
                foreach (var channel in failed)
                {
                    if (session.Taps[channel].Recorder is not { HasExited: false })
                    {
                        StopTap(session.Taps[channel]);
                        session.Taps.Remove(channel);
                    }
                }

                session.Channels = session.Channels.Except(failed).ToList();
                if (session.Channels.Count < 2)
                {
                    Stop(session.Id);
                    throw new InvalidOperationException($"{names} didn't start. The TV source may be busy (some allow only a few channels at once) or off the air.");
                }

                session.Warning = $"{names} didn't start, so it was left out. The TV source may be busy or off the air.";
                if (session.Channels.Count == 2 && layout == MultiviewLayout.Quad)
                {
                    layout = MultiviewLayout.SideBySide;
                }
            }

            session.Audio = Math.Max(0, session.Channels.IndexOf(audioChannel));

            // The grid reads the copies, not the sources: changing the layout or the sound only rebuilds the
            // picture, without tuning any channel again
            if (session.Grid is { HasExited: false } oldGrid)
            {
                Kill(oldGrid);
            }

            session.GridRevision++;
            var gridFolder = Path.Combine(session.Folder, $"grid{session.GridRevision}");
            Directory.CreateDirectory(gridFolder);
            var inputs = session.Channels.Select(c => Path.Combine(session.Taps[c].Folder, "index.m3u8")).ToList();
            session.Grid = StartFfmpeg(GridArguments(inputs, layout, session.Audio, gridFolder), $"grid {session.Id:N}");
            _logger.LogInformation("Live Multiview {Id}: {Channels}, {Layout}", session.Id, string.Join(" + ", session.Channels), layout);

            for (var i = 0; i < 120; i++)
            {
                if (IsReady(gridFolder))
                {
                    return session;
                }

                if (session.Grid.HasExited)
                {
                    break;
                }

                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            }

            if (session.Grid.HasExited || !IsReady(gridFolder))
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

    public string GridPath(LiveSession session) => $"grid{session.GridRevision}/index.m3u8";

    public static string TapPath(Guid channelId) => $"c{channelId:N}/index.m3u8";

    /// <summary>Records a channel from the start of its buffer until StopRecording (or the session ends).</summary>
    public string StartRecording(LiveSession session, Guid channelId)
    {
        if (!session.Taps.TryGetValue(channelId, out var tap))
        {
            throw new ArgumentException("That channel is not in this Multiview.", nameof(channelId));
        }

        if (tap.Recorder is { HasExited: false })
        {
            return tap.RecordingFile!;
        }

        var folder = RecordingsFolder();
        var safeName = string.Concat(tap.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
        var file = Path.Combine(folder, $"{safeName} {DateTime.Now.ToString("yyyy-MM-dd HH.mm", CultureInfo.InvariantCulture)}.ts");
        var args = new List<string>
        {
            "-hide_banner", "-loglevel", "warning",
            "-live_start_index", "0",
            "-i", Path.Combine(tap.Folder, "index.m3u8"),
            "-map", "0", "-c", "copy", "-f", "mpegts", file
        };
        tap.Recorder = StartFfmpeg(args, $"record {channelId:N}", redirectInput: true);
        tap.RecordingFile = file;
        // A recorder that stops at once could not write the file: say so instead of claiming success
        if (tap.Recorder.WaitForExit(1500))
        {
            tap.Recorder.Dispose();
            tap.Recorder = null;
            throw new InvalidOperationException($"Recording could not start (folder {folder}).");
        }

        _logger.LogInformation("Live Multiview {Id}: recording {Channel} to {File}", session.Id, tap.Name, file);
        return file;
    }

    public void StopRecording(LiveSession session, Guid channelId)
    {
        if (session.Taps.TryGetValue(channelId, out var tap))
        {
            FinishRecording(tap);
        }
    }

    public void Stop(Guid id)
    {
        if (!_sessions.TryRemove(id, out var session))
        {
            return;
        }

        if (session.Grid is not null)
        {
            Kill(session.Grid);
        }

        foreach (var tap in session.Taps.Values)
        {
            FinishRecording(tap);
            StopTap(tap);
        }

        DeleteFolder(session.Folder);
        _logger.LogInformation("Live Multiview {Id} stopped", id);
    }

    // ffmpeg may still be writing a last file just after it is stopped: try again a little later
    private void DeleteFolder(string folder)
    {
        _ = Task.Run(async () =>
        {
            for (var attempt = 0; attempt < 5 && Directory.Exists(folder); attempt++)
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                }
            }

            if (Directory.Exists(folder))
            {
                _logger.LogWarning("Could not remove Multiview files in {Folder}", folder);
            }
        });
    }

    public void Dispose()
    {
        _reaper.Dispose();
        foreach (var id in _sessions.Keys)
        {
            Stop(id);
        }
    }

    /// <summary>ffmpeg arguments for one channel: video as it is (or re-encoded), audio as stereo AAC, HLS with a rolling buffer.</summary>
    public static IReadOnlyList<string> TapArguments(string url, string folder, bool copyVideo, int bufferSegments)
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "warning" };
        if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            args.AddRange(["-reconnect", "1", "-reconnect_streamed", "1", "-reconnect_delay_max", "5"]);
        }

        // igndts/discardcorrupt: some sources send packets without timestamps, which a straight copy can't take
        args.AddRange(["-fflags", "+genpts+discardcorrupt+igndts", "-i", url, "-map", "0:v:0", "-map", "0:a:0?"]);
        if (copyVideo)
        {
            args.AddRange(["-c:v", "copy"]);
        }
        else
        {
            args.AddRange(["-c:v", "libx264", "-preset", "veryfast", "-b:v", "8000k", "-maxrate", "8000k", "-bufsize", "16000k",
                "-g", "60", "-keyint_min", "60", "-sc_threshold", "0", "-pix_fmt", "yuv420p"]);
        }

        args.AddRange([
            "-c:a", "aac", "-b:a", "160k", "-ac", "2", "-avoid_negative_ts", "make_zero",
            "-f", "hls", "-hls_time", SegmentSeconds.ToString(CultureInfo.InvariantCulture),
            "-hls_list_size", bufferSegments.ToString(CultureInfo.InvariantCulture),
            "-hls_flags", "delete_segments+omit_endlist",
            "-hls_segment_filename", Path.Combine(folder, "seg%06d.ts"),
            Path.Combine(folder, "index.m3u8")
        ]);
        return args;
    }

    private static IReadOnlyList<string> GridArguments(IReadOnlyList<string> urls, MultiviewLayout layout, int audioFrom, string folder)
    {
        // The single-use Multiview's arguments, with a long rolling buffer instead of a few segments
        var args = MultiviewService.BuildArguments(urls, layout, audioFrom, folder).ToList();
        var listSize = args.IndexOf("-hls_list_size");
        args[listSize + 1] = BufferSegments.ToString(CultureInfo.InvariantCulture);
        var segment = args.IndexOf("-hls_segment_filename");
        args[segment + 1] = Path.Combine(folder, "seg%06d.ts");
        args[^1] = Path.Combine(folder, "index.m3u8");
        return args;
    }

    private static bool IsReady(string folder) =>
        File.Exists(Path.Combine(folder, "index.m3u8")) && Directory.GetFiles(folder, "*.ts").Length >= 2;

    private ChannelTap StartTap(LiveSession session, Guid channelId, string url, bool? copyVideo = null)
    {
        var folder = Path.Combine(session.Folder, $"c{channelId:N}");
        Directory.CreateDirectory(folder);
        var name = _libraryManager.GetItemById(channelId)?.Name ?? channelId.ToString("N");
        var copy = copyVideo ?? Plugin.Instance?.Configuration.MultiviewCopyVideo ?? true;
        return new ChannelTap
        {
            ChannelId = channelId,
            Name = name,
            Folder = folder,
            Ffmpeg = StartFfmpeg(TapArguments(url, folder, copy, BufferSegments), $"tap {name}")
        };
    }

    private Process StartFfmpeg(IReadOnlyList<string> arguments, string label, bool redirectInput = false)
    {
        var start = new ProcessStartInfo(_mediaEncoder.EncoderPath)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardInput = redirectInput,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("ffmpeg did not start.");
        _ = DrainLogAsync(process, label);
        return process;
    }

    private async Task DrainLogAsync(Process process, string label)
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

    private void FinishRecording(ChannelTap tap)
    {
        if (tap.Recorder is not { } recorder)
        {
            return;
        }

        try
        {
            if (!recorder.HasExited)
            {
                // "q" lets ffmpeg finish the file cleanly
                recorder.StandardInput.Write('q');
                recorder.StandardInput.Flush();
                if (!recorder.WaitForExit(5000))
                {
                    recorder.Kill(entireProcessTree: true);
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
        }

        recorder.Dispose();
        tap.Recorder = null;
        _logger.LogInformation("Recording saved: {File}", tap.RecordingFile);
        _libraryManager.QueueLibraryScan();
    }

    private static void StopTap(ChannelTap tap) => Kill(tap.Ffmpeg);

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }

        process.Dispose();
    }

    private void StopIdleSessions()
    {
        foreach (var session in _sessions.Values)
        {
            var idle = DateTimeOffset.UtcNow - session.LastRequest;
            // A recording keeps the session going (up to four hours) even when nobody is watching
            if (idle > IdleTimeout && (!session.IsRecording || idle > MaxRecording))
            {
                Stop(session.Id);
            }
        }
    }
}
