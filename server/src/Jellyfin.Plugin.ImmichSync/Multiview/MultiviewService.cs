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
    PictureInPicture,

    /// <summary>Four pictures in a 2x2 grid (three channels leave the last quarter black).</summary>
    Quad,

    /// <summary>Picture in picture with the small picture bottom left.</summary>
    PipBottomLeft,

    /// <summary>Picture in picture with the small picture top right.</summary>
    PipTopRight,

    /// <summary>Picture in picture with the small picture top left.</summary>
    PipTopLeft,

    /// <summary>The first channel big on the left, the others (two or three) small in a column on the right.</summary>
    Focus
}

/// <summary>Layout names as the apps send them.</summary>
public static class MultiviewLayouts
{
    /// <summary>A layout from its name: sbs, pip (bottom right), pip-bl, pip-tr, pip-tl, quad, focus.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The layout (side by side when unknown).</returns>
    public static MultiviewLayout Parse(string? name) => (name ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "pip" or "pip-br" => MultiviewLayout.PictureInPicture,
        "pip-bl" => MultiviewLayout.PipBottomLeft,
        "pip-tr" => MultiviewLayout.PipTopRight,
        "pip-tl" => MultiviewLayout.PipTopLeft,
        "quad" => MultiviewLayout.Quad,
        "focus" => MultiviewLayout.Focus,
        _ => MultiviewLayout.SideBySide
    };

    /// <summary>The name of a layout.</summary>
    /// <param name="layout">The layout.</param>
    /// <returns>Its name.</returns>
    public static string Name(MultiviewLayout layout) => layout switch
    {
        MultiviewLayout.PictureInPicture => "pip",
        MultiviewLayout.PipBottomLeft => "pip-bl",
        MultiviewLayout.PipTopRight => "pip-tr",
        MultiviewLayout.PipTopLeft => "pip-tl",
        MultiviewLayout.Quad => "quad",
        MultiviewLayout.Focus => "focus",
        _ => "sbs"
    };

    /// <summary>Whether a layout is one of the picture-in-picture ones.</summary>
    /// <param name="layout">The layout.</param>
    /// <returns>Whether it is.</returns>
    public static bool IsPip(MultiviewLayout layout) =>
        layout is MultiviewLayout.PictureInPicture or MultiviewLayout.PipBottomLeft or MultiviewLayout.PipTopRight or MultiviewLayout.PipTopLeft;

    /// <summary>The layout that fits a number of channels: two take side by side or picture in picture, three or four the grid or Focus.</summary>
    /// <param name="layout">The layout asked for.</param>
    /// <param name="count">How many channels.</param>
    /// <returns>The layout to use.</returns>
    public static MultiviewLayout Fit(MultiviewLayout layout, int count) =>
        count > 2
            ? (layout == MultiviewLayout.Focus ? MultiviewLayout.Focus : MultiviewLayout.Quad)
            : (layout is MultiviewLayout.Quad or MultiviewLayout.Focus ? MultiviewLayout.SideBySide : layout);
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
    private readonly MediaBrowser.Controller.Configuration.IServerConfigurationManager _configuration;

    public MultiviewService(
        ILibraryManager libraryManager,
        ITunerHostManager tunerHostManager,
        IMediaEncoder mediaEncoder,
        IApplicationPaths paths,
        MediaBrowser.Controller.Configuration.IServerConfigurationManager configuration,
        ILogger<MultiviewService> logger)
    {
        _configuration = configuration;
        _libraryManager = libraryManager;
        _tunerHostManager = tunerHostManager;
        _mediaEncoder = mediaEncoder;
        _paths = paths;
        _logger = logger;
        _reaper = new Timer(_ => StopIdleSessions(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
    }

    public string Root => Path.Combine(_paths.TempDirectory, "stingray-multiview");

    public async Task<MultiviewSession> StartAsync(IReadOnlyList<Guid> channels, MultiviewLayout layout, int audioFrom, CancellationToken cancellationToken, EncoderChoice? encoder = null)
    {
        encoder ??= VideoEncoder.FromJellyfin(_configuration);
        if (channels.Count < 2 || channels.Count > 4)
        {
            throw new ArgumentException("Multiview needs two to four channels.", nameof(channels));
        }

        if (channels.Count > 2)
        {
            layout = MultiviewLayouts.Fit(layout, channels.Count);
        }

        var urls = new List<string>();
        foreach (var channel in channels)
        {
            urls.Add(await GetStreamUrlAsync(channel, cancellationToken).ConfigureAwait(false));
        }

        audioFrom = Math.Clamp(audioFrom, 0, channels.Count - 1);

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
        foreach (var argument in BuildArguments(urls, layout, audioFrom, folder, encoder))
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("ffmpeg did not start.");
        var session = new MultiviewSession(id, folder, process);
        _sessions[id] = session;
        _ = DrainLogAsync(session);
        _logger.LogInformation("Multiview {Id} started: {Channels}, {Layout}", id, string.Join(" + ", channels), layout);

        // Wait for the first segments, so the TV does not ask for a playlist that is not there yet
        var playlist = Path.Combine(folder, "main.m3u8");
        for (var i = 0; i < 300 && !process.HasExited; i++)
        {
            if (File.Exists(playlist) && Directory.GetFiles(folder, "*.ts").Length >= 2)
            {
                return session;
            }

            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }

        Stop(id);
        if (process.HasExited && encoder.Kind != VideoEncoder.Cpu)
        {
            // The GPU encoder wouldn't start (busy, or not usable from here): the CPU instead
            _logger.LogWarning("Multiview: the {Encoder} encoder didn't start; using the CPU", encoder);
            Diagnostics.Health.Record("encoder", encoder.Kind, "Multiview");
            return await StartAsync(channels, layout, audioFrom, cancellationToken, EncoderChoice.Cpu).ConfigureAwait(false);
        }

        throw new InvalidOperationException("The combined stream did not start. One of the channels may be off the air.");
    }

    /// <summary>
    /// ffmpeg arguments: two to four inputs, one 1080p picture, audio from one channel, live HLS out. With
    /// <paramref name="allAudio"/>, every channel's sound goes out as its own soundtrack beside the picture
    /// (a master playlist: v.m3u8 for the picture, a0.m3u8-a3.m3u8 for the sound, the chosen one the default),
    /// so the TV can switch the sound without reloading the picture.
    /// </summary>
    public static IReadOnlyList<string> BuildArguments(IReadOnlyList<string> urls, MultiviewLayout layout, int audioFrom, string folder, EncoderChoice? encoder = null, bool allAudio = false)
    {
        const string Fit = "force_original_aspect_ratio=decrease";
        static string Tile(int input, int width, int height, string label)
            => $"[{input}:v]scale={width}:{height}:{Fit},pad={width}:{height}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30[{label}];";

        string filter;
        if (layout == MultiviewLayout.Quad)
        {
            // 2x2 grid of 960x540 tiles; with three channels the fourth tile is black
            filter = string.Concat(Enumerable.Range(0, urls.Count).Select(i => Tile(i, 960, 540, $"t{i}")));
            if (urls.Count == 3)
            {
                filter += "color=c=black:s=960x540:r=30[t3];";
            }

            filter += "[t0][t1][t2][t3]xstack=inputs=4:layout=0_0|w0_0|0_h0|w0_h0[v]";
        }
        else if (layout == MultiviewLayout.SideBySide)
        {
            filter = Tile(0, 960, 540, "a") + Tile(1, 960, 540, "b") + "[a][b]hstack=inputs=2,pad=1920:1080:0:270[v]";
        }
        else if (layout == MultiviewLayout.Focus)
        {
            // The first channel 1440x810 on the left, the others 480x270 stacked on the right, centred on black
            filter = string.Concat(Enumerable.Range(0, urls.Count).Select(i => i == 0 ? Tile(0, 1440, 810, "t0") : Tile(i, 480, 270, $"t{i}")));
            filter += "color=c=black:s=1920x1080:r=30[c0];[c0][t0]overlay=0:135:shortest=1[o0];";
            for (var i = 1; i < urls.Count; i++)
            {
                filter += $"[o{i - 1}][t{i}]overlay=1440:{135 + ((i - 1) * 270)}:shortest=1[{(i == urls.Count - 1 ? "v" : "o" + i)}]" + (i == urls.Count - 1 ? string.Empty : ";");
            }
        }
        else
        {
            var at = layout switch
            {
                MultiviewLayout.PipBottomLeft => "48:main_h-overlay_h-48",
                MultiviewLayout.PipTopRight => "main_w-overlay_w-48:48",
                MultiviewLayout.PipTopLeft => "48:48",
                _ => "main_w-overlay_w-48:main_h-overlay_h-48"
            };
            filter = Tile(0, 1920, 1080, "bg") + Tile(1, 640, 360, "pip") + $"[bg][pip]overlay={at}[v]";
        }

        var arguments = new List<string> { "-hide_banner", "-loglevel", "warning" };
        var firstInput = true;
        foreach (var url in urls)
        {
            if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                arguments.AddRange(["-reconnect", "1", "-reconnect_streamed", "1", "-reconnect_delay_max", "5"]);
            }
            else if (url.EndsWith(".m3u8", StringComparison.Ordinal))
            {
                // A live Multiview's own copy of a channel: start near its newest segments
                arguments.AddRange(["-live_start_index", "-3"]);
            }

            arguments.AddRange(VideoEncoder.InputArguments(encoder, firstInput));
            firstInput = false;
            arguments.AddRange(["-fflags", "+genpts", "-i", url]);
        }

        arguments.AddRange([
            // For VA-API the finished picture goes to the GPU before encoding
            "-filter_complex", VideoEncoder.UploadFilter(encoder) is { Length: > 0 } upload ? filter + ";[v]" + upload + "[vout]" : filter,
            "-map", VideoEncoder.UploadFilter(encoder).Length > 0 ? "[vout]" : "[v]"
        ]);
        if (allAudio)
        {
            for (var i = 0; i < urls.Count; i++)
            {
                arguments.AddRange(["-map", $"{i}:a:0"]);
            }

            arguments.AddRange(VideoEncoder.OutputArguments(encoder, 6000));
            var soundtracks = string.Join(' ', Enumerable.Range(0, urls.Count).Select(i => $"a:{i},agroup:snd,name:a{i}" + (i == audioFrom ? ",default:yes" : string.Empty)));
            arguments.AddRange([
                "-c:a", "aac", "-b:a", "128k", "-ac", "2",
                "-f", "hls", "-hls_time", "2", "-hls_list_size", "8",
                "-hls_flags", "delete_segments+independent_segments+omit_endlist",
                "-master_pl_name", MasterPlaylist,
                "-var_stream_map", "v:0,agroup:snd,name:v " + soundtracks,
                "-hls_segment_filename", Path.Combine(folder, "%v%05d.ts"),
                Path.Combine(folder, "%v.m3u8")
            ]);
            return arguments;
        }

        arguments.AddRange(["-map", $"{audioFrom}:a:0?"]);
        arguments.AddRange(VideoEncoder.OutputArguments(encoder, 6000));
        arguments.AddRange([
            "-c:a", "aac", "-b:a", "160k", "-ac", "2",
            "-f", "hls", "-hls_time", "2", "-hls_list_size", "8",
            "-hls_flags", "delete_segments+independent_segments+omit_endlist",
            "-hls_segment_filename", Path.Combine(folder, "seg%05d.ts"),
            Path.Combine(folder, "main.m3u8")
        ]);
        return arguments;
    }

    /// <summary>The master playlist's name when every channel's sound is sent (see BuildArguments).</summary>
    public const string MasterPlaylist = "master.m3u8";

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
    public async Task<string> GetStreamUrlAsync(Guid channelId, CancellationToken cancellationToken)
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
