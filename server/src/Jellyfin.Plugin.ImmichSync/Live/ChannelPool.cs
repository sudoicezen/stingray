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
public sealed record Viewer(string UserName, string DeviceName, bool IsAdmin);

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
    private readonly ILogger<ChannelPool> _logger;
    private readonly Timer _reaper;
    private int _reaping;

    public ChannelPool(
        MultiviewService multiview,
        ILibraryManager libraryManager,
        IMediaEncoder mediaEncoder,
        IApplicationPaths paths,
        DispatcharrClient dispatcharr,
        ILogger<ChannelPool> logger)
    {
        _multiview = multiview;
        _libraryManager = libraryManager;
        _mediaEncoder = mediaEncoder;
        _paths = paths;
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

            channel ??= await StartChannelAsync(channelId, cancellationToken).ConfigureAwait(false);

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

    private async Task<PooledChannel> StartChannelAsync(Guid channelId, CancellationToken cancellationToken)
    {
        var url = await _multiview.GetStreamUrlAsync(channelId, cancellationToken).ConfigureAwait(false);
        var name = _libraryManager.GetItemById(channelId)?.Name ?? channelId.ToString("N");

        // With Dispatcharr linked: don't ask for a stream the TV service can't give. Idle channels make way first.
        if (_dispatcharr.IsConfigured)
        {
            for (var i = 0; i < 3; i++)
            {
                var free = await _dispatcharr.FreeStreamsAsync(url, cancellationToken).ConfigureAwait(false);
                if (free is null or > 0)
                {
                    break;
                }

                if (!CloseOldestIdle("making room for " + name))
                {
                    throw new ChannelUnavailableException($"All of your TV service's streams are in use, so {name} can't start. Stop watching a channel on another TV and try again.", outOfStreams: true);
                }

                // Dispatcharr may keep the source open a few seconds after its last viewer leaves
                await Task.Delay(TimeSpan.FromSeconds(4), cancellationToken).ConfigureAwait(false);
            }
        }

        var folder = Path.Combine(Root, $"c{channelId:N}-{DateTime.UtcNow.Ticks:x}");
        Directory.CreateDirectory(folder);
        var copy = Plugin.Instance?.Configuration.MultiviewCopyVideo ?? true;
        var channel = new PooledChannel
        {
            ChannelId = channelId,
            Name = name,
            Folder = folder,
            Url = url,
            Ffmpeg = StartFfmpeg(TapArguments(url, folder, copy, BufferSegments), $"channel {name}"),
            Converted = !copy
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
                        channel.Ffmpeg = StartFfmpeg(TapArguments(channel.Url, channel.Folder, false, BufferSegments), $"channel {channel.Name}");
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
