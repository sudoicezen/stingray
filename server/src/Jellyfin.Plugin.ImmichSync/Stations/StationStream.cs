using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Multiview;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Stations;

/// <summary>
/// A station as a live stream: the programme on now from where it has got to, then the next one straight after, as
/// one endless MPEG-TS, like a TV channel. Every programme is encoded to the same shape (1080p H.264, stereo AAC, with
/// the server's own encoder from its transcoding settings), so the player sees one steady stream however different the
/// files are, and the timestamps carry on across programmes. One ffmpeg per viewer; it stops when they do.
/// </summary>
public sealed class StationStream(StationService stations, ILibraryManager library, IMediaEncoder mediaEncoder, IConfigurationManager configuration, ILogger<StationStream> logger)
{
    /// <summary>The ffmpeg arguments for one programme.</summary>
    /// <param name="path">The file.</param>
    /// <param name="offset">Where to start in it (seconds).</param>
    /// <param name="length">How long to play (seconds).</param>
    /// <param name="tsOffset">Where this programme sits in the stream (seconds), so timestamps keep climbing.</param>
    /// <param name="encoder">The video encoder.</param>
    /// <returns>Arguments.</returns>
    public static IReadOnlyList<string> Arguments(string path, double offset, double length, double tsOffset, EncoderChoice encoder)
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin" };
        args.AddRange(VideoEncoder.InputArguments(encoder));
        args.AddRange(["-ss", Seconds(offset), "-re", "-i", path, "-t", Seconds(length), "-map", "0:v:0", "-map", "0:a:0?", "-sn", "-dn"]);
        var filter = "scale=1920:1080:force_original_aspect_ratio=decrease,pad=1920:1080:(ow-iw)/2:(oh-ih)/2,setsar=1";
        if (VideoEncoder.UploadFilter(encoder) is { Length: > 0 } upload)
        {
            filter += "," + upload;
        }

        args.AddRange(["-vf", filter]);
        args.AddRange(VideoEncoder.OutputArguments(encoder, 8000));
        args.AddRange([
            "-c:a", "aac", "-b:a", "192k", "-ac", "2", "-ar", "48000",
            "-output_ts_offset", Seconds(tsOffset), "-mpegts_flags", "+resend_headers", "-mpegts_service_id", "1",
            "-f", "mpegts", "pipe:1"
        ]);
        return args;
    }

    /// <summary>Streams a station into <paramref name="output"/> until the viewer goes or nothing more is planned.</summary>
    /// <param name="stationId">The station.</param>
    /// <param name="output">Where to write.</param>
    /// <param name="cancellationToken">Stops when the viewer goes.</param>
    /// <returns>A task.</returns>
    public async Task RunAsync(string stationId, Stream output, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var encoder = VideoEncoder.FromJellyfin(configuration);
        var failures = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            var (on, next) = stations.At(stationId, now);
            var slot = on ?? next;
            if (slot is null)
            {
                logger.LogInformation("Stingray: station {Station} has nothing planned; ending its stream", stationId);
                return;
            }

            if (slot.Start > now)
            {
                await Task.Delay(slot.Start - now, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var item = library.GetItemById(slot.ItemId);
            var length = (slot.End - now).TotalSeconds;
            if (item?.Path is not { Length: > 0 } path || !File.Exists(path) || length < 1)
            {
                // A file that's gone: skip to the next programme rather than ending the channel
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(length, 1, 30)), cancellationToken).ConfigureAwait(false);
                continue;
            }

            var started = clock.Elapsed;
            var wrote = await PlayAsync(Arguments(path, (now - slot.Start).TotalSeconds, length, started.TotalSeconds, encoder), output, cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (!wrote && clock.Elapsed - started < TimeSpan.FromSeconds(5))
            {
                if (encoder.Kind != VideoEncoder.Cpu)
                {
                    logger.LogWarning("Stingray: station {Station}: the {Encoder} encoder didn't start; using the CPU", stationId, encoder.Kind);
                    encoder = EncoderChoice.Cpu;
                    continue;
                }

                if (++failures >= 3)
                {
                    logger.LogWarning("Stingray: station {Station} couldn't play {Title}; ending its stream", stationId, slot.Title);
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
                continue;
            }

            failures = 0;
        }
    }

    // One ffmpeg run, its output copied to the viewer. Returns whether anything was written.
    private async Task<bool> PlayAsync(IReadOnlyList<string> args, Stream output, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(mediaEncoder.EncoderPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            CreateNoWindow = true
        };
        foreach (var a in args)
        {
            start.ArgumentList.Add(a);
        }

        using var process = new Process { StartInfo = start };
        var errors = new System.Text.StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { } line && errors.Length < 2000)
            {
                errors.AppendLine(line);
            }
        };
        process.Start();
        process.BeginErrorReadLine();
        var wrote = false;
        try
        {
            var buffer = new byte[188 * 700];
            var source = process.StandardOutput.BaseStream;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                wrote = true;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException)
        {
            // the viewer went
        }
        finally
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
            catch (InvalidOperationException)
            {
            }
        }

        if (!wrote && errors.Length > 0)
        {
            logger.LogWarning("Stingray: station programme didn't play: {Errors}", errors.ToString().Trim());
        }

        return wrote;
    }

    private static string Seconds(double s) => Math.Max(0, s).ToString("0.###", CultureInfo.InvariantCulture);
}
