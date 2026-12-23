using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Multiview;

public enum MultiviewLayout
{
    /// <summary>Two pictures of equal size next to each other.</summary>
    SideBySide,

    /// <summary>The main channel full screen, the second one small in the bottom right corner.</summary>
    PictureInPicture
}

public sealed record MultiviewSession(Guid Id, string Folder, Process Ffmpeg)
{
    public DateTimeOffset LastRequest { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Roku apps can play only one video at a time (Roku developer forum, Roku staff). Multiview therefore
/// combines two live channels on the server with ffmpeg into one HLS stream that the TV plays.
/// Sessions stop on their own when the TV stops asking for segments.
/// </summary>
public sealed class MultiviewService : IDisposable
{
    public const int MaxSessions = 2;
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(45);

    private readonly ConcurrentDictionary<Guid, MultiviewSession> _sessions = new();
    private readonly ILibraryManager _libraryManager;
    private readonly ITunerHostManager _tunerHostManager;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IApplicationPaths _paths;
    private readonly ILogger<MultiviewService> _logger;
    private readonly Timer _reaper;

    public MultiviewService(
        ILibraryManager libraryManager,
        ITunerHostManager tunerHostManager,
        IMediaEncoder mediaEncoder,
        IApplicationPaths paths,
        ILogger<MultiviewService> logger)
    {
        _libraryManager = libraryManager;
        _tunerHostManager = tunerHostManager;
        _mediaEncoder = mediaEncoder;
        _paths = paths;
        _logger = logger;
        _reaper = new Timer(_ => StopIdleSessions(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
    }

    public string Root => Path.Combine(_paths.TempDirectory, "stingray-multiview");

    public async Task<MultiviewSession> StartAsync(Guid mainChannel, Guid secondChannel, MultiviewLayout layout, bool audioFromSecond, CancellationToken cancellationToken)
    {
        var main = await GetStreamUrlAsync(mainChannel, cancellationToken).ConfigureAwait(false);
        var second = await GetStreamUrlAsync(secondChannel, cancellationToken).ConfigureAwait(false);

        // Keep at most MaxSessions running: the oldest makes room
        foreach (var old in _sessions.Values.OrderBy(s => s.LastRequest).Take(Math.Max(0, _sessions.Count - MaxSessions + 1)))
        {
            Stop(old.Id);
        }

        var id = Guid.NewGuid();
        var folder = Path.Combine(Root, id.ToString("N"));
        Directory.CreateDirectory(folder);

        var start = new ProcessStartInfo(_mediaEncoder.EncoderPath)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in BuildArguments(main, second, layout, audioFromSecond, folder))
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("ffmpeg did not start.");
        var session = new MultiviewSession(id, folder, process);
        _sessions[id] = session;
        _ = DrainLogAsync(session);
        _logger.LogInformation("Multiview {Id} started: {Main} + {Second}, {Layout}", id, mainChannel, secondChannel, layout);

        // Wait for the first segments, so the TV does not ask for a playlist that is not there yet
        var playlist = Path.Combine(folder, "main.m3u8");
        for (var i = 0; i < 60 && !process.HasExited; i++)
        {
            if (File.Exists(playlist) && Directory.GetFiles(folder, "*.ts").Length >= 2)
            {
                return session;
            }

            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }

        Stop(id);
        throw new InvalidOperationException("The combined stream did not start. One of the channels may be off the air.");
    }

    /// <summary>ffmpeg arguments: two inputs, one 1080p picture, audio from one channel, live HLS out.</summary>
    public static IReadOnlyList<string> BuildArguments(string main, string second, MultiviewLayout layout, bool audioFromSecond, string folder)
    {
        const string Fit = "force_original_aspect_ratio=decrease";
        var filter = layout == MultiviewLayout.SideBySide
            ? $"[0:v]scale=960:540:{Fit},pad=960:540:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30[a];"
              + $"[1:v]scale=960:540:{Fit},pad=960:540:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30[b];"
              + "[a][b]hstack=inputs=2,pad=1920:1080:0:270[v]"
            : $"[0:v]scale=1920:1080:{Fit},pad=1920:1080:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30[bg];"
              + $"[1:v]scale=640:360:{Fit},pad=640:360:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30[pip];"
              + "[bg][pip]overlay=main_w-overlay_w-48:main_h-overlay_h-48[v]";

        var arguments = new List<string> { "-hide_banner", "-loglevel", "warning" };
        foreach (var url in new[] { main, second })
        {
            if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                arguments.AddRange(["-reconnect", "1", "-reconnect_streamed", "1", "-reconnect_delay_max", "5"]);
            }

            arguments.AddRange(["-fflags", "+genpts", "-i", url]);
        }

        arguments.AddRange([
            "-filter_complex", filter,
            "-map", "[v]",
            "-map", audioFromSecond ? "1:a:0?" : "0:a:0?",
            "-c:v", "libx264", "-preset", "veryfast", "-tune", "zerolatency", "-pix_fmt", "yuv420p",
            "-profile:v", "high", "-level", "4.1",
            "-b:v", "6000k", "-maxrate", "6000k", "-bufsize", "12000k",
            "-g", "60", "-keyint_min", "60", "-sc_threshold", "0",
            "-c:a", "aac", "-b:a", "160k", "-ac", "2",
            "-f", "hls", "-hls_time", "2", "-hls_list_size", "8",
            "-hls_flags", "delete_segments+independent_segments+omit_endlist",
            "-hls_segment_filename", Path.Combine(folder, "seg%05d.ts"),
            Path.Combine(folder, "main.m3u8")
        ]);
        return arguments;
    }

    public MultiviewSession? Get(Guid id) => _sessions.TryGetValue(id, out var session) ? session : null;

    public void Stop(Guid id)
    {
        if (!_sessions.TryRemove(id, out var session))
        {
            return;
        }

        try
        {
            if (!session.Ffmpeg.HasExited)
            {
                session.Ffmpeg.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }

        session.Ffmpeg.Dispose();
        try
        {
            Directory.Delete(session.Folder, recursive: true);
        }
        catch (IOException)
        {
        }

        _logger.LogInformation("Multiview {Id} stopped", id);
    }

    public void Dispose()
    {
        _reaper.Dispose();
        foreach (var id in _sessions.Keys)
        {
            Stop(id);
        }
    }

    private void StopIdleSessions()
    {
        foreach (var session in _sessions.Values)
        {
            if (session.Ffmpeg.HasExited || DateTimeOffset.UtcNow - session.LastRequest > IdleTimeout)
            {
                Stop(session.Id);
            }
        }
    }

    private async Task DrainLogAsync(MultiviewSession session)
    {
        try
        {
            while (await session.Ffmpeg.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                _logger.LogDebug("Multiview {Id}: {Line}", session.Id, line);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException)
        {
        }
    }

    /// <summary>The stream address of a live channel, as its tuner (here an M3U playlist) reports it.</summary>
    private async Task<string> GetStreamUrlAsync(Guid channelId, CancellationToken cancellationToken)
    {
        if (_libraryManager.GetItemById(channelId) is not LiveTvChannel channel || string.IsNullOrEmpty(channel.ExternalId))
        {
            throw new ArgumentException($"{channelId} is not a live TV channel.", nameof(channelId));
        }

        foreach (var host in _tunerHostManager.TunerHosts)
        {
            try
            {
                var sources = await host.GetChannelStreamMediaSources(channel.ExternalId, cancellationToken).ConfigureAwait(false);
                var path = sources.Select(s => s.Path).FirstOrDefault(p => !string.IsNullOrEmpty(p));
                if (path is not null)
                {
                    return path;
                }
            }
            catch (NotImplementedException)
            {
            }
        }

        throw new ArgumentException($"No stream address for channel {channel.Name}.", nameof(channelId));
    }
}
