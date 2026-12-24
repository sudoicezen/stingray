using System.Collections.Generic;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Configuration;

namespace Jellyfin.Plugin.ImmichSync.Multiview;

/// <summary>What to encode with: the kind (nvenc, qsv, vaapi, amf, videotoolbox, cpu), the VA-API device and Jellyfin's encoder preset.</summary>
/// <param name="Kind">The encoder kind.</param>
/// <param name="Device">The VA-API device (vaapi only).</param>
/// <param name="Preset">Jellyfin's encoder preset ("auto", "veryfast", ...).</param>
public sealed record EncoderChoice(string Kind, string? Device = null, string? Preset = null)
{
    public static readonly EncoderChoice Cpu = new(VideoEncoder.Cpu);

    public override string ToString() => Kind;
}

/// <summary>
/// The video encoder for what Stingray Server encodes itself (Multiview pictures, a channel that can't be copied),
/// taken from Jellyfin's own transcoding settings (Dashboard > Playback > Transcoding): hardware acceleration type,
/// VA-API device and encoder preset, so a server with a GPU doesn't encode on its CPU. The CPU (libx264) when hardware
/// encoding is off or the type isn't one Stingray can drive, and as the fallback when the hardware encoder won't start.
/// </summary>
public static class VideoEncoder
{
    public const string Cpu = "cpu";

    private static readonly HashSet<string> X264Presets = ["ultrafast", "superfast", "veryfast", "faster", "fast", "medium", "slow", "slower", "veryslow"];

    /// <summary>What Jellyfin's settings call for.</summary>
    /// <param name="configuration">Jellyfin's configuration.</param>
    /// <returns>The encoder choice.</returns>
    public static EncoderChoice FromJellyfin(IConfigurationManager configuration)
    {
        if (configuration.GetConfiguration("encoding") is not EncodingOptions options)
        {
            return EncoderChoice.Cpu;
        }

        var kind = options.EnableHardwareEncoding ? Kind(options.HardwareAccelerationType.ToString()) : Cpu;
        return new EncoderChoice(kind, string.IsNullOrWhiteSpace(options.VaapiDevice) ? "/dev/dri/renderD128" : options.VaapiDevice, options.EncoderPreset.ToString());
    }

    /// <summary>The encoder kind for a Jellyfin hardware acceleration type (others fall back to the CPU).</summary>
    /// <param name="type">Jellyfin's type name.</param>
    /// <returns>The encoder kind.</returns>
    public static string Kind(string? type) => (type ?? string.Empty).ToLowerInvariant() switch
    {
        "nvenc" => "nvenc",
        "qsv" => "qsv",
        "vaapi" => "vaapi",
        "amf" => "amf",
        "videotoolbox" => "videotoolbox",
        _ => Cpu
    };

    /// <summary>Arguments placed before an input: NVIDIA decoding (frames come back to memory for the filters), and for VA-API the device, once.</summary>
    /// <param name="encoder">The encoder.</param>
    /// <param name="firstInput">Whether this is the first input.</param>
    /// <returns>Arguments.</returns>
    public static IReadOnlyList<string> InputArguments(EncoderChoice? encoder, bool firstInput = true) => (encoder?.Kind ?? Cpu) switch
    {
        "nvenc" => ["-hwaccel", "cuda"],
        "vaapi" when firstInput => ["-init_hw_device", $"vaapi=va:{encoder!.Device}", "-filter_hw_device", "va"],
        _ => []
    };

    /// <summary>The filter that hands finished frames to the encoder ("" when none is needed).</summary>
    /// <param name="encoder">The encoder.</param>
    /// <returns>A filter, such as "format=nv12,hwupload".</returns>
    public static string UploadFilter(EncoderChoice? encoder) => encoder?.Kind == "vaapi" ? "format=nv12,hwupload" : string.Empty;

    /// <summary>H.264 at a steady bit rate with a keyframe every 60 frames, for HLS, with Jellyfin's preset where it applies.</summary>
    /// <param name="encoder">The encoder.</param>
    /// <param name="kbps">Bit rate in kbit/s.</param>
    /// <returns>Arguments.</returns>
    public static IReadOnlyList<string> OutputArguments(EncoderChoice? encoder, int kbps)
    {
        var preset = (encoder?.Preset ?? string.Empty).ToLowerInvariant();
        var x264 = X264Presets.Contains(preset) ? preset : "veryfast";
        var args = (encoder?.Kind ?? Cpu) switch
        {
            "nvenc" => new List<string> { "-c:v", "h264_nvenc", "-preset", NvencPreset(preset), "-tune", "ll", "-rc", "cbr", "-forced-idr", "1", "-profile:v", "high", "-pix_fmt", "yuv420p" },
            "qsv" => new List<string> { "-c:v", "h264_qsv", "-preset", X264Presets.Contains(preset) ? preset : "veryfast", "-profile:v", "high", "-pix_fmt", "nv12" },
            "vaapi" => new List<string> { "-c:v", "h264_vaapi", "-rc_mode", "CBR", "-profile:v", "high" },
            "amf" => new List<string> { "-c:v", "h264_amf", "-usage", "lowlatency", "-rc", "cbr", "-profile:v", "high", "-pix_fmt", "yuv420p" },
            "videotoolbox" => new List<string> { "-c:v", "h264_videotoolbox", "-realtime", "1", "-profile:v", "high", "-pix_fmt", "yuv420p" },
            _ => new List<string> { "-c:v", "libx264", "-preset", x264, "-tune", "zerolatency", "-pix_fmt", "yuv420p", "-profile:v", "high", "-level", "4.1", "-sc_threshold", "0" }
        };
        args.AddRange(["-b:v", $"{kbps}k", "-maxrate", $"{kbps}k", "-bufsize", $"{kbps * 2}k", "-g", "60", "-keyint_min", "60"]);
        return args;
    }

    // Jellyfin's preset names, as NVENC's p1 (fastest) to p7 (best)
    private static string NvencPreset(string preset) => preset switch
    {
        "ultrafast" or "superfast" => "p1",
        "veryfast" => "p2",
        "faster" => "p3",
        "fast" => "p4",
        "medium" => "p5",
        "slow" => "p6",
        "slower" or "veryslow" => "p7",
        _ => "p4"
    };
}
