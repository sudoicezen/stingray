using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Jellyfin.Plugin.ImmichSync.Multiview;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>A channel that didn't start (source busy, off the air, or the TV service out of streams).</summary>
public class ChannelUnavailableException(string message, bool outOfStreams = false) : InvalidOperationException(message)
{
    /// <summary>Gets a value indicating whether every stream the TV service allows is in use (a takeover may help).</summary>
    public bool OutOfStreams { get; } = outOfStreams;
}

/// <summary>Who holds a channel, for the list of streams in use and takeovers.</summary>
/// <param name="UserName">The Jellyfin user.</param>
/// <param name="DeviceName">The TV's name.</param>
/// <param name="IsAdmin">Whether the user is a Jellyfin administrator.</param>
/// <param name="IsHome">Whether they're on the home network (Jellyfin's LAN networks), not outside.</param>
public sealed record Viewer(string UserName, string DeviceName, bool IsAdmin, bool IsHome = true);

/// <summary>Someone using a pooled channel: a TV watching it, a Multiview showing it, or a recording.</summary>
public sealed class ChannelHolder
{
    public DateTimeOffset LastSeen { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Gets or sets how long the channel stays open after this holder leaves.</summary>
    public TimeSpan KeepOpen { get; set; }

    /// <summary>Gets a value indicating whether the hold ends by itself when not renewed (a TV watching) or only when released.</summary>
    public bool Expires { get; init; }

    /// <summary>Gets who it is (unknown for recordings).</summary>
    public Viewer? Who { get; init; }
}

/// <summary>One live channel, copied once from the TV source with a rolling buffer, shared by everyone watching it.</summary>
public sealed class PooledChannel
{
    public required Guid ChannelId { get; init; }

    public required string Name { get; init; }

    public required string Folder { get; init; }

    public required string Url { get; init; }

    public required Process Ffmpeg { get; set; }

    public bool Converted { get; set; }

    /// <summary>Gets or sets the video encoder when converted (see <see cref="VideoEncoder"/>).</summary>
    public EncoderChoice Encoder { get; set; } = EncoderChoice.Cpu;

    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    public ConcurrentDictionary<string, ChannelHolder> Holders { get; } = new();

    /// <summary>Gets or sets when the channel closes if nobody comes back (set when its last holder leaves).</summary>
    public DateTimeOffset? CloseAt { get; set; }

    public Process? Recorder { get; set; }

    public string? RecordingFile { get; set; }

    public DateTimeOffset RecordingSince { get; set; }

    public SemaphoreSlim StartLock { get; } = new(1, 1);

    public bool IsRecording => Recorder is { HasExited: false };

    public bool IsIdle => Holders.IsEmpty;

    /// <summary>Gets or sets the channel's usual frame rate since the copy (re)started, for the watchdog.</summary>
    public double? UsualRate { get; set; }

    /// <summary>Gets or sets the picture size since the copy (re)started, for the watchdog.</summary>
    public string? UsualSize { get; set; }

    /// <summary>Gets or sets how many segments in a row lost frames.</summary>
    public int BadSegments { get; set; }

    /// <summary>Gets or sets the newest segment the watchdog has looked at.</summary>
    public int CheckedSegment { get; set; } = -1;

    /// <summary>Gets or sets when the copy was last restarted (or started).</summary>
    public DateTimeOffset RestartedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Gets or sets how many times the watchdog restarted the copy.</summary>
    public int Restarts { get; set; }

    /// <summary>Gets or sets restarts since the channel was last healthy: when this climbs, the source itself is dead and it's time to switch to a backup feed.</summary>
    public int UnrecoveredRestarts { get; set; }

    /// <summary>Gets or sets the source Dispatcharr was playing when this run of trouble began, to tell whether it has
    /// since switched by itself.</summary>
    public int? StreamAtTrouble { get; set; }

    /// <summary>Gets or sets when the channel was last switched to a backup feed (so it doesn't thrash through sources).</summary>
    public DateTimeOffset? LastSwitchAt { get; set; }
}

/// <summary>
/// Live channels shared by every Stingray TV on the server. A channel is tuned once; anyone else who tunes it
/// joins the running copy at once. When nobody watches it any more it stays open for a while (Keep open), so
/// going back to it is instant. Idle channels make way when the TV service runs out of streams.
/// </summary>
public sealed class ChannelPool : IDisposable
{
    public const int SegmentSeconds = 2;
    private static readonly TimeSpan HolderTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan MaxRecording = TimeSpan.FromHours(4);
    private static readonly TimeSpan StartWait = TimeSpan.FromSeconds(150);

    private readonly ConcurrentDictionary<Guid, PooledChannel> _channels = new();
    private readonly ConcurrentDictionary<string, List<Guid>> _history = new();
    private readonly ConcurrentDictionary<string, string> _takenOver = new();
    private readonly MultiviewService _multiview;
    private readonly ILibraryManager _libraryManager;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IApplicationPaths _paths;
    private readonly DispatcharrClient _dispatcharr;
    private readonly MediaBrowser.Controller.Configuration.IServerConfigurationManager _configuration;
    private readonly ILogger<ChannelPool> _logger;
    private readonly Timer _reaper;
    private int _reaping;

    public ChannelPool(
        MultiviewService multiview,
        ILibraryManager libraryManager,
        IMediaEncoder mediaEncoder,
        IApplicationPaths paths,
        MediaBrowser.Controller.Configuration.IServerConfigurationManager configuration,
        DispatcharrClient dispatcharr,
        ILogger<ChannelPool> logger)
    {
        _multiview = multiview;
        _libraryManager = libraryManager;
        _mediaEncoder = mediaEncoder;
        _paths = paths;
        _configuration = configuration;
        _dispatcharr = dispatcharr;
        _logger = logger;

        // No channel survives a restart: remove what earlier runs left behind
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Could not remove old live channel files in {Folder}: {Message}", Root, ex.Message);
        }

        _reaper = new Timer(_ => _ = ReapAsync(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    public string Root => Path.Combine(_paths.TempDirectory, "stingray-channels");

    /// <summary>How long a guide preview stays open after the highlight moves on.</summary>
    public static readonly TimeSpan PreviewKeepOpen = TimeSpan.FromSeconds(30);

    /// <summary>The least time between closing a channel and opening the next one.</summary>
    public static readonly TimeSpan CloseGap = TimeSpan.FromSeconds(3);

    private static DateTimeOffset _lastClose = DateTimeOffset.MinValue;

    public static TimeSpan DefaultKeepOpen => TimeSpan.FromMinutes(Math.Clamp(Plugin.Instance?.Configuration.LiveKeepOpenMinutes ?? 5, 0, 240));

    private static int BufferSegments => Math.Clamp(Plugin.Instance?.Configuration.MultiviewBufferMinutes ?? 30, 1, 240) * 60 / SegmentSeconds;

    private static int MaxIdle => Math.Clamp(Plugin.Instance?.Configuration.LiveMaxIdleChannels ?? 4, 0, 50);

    public PooledChannel? Get(Guid channelId) => _channels.TryGetValue(channelId, out var channel) ? channel : null;

    public IReadOnlyCollection<PooledChannel> Channels => _channels.Values.ToList();

    /// <summary>Holds a channel, starting it if it isn't open, and waits until it delivers.</summary>
    /// <param name="channelId">The Jellyfin channel.</param>
    /// <param name="holder">Who holds it, e.g. "tv:DEVICE" or "mv:SESSION".</param>
    /// <param name="keepOpen">How long the channel stays open after this holder leaves.</param>
    /// <param name="expires">Whether the hold lapses when not renewed (a TV watching).</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The running channel.</returns>
    public async Task<PooledChannel> AcquireAsync(Guid channelId, string holder, TimeSpan keepOpen, bool expires, CancellationToken cancellationToken, Viewer? who = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            // A channel whose source ended is started afresh
            if (_channels.TryGetValue(channelId, out var channel) && channel.Ffmpeg.HasExited && (channel.Converted || IsReady(channel.Folder)))
            {
                Close(channel, "source ended");
                channel = null;
            }

            channel ??= await StartChannelAsync(channelId, cancellationToken, who).ConfigureAwait(false);

            channel.Holders[holder] = new ChannelHolder { KeepOpen = keepOpen, Expires = expires, Who = who };
            channel.CloseAt = null;

            if (await WaitReadyAsync(channel, cancellationToken).ConfigureAwait(false))
            {
                return channel;
            }

            // It never delivered. Close it unless someone else got it going meanwhile.
            channel.Holders.TryRemove(holder, out _);
            if (channel.IsIdle)
            {
                Close(channel, "did not start");
            }

            // Without a way to ask the TV service, assume it may be out of streams: make room once and try again
            if (attempt == 0 && !_dispatcharr.IsConfigured && CloseOldestIdle("making room for " + channel.Name))
            {
                continue;
            }

            throw new ChannelUnavailableException($"{channel.Name} didn't start. The TV source may be busy (out of streams) or off the air.");
        }
    }

    /// <summary>Renews a hold (a TV still watching).</summary>
    public bool Touch(Guid channelId, string holder)
    {
        if (_channels.TryGetValue(channelId, out var channel) && channel.Holders.TryGetValue(holder, out var hold))
        {
            hold.LastSeen = DateTimeOffset.UtcNow;
            return true;
        }

        return false;
    }

    /// <summary>Ends a hold; the channel stays open for that holder's keep-open time if nobody else holds it.</summary>
    public void Release(Guid channelId, string holder)
    {
        if (_channels.TryGetValue(channelId, out var channel) && channel.Holders.TryRemove(holder, out var hold))
        {
            Lapsed(channel, hold);
        }
    }

    /// <summary>Ends every hold of one holder (a TV leaving Live TV, a Multiview ending).</summary>
    public void ReleaseAll(string holder, Guid? except = null)
    {
        foreach (var channel in _channels.Values)
        {
            if (channel.ChannelId != except)
            {
                Release(channel.ChannelId, holder);
            }
        }
    }

    /// <summary>
    /// Closes a channel for someone else (a takeover): the TVs watching it are told why at their next heartbeat.
    /// </summary>
    public void TakeOver(PooledChannel channel, string message)
    {
        foreach (var key in channel.Holders.Keys.Where(k => k.StartsWith("tv:", StringComparison.Ordinal)))
        {
            _takenOver[key[3..]] = message;
        }

        channel.Holders.Clear();
        Close(channel, "taken over");
    }

    /// <summary>Why this TV's channel was taken over, once (then forgotten).</summary>
    public string? TakenOver(string device) => _takenOver.TryRemove(device, out var message) ? message : null;

    /// <summary>Notes that a TV watched a channel, for its Left/Right order (its own channels only).</summary>
    public void Remember(string device, Guid channelId)
    {
        var list = _history.GetOrAdd(device, _ => []);
        lock (list)
        {
            list.Remove(channelId);
            list.Insert(0, channelId);
            if (list.Count > 30)
            {
                list.RemoveAt(list.Count - 1);
            }
        }
    }

    /// <summary>The channels this TV watched that are still open, most recent first.</summary>
    public IReadOnlyList<Guid> Recent(string device)
    {
        if (!_history.TryGetValue(device, out var list))
        {
            return [];
        }

        lock (list)
        {
            return list.Where(c => _channels.TryGetValue(c, out var channel) && channel is not null && !channel.Ffmpeg.HasExited).ToList();
        }
    }

    public string StartRecording(PooledChannel channel, string folder)
    {
        if (channel.IsRecording)
        {
            return channel.RecordingFile!;
        }

        var safeName = string.Concat(channel.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
        var file = Path.Combine(folder, $"{safeName} {DateTime.Now.ToString("yyyy-MM-dd HH.mm", CultureInfo.InvariantCulture)}.ts");
        var args = new List<string>
        {
            "-hide_banner", "-loglevel", "warning",
            "-live_start_index", "0",
            "-i", Path.Combine(channel.Folder, "index.m3u8"),
            "-map", "0", "-c", "copy", "-f", "mpegts", file
        };
        channel.Recorder = StartFfmpeg(args, $"record {channel.Name}", redirectInput: true);
        channel.RecordingFile = file;
        channel.RecordingSince = DateTimeOffset.UtcNow;
        // A recorder that stops at once could not write the file: say so instead of claiming success
        if (channel.Recorder.WaitForExit(1500))
        {
            channel.Recorder.Dispose();
            channel.Recorder = null;
            throw new InvalidOperationException($"Recording could not start (folder {folder}).");
        }

        // The recording keeps the channel open (up to four hours) even when nobody watches it
        channel.Holders["rec"] = new ChannelHolder { KeepOpen = TimeSpan.Zero, Expires = false };
        _logger.LogInformation("Live channel {Channel}: recording to {File}", channel.Name, file);
        return file;
    }

    public void FinishRecording(PooledChannel channel)
    {
        if (channel.Recorder is not { } recorder)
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
        channel.Recorder = null;
        _logger.LogInformation("Recording saved: {File}", channel.RecordingFile);
        _libraryManager.QueueLibraryScan();
        Release(channel.ChannelId, "rec");
    }

    public void Dispose()
    {
        _reaper.Dispose();
        foreach (var channel in _channels.Values)
        {
            Close(channel, "server stopping");
        }
    }

    /// <summary>ffmpeg arguments for one channel: video as it is (or re-encoded), audio as stereo AAC, HLS with a rolling buffer.</summary>
    public static IReadOnlyList<string> TapArguments(string url, string folder, bool copyVideo, int bufferSegments, bool append = false, EncoderChoice? encoder = null)
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "warning" };
        if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            args.AddRange(["-reconnect", "1", "-reconnect_streamed", "1", "-reconnect_delay_max", "5"]);
        }

        // igndts/discardcorrupt: some sources send packets without timestamps, which a straight copy can't take
        if (!copyVideo)
        {
            args.AddRange(VideoEncoder.InputArguments(encoder));
        }

        args.AddRange(["-fflags", "+genpts+discardcorrupt+igndts", "-i", url, "-map", "0:v:0", "-map", "0:a:0?"]);
        if (copyVideo)
        {
            args.AddRange(["-c:v", "copy"]);
        }
        else
        {
            if (VideoEncoder.UploadFilter(encoder) is { Length: > 0 } upload)
            {
                args.AddRange(["-vf", upload]);
            }

            args.AddRange(VideoEncoder.OutputArguments(encoder, 8000));
        }

        args.AddRange([
            "-c:a", "aac", "-b:a", "160k", "-ac", "2", "-avoid_negative_ts", "make_zero",
            "-f", "hls", "-hls_time", SegmentSeconds.ToString(CultureInfo.InvariantCulture),
            "-hls_list_size", bufferSegments.ToString(CultureInfo.InvariantCulture),
            // A restarted copy carries on in the same playlist, after a discontinuity marker
            "-hls_flags", append ? "delete_segments+omit_endlist+append_list" : "delete_segments+omit_endlist",
            "-hls_segment_filename", Path.Combine(folder, "seg%06d.ts"),
            Path.Combine(folder, "index.m3u8")
        ]);
        return args;
    }

    public static bool IsReady(string folder) =>
        File.Exists(Path.Combine(folder, "index.m3u8")) && Directory.GetFiles(folder, "*.ts").Length >= 2;

    /// <summary>The playlist's newest segment number, or -1.</summary>
    /// <summary>
    /// The segments kept for a channel, oldest first, with roughly when each began: a segment's file is finished
    /// when its last write happens, so it began one segment length before that.
    /// </summary>
    public static List<(int Number, DateTime StartUtc)> SegmentTimes(string folder)
    {
        var segments = new List<(int Number, DateTime StartUtc)>();
        foreach (var file in Directory.EnumerateFiles(folder, "seg*.ts"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (int.TryParse(name.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                segments.Add((number, File.GetLastWriteTimeUtc(file).AddSeconds(-SegmentSeconds)));
            }
        }

        segments.Sort((a, b) => a.Number.CompareTo(b.Number));
        return segments;
    }

    public static int NewestSegment(string folder)
    {
        var newest = -1;
        foreach (var file in Directory.EnumerateFiles(folder, "seg*.ts"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (int.TryParse(name.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > newest)
            {
                newest = number;
            }
        }

        return newest;
    }

    /// <summary>
    /// Whether a channel plays through a delay buffer in Dispatcharr (it then takes about half a minute to start,
    /// so it isn't worth a preview). False when Dispatcharr isn't linked or the channel isn't one of its streams.
    /// </summary>
    /// <param name="channelId">The channel.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>True if buffered.</returns>
    public async Task<bool> IsBufferedAsync(Guid channelId, CancellationToken cancellationToken)
    {
        if (!_dispatcharr.IsConfigured)
        {
            return false;
        }

        var url = _channels.TryGetValue(channelId, out var open) ? open.Url
            : await _multiview.GetStreamUrlAsync(channelId, cancellationToken).ConfigureAwait(false);
        return DispatcharrClient.ChannelIdOf(url) is { } id
            && (await _dispatcharr.BufferedChannelsAsync(cancellationToken).ConfigureAwait(false)).Contains(id);
    }

    /// <summary>
    /// Whether a guide preview may open this channel: always when it's already open (joining costs nothing);
    /// otherwise only if a stream would still be free afterwards, counting idle channels the pool could close. A
    /// preview must never take the last stream from someone tuning in on another TV (or another app).
    /// </summary>
    /// <param name="channelId">The channel.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>True if there is room.</returns>
    public async Task<bool> PreviewRoomAsync(Guid channelId, CancellationToken cancellationToken)
    {
        if (_channels.ContainsKey(channelId) || !_dispatcharr.IsConfigured)
        {
            return true;
        }

        var url = await _multiview.GetStreamUrlAsync(channelId, cancellationToken).ConfigureAwait(false);
        var free = await _dispatcharr.FreeStreamsAsync(url, cancellationToken).ConfigureAwait(false);
        return free is null || StreamPriority.PreviewHasRoom(free.Value, _channels.Values.Count(c => c.IsIdle), StreamPriority.Reserved);
    }

    private async Task<PooledChannel> StartChannelAsync(Guid channelId, CancellationToken cancellationToken, Viewer? who = null)
    {
        var url = await _multiview.GetStreamUrlAsync(channelId, cancellationToken).ConfigureAwait(false);
        var name = _libraryManager.GetItemById(channelId)?.Name ?? channelId.ToString("N");

        // With Dispatcharr linked: don't ask for a stream the TV service can't give. Idle channels make way first.
        if (_dispatcharr.IsConfigured)
        {
            for (var i = 0; i < 3; i++)
            {
                var free = await _dispatcharr.FreeStreamsAsync(url, cancellationToken).ConfigureAwait(false);
                if (StreamPriority.CanStart(free, who?.IsHome != false, StreamPriority.Reserved))
                {
                    break;
                }

                if (!CloseOldestIdle("making room for " + name))
                {
                    throw new ChannelUnavailableException(StreamPriority.OutOfStreamsMessage(name, who?.IsHome != false, StreamPriority.Reserved), outOfStreams: true);
                }

                // Dispatcharr may keep the source open a few seconds after its last viewer leaves
                await Task.Delay(TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false);
                if (i == 2 && !StreamPriority.CanStart(await _dispatcharr.FreeStreamsAsync(url, cancellationToken).ConfigureAwait(false), who?.IsHome != false, StreamPriority.Reserved))
                {
                    throw new ChannelUnavailableException(StreamPriority.OutOfStreamsMessage(name, who?.IsHome != false, StreamPriority.Reserved), outOfStreams: true);
                }
            }

            // The TV service counts a closed connection for a moment after it goes: opening the next one straight after
            // a close (someone changing channels fast) can look like one stream too many, so leave a short gap
            var since = DateTimeOffset.UtcNow - _lastClose;
            if (since < CloseGap)
            {
                await Task.Delay(CloseGap - since, cancellationToken).ConfigureAwait(false);
            }
        }

        var folder = Path.Combine(Root, $"c{channelId:N}-{DateTime.UtcNow.Ticks:x}");
        Directory.CreateDirectory(folder);
        var copy = Plugin.Instance?.Configuration.MultiviewCopyVideo ?? true;
        var encoder = copy ? EncoderChoice.Cpu : VideoEncoder.FromJellyfin(_configuration);
        var channel = new PooledChannel
        {
            ChannelId = channelId,
            Name = name,
            Folder = folder,
            Url = url,
            Ffmpeg = StartFfmpeg(TapArguments(url, folder, copy, BufferSegments, encoder: encoder), $"channel {name}"),
            Converted = !copy,
            Encoder = encoder
        };

        // Two people tuning the same channel at the same moment: the first one wins, the other joins it
        if (!_channels.TryAdd(channelId, channel))
        {
            Kill(channel.Ffmpeg);
            DeleteFolder(folder);
            return _channels[channelId];
        }

        _logger.LogInformation("Live channel {Channel} opened", name);
        return channel;
    }

    // Wait until the channel delivers (some sources take up to two minutes). A copy that stops (a source
    // the copy can't handle) is started again, converted instead of copied.
    private async Task<bool> WaitReadyAsync(PooledChannel channel, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + StartWait;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (IsReady(channel.Folder))
            {
                return true;
            }

            if (channel.Ffmpeg.HasExited)
            {
                await channel.StartLock.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (channel.Ffmpeg.HasExited && !channel.Converted)
                    {
                        _logger.LogInformation("Live channel {Channel}: copying failed, converting it instead", channel.Name);
                        channel.Ffmpeg.Dispose();
                        channel.Converted = true;
                        channel.Encoder = VideoEncoder.FromJellyfin(_configuration);
                        channel.Ffmpeg = StartFfmpeg(TapArguments(channel.Url, channel.Folder, false, BufferSegments, encoder: channel.Encoder), $"channel {channel.Name}");
                    }
                    else if (channel.Ffmpeg.HasExited && channel.Encoder.Kind != VideoEncoder.Cpu)
                    {
                        // The GPU encoder wouldn't start: the CPU instead
                        _logger.LogWarning("Live channel {Channel}: the {Encoder} encoder didn't start; using the CPU", channel.Name, channel.Encoder);
                        Diagnostics.Health.Record("encoder", channel.Encoder.Kind, channel.Name);
                        channel.Ffmpeg.Dispose();
                        channel.Encoder = EncoderChoice.Cpu;
                        channel.Ffmpeg = StartFfmpeg(TapArguments(channel.Url, channel.Folder, false, BufferSegments, encoder: channel.Encoder), $"channel {channel.Name}");
                    }
                    else if (channel.Ffmpeg.HasExited)
                    {
                        return false;
                    }
                }
                finally
                {
                    channel.StartLock.Release();
                }
            }

            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }

        return IsReady(channel.Folder);
    }

    private void Lapsed(PooledChannel channel, ChannelHolder hold)
    {
        if (!channel.IsIdle)
        {
            return;
        }

        var closeAt = DateTimeOffset.UtcNow + hold.KeepOpen;
        if (channel.CloseAt is null || closeAt > channel.CloseAt)
        {
            channel.CloseAt = closeAt;
        }
    }

    private bool CloseOldestIdle(string reason)
    {
        var oldest = _channels.Values.Where(c => c.IsIdle).OrderBy(c => c.CloseAt ?? DateTimeOffset.MaxValue).FirstOrDefault();
        if (oldest is null)
        {
            return false;
        }

        Close(oldest, reason);
        return true;
    }

    private void Close(PooledChannel channel, string reason)
    {
        if (!_channels.TryRemove(new KeyValuePair<Guid, PooledChannel>(channel.ChannelId, channel)))
        {
            return;
        }

        _lastClose = DateTimeOffset.UtcNow;

        if (channel.IsRecording)
        {
            FinishRecording(channel);
        }

        Kill(channel.Ffmpeg);
        DeleteFolder(channel.Folder);
        _logger.LogInformation("Live channel {Channel} closed ({Reason})", channel.Name, reason);
    }

    private async Task ReapAsync()
    {
        if (Interlocked.Exchange(ref _reaping, 1) == 1)
        {
            return;
        }

        try
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var channel in _channels.Values)
            {
                // TVs that stopped asking have left
                foreach (var (key, hold) in channel.Holders)
                {
                    if (hold.Expires && now - hold.LastSeen > HolderTimeout && channel.Holders.TryRemove(key, out _))
                    {
                        Lapsed(channel, hold);
                    }
                }

                if (channel.IsRecording && now - channel.RecordingSince > MaxRecording)
                {
                    FinishRecording(channel);
                }
                else if (channel.Recorder is { HasExited: true })
                {
                    FinishRecording(channel);
                }

                if (channel.IsIdle && (channel.CloseAt is null || now >= channel.CloseAt || channel.Ffmpeg.HasExited))
                {
                    Close(channel, channel.Ffmpeg.HasExited ? "source ended" : "nobody watching");
                }
                else if (Plugin.Instance?.Configuration.LiveRepairStreams != false)
                {
                    await WatchAsync(channel).ConfigureAwait(false);
                }
            }

            // Not too many idle channels
            var idle = _channels.Values.Where(c => c.IsIdle).OrderBy(c => c.CloseAt).ToList();
            foreach (var channel in idle.Take(Math.Max(0, idle.Count - MaxIdle)))
            {
                Close(channel, "too many idle channels");
            }

            // With Dispatcharr linked: when the TV service has no stream left, an idle channel makes way, so another
            // TV in the house (any app) can tune
            if (_dispatcharr.IsConfigured && _channels.Values.Any(c => c.IsIdle))
            {
                var free = await _dispatcharr.FreeStreamsAsync(null, CancellationToken.None).ConfigureAwait(false);
                if (free is <= 0)
                {
                    CloseOldestIdle("TV service out of streams");
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Live channel check failed");
        }
        finally
        {
            Interlocked.Exchange(ref _reaping, 0);
        }
    }

    // The watchdog: a copy that ended while people watch, stalled, or lost frames (a source that failed over to a
    // backup feed mid-stream) is restarted, carrying on in the same playlist
    private async Task WatchAsync(PooledChannel channel)
    {
        if (!IsReady(channel.Folder) || DateTimeOffset.UtcNow - channel.RestartedAt < SegmentHealth.RestartGap)
        {
            return;
        }

        if (channel.Ffmpeg.HasExited)
        {
            await RecoverAsync(channel, "the copy stopped").ConfigureAwait(false);
            return;
        }

        var segments = SegmentTimes(channel.Folder);
        if (segments.Count < 2)
        {
            return;
        }

        var newest = Path.Combine(channel.Folder, $"seg{segments[^1].Number:D6}.ts");
        if (DateTime.UtcNow - File.GetLastWriteTimeUtc(newest) > SegmentHealth.StallAfter)
        {
            await RecoverAsync(channel, "no new video for 20 seconds").ConfigureAwait(false);
            return;
        }

        // The newest finished segment (the last one is still being written)
        var number = segments[^2].Number;
        if (number == channel.CheckedSegment)
        {
            return;
        }

        channel.CheckedSegment = number;
        var probe = await ProbeAsync(Path.Combine(channel.Folder, $"seg{number:D6}.ts")).ConfigureAwait(false);
        if (probe is not { } found)
        {
            return;
        }

        // The source changed picture size mid-stream: restart so the TV gets a break to reset on. Not a failure of the
        // feed, so it doesn't count towards switching to a backup.
        var size = SegmentHealth.Size(found.Width, found.Height);
        if (SegmentHealth.SizeChanged(channel.UsualSize, size))
        {
            await RestartAsync(channel, $"picture size changed from {channel.UsualSize} to {size}").ConfigureAwait(false);
            return;
        }

        channel.UsualSize ??= size;
        if (SegmentHealth.Rate(found.Frames, found.Seconds) is not { } rate)
        {
            return;
        }

        if (SegmentHealth.IsBad(channel.UsualRate, rate))
        {
            channel.BadSegments++;
            if (channel.BadSegments >= SegmentHealth.BadInARow)
            {
                await RecoverAsync(channel, $"frames missing: {rate:0} a second instead of {channel.UsualRate:0}").ConfigureAwait(false);
            }

            return;
        }

        channel.BadSegments = 0;
        // A healthy segment: the feed is working again, so forget the restart streak that could trip a backup switch
        channel.UnrecoveredRestarts = 0;
        channel.StreamAtTrouble = null;
        channel.UsualRate = SegmentHealth.Learn(channel.UsualRate, rate);
    }

    /// <summary>Restarts a channel's copy now (someone pressed "Bad picture"); the TVs watching carry on.</summary>
    public Task RepairAsync(PooledChannel channel, string reason) => RestartAsync(channel, reason);

    // The watchdog found the picture bad: restart the copy, but once a few restarts in a row haven't brought it back,
    // the source itself is dead, so ask the TV service to switch the channel to a backup feed before restarting.
    private async Task RecoverAsync(PooledChannel channel, string reason)
    {
        channel.UnrecoveredRestarts++;
        var config = Plugin.Instance?.Configuration;
        var dispatcharrId = _dispatcharr.IsConfigured ? DispatcharrClient.ChannelIdOf(channel.Url) : null;
        if (dispatcharrId is not null && channel.UnrecoveredRestarts == 1)
        {
            channel.StreamAtTrouble = (await _dispatcharr.CurrentStreamAsync(dispatcharrId, CancellationToken.None).ConfigureAwait(false)).StreamId;
        }

        if (config?.LiveFailoverStreams != false
            && dispatcharrId is not null
            && channel.UnrecoveredRestarts >= SegmentHealth.FailoverAfter
            && (channel.LastSwitchAt is not { } last || DateTimeOffset.UtcNow - last >= SegmentHealth.FailoverCooldown))
        {
            // Dispatcharr switches a stalling source by itself; switching on top of it skips a good backup. So only
            // switch when it hasn't moved off the source the trouble began on, and isn't in the middle of doing so.
            if (await DispatcharrMovedAsync(channel, dispatcharrId).ConfigureAwait(false))
            {
                channel.LastSwitchAt = DateTimeOffset.UtcNow;
                channel.UnrecoveredRestarts = 0;
                _logger.LogInformation("Live channel {Channel}: Dispatcharr already switched to another source; not switching again", channel.Name);
                await RestartAsync(channel, reason).ConfigureAwait(false);
                return;
            }

            var (switched, switchReason) = await _dispatcharr.NextStreamAsync(dispatcharrId, CancellationToken.None).ConfigureAwait(false);
            if (switched)
            {
                channel.LastSwitchAt = DateTimeOffset.UtcNow;
                channel.UnrecoveredRestarts = 0;
                _logger.LogInformation("Live channel {Channel}: feed dead ({Reason}); switched to a backup feed", channel.Name, reason);
                Diagnostics.Health.Record("failover", channel.Name, "switched to a backup feed (" + reason + ")");
                // Give the TV service a moment to start the new feed before the copy reconnects to it
                await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            else
            {
                _logger.LogInformation("Live channel {Channel}: no backup feed to switch to ({Reason})", channel.Name, switchReason);
            }
        }

        await RestartAsync(channel, reason).ConfigureAwait(false);
    }

    // Whether Dispatcharr has left the source the trouble began on. While it is buffering it may be about to switch
    // by itself (it does after about half a minute), so give it up to 15 seconds first.
    private async Task<bool> DispatcharrMovedAsync(PooledChannel channel, string dispatcharrId)
    {
        for (var i = 0; i < 4; i++)
        {
            var (now, state) = await _dispatcharr.CurrentStreamAsync(dispatcharrId, CancellationToken.None).ConfigureAwait(false);
            if (now is { } id && channel.StreamAtTrouble is { } before && id != before)
            {
                return true;
            }

            if (!string.Equals(state, "buffering", StringComparison.OrdinalIgnoreCase) || i == 3)
            {
                return false;
            }

            await Task.Delay(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        return false;
    }

    private async Task RestartAsync(PooledChannel channel, string reason)
    {
        await channel.StartLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_channels.TryGetValue(channel.ChannelId, out var current) || !ReferenceEquals(current, channel))
            {
                return;
            }

            Kill(channel.Ffmpeg);
            channel.Ffmpeg = StartFfmpeg(TapArguments(channel.Url, channel.Folder, !channel.Converted, BufferSegments, append: true, encoder: channel.Encoder), $"channel {channel.Name}");
            channel.RestartedAt = DateTimeOffset.UtcNow;
            channel.UsualRate = null;
            channel.UsualSize = null;
            channel.BadSegments = 0;
            channel.Restarts++;
            _logger.LogInformation("Live channel {Channel}: copy restarted ({Reason}); restart {Count}", channel.Name, reason, channel.Restarts);
            Diagnostics.Health.Record("repair", channel.Name, reason);
        }
        finally
        {
            channel.StartLock.Release();
        }
    }

    // Video frames and length of one segment, by ffprobe (packets are counted, nothing is decoded)
    private async Task<(long Frames, double Seconds, int Width, int Height)?> ProbeAsync(string file)
    {
        var probe = Path.Combine(Path.GetDirectoryName(_mediaEncoder.EncoderPath) ?? string.Empty, "ffprobe");
        var start = new ProcessStartInfo(File.Exists(probe) ? probe : "ffprobe")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in new[] { "-v", "error", "-select_streams", "v:0", "-count_packets", "-show_entries", "stream=nb_read_packets,width,height:format=duration", "-of", "default=noprint_wrappers=1", file })
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return null;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var output = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            long frames = 0;
            double seconds = 0;
            int width = 0;
            int height = 0;
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var parts = line.Split('=', 2);
                if (parts.Length != 2)
                {
                    continue;
                }

                if (parts[0] == "nb_read_packets")
                {
                    _ = long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out frames);
                }
                else if (parts[0] == "width")
                {
                    _ = int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out width);
                }
                else if (parts[0] == "height")
                {
                    _ = int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out height);
                }
                else if (parts[0] == "duration")
                {
                    _ = double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out seconds);
                }
            }

            return (frames, seconds, width, height);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private List<(Guid Id, double Number)>? _channelOrder;
    private DateTimeOffset _channelOrderAt;

    /// <summary>The channel after another, by channel number (for pre-warming), or null.</summary>
    /// <param name="order">Channels with their numbers, in any order.</param>
    /// <param name="current">The channel being watched.</param>
    /// <returns>The next channel, wrapping round.</returns>
    public static Guid? NextChannel(IReadOnlyList<(Guid Id, double Number)> order, Guid current)
    {
        var sorted = order.OrderBy(c => c.Number).ToList();
        var index = sorted.FindIndex(c => c.Id == current);
        if (index < 0 || sorted.Count < 2)
        {
            return null;
        }

        return sorted[(index + 1) % sorted.Count].Id;
    }

    /// <summary>
    /// Faster surfing: opens the next channel quietly, for a minute and a half, so Channel Up starts at once. Only with
    /// Dispatcharr linked and at least three streams free (two stay free for channel changes and anyone else), and only
    /// when it isn't open.
    /// </summary>
    /// <param name="current">The channel just tuned.</param>
    /// <returns>A task.</returns>
    public async Task PrewarmNextAsync(Guid current)
    {
        try
        {
            if (Plugin.Instance?.Configuration.LivePrewarm == false || !_dispatcharr.IsConfigured)
            {
                return;
            }

            if (_channelOrder is null || DateTimeOffset.UtcNow - _channelOrderAt > TimeSpan.FromMinutes(10))
            {
                _channelOrder = _libraryManager.GetItemList(new MediaBrowser.Controller.Entities.InternalItemsQuery { IncludeItemTypes = [Jellyfin.Data.Enums.BaseItemKind.TvChannel] })
                    .Select(i => (i.Id, double.TryParse((i as MediaBrowser.Controller.LiveTv.LiveTvChannel)?.Number, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : double.MaxValue))
                    .ToList();
                _channelOrderAt = DateTimeOffset.UtcNow;
            }

            if (NextChannel(_channelOrder, current) is not { } next || _channels.ContainsKey(next))
            {
                return;
            }

            // Only with a stream to spare beyond the one for this TV and those kept for the household
            var free = await _dispatcharr.FreeStreamsAsync(null, CancellationToken.None).ConfigureAwait(false);
            if (free is null || free < 3 + StreamPriority.Reserved)
            {
                return;
            }

            var channel = await StartChannelAsync(next, CancellationToken.None).ConfigureAwait(false);
            // Nobody holds it: it closes by itself unless someone tunes it within the time
            channel.CloseAt ??= DateTimeOffset.UtcNow + TimeSpan.FromSeconds(90);
            _logger.LogInformation("Live channel {Channel} opened ahead of time (faster surfing)", channel.Name);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug(ex, "Pre-warming the next channel failed");
        }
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
                _logger.LogDebug("Live {Label}: {Line}", label, line);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException)
        {
        }
    }

    public static void Kill(Process process)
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

    // ffmpeg may still be writing a last file just after it is stopped: try again a little later
    public void DeleteFolder(string folder)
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
                _logger.LogWarning("Could not remove live channel files in {Folder}", folder);
            }
        });
    }
}
