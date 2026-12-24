using Jellyfin.Plugin.ImmichSync.Multiview;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class MultiviewTests
{
    private static string Filter(IReadOnlyList<string> args) => args[args.ToList().IndexOf("-filter_complex") + 1];

    private static int Inputs(IReadOnlyList<string> args) => args.Count(a => a == "-i");

    [Fact]
    public void SideBySideHasTwoInputsAndAudioFromTheChosenChannel()
    {
        var args = MultiviewService.BuildArguments(["http://a", "http://b"], MultiviewLayout.SideBySide, 1, "/tmp/x");
        Assert.Equal(2, Inputs(args));
        Assert.Contains("hstack=inputs=2", Filter(args), StringComparison.Ordinal);
        Assert.Contains("1:a:0?", args);
    }

    [Fact]
    public void QuadWithFourChannelsStacksFourTiles()
    {
        var args = MultiviewService.BuildArguments(["http://a", "http://b", "http://c", "http://d"], MultiviewLayout.Quad, 3, "/tmp/x");
        Assert.Equal(4, Inputs(args));
        Assert.Contains("xstack=inputs=4:layout=0_0|w0_0|0_h0|w0_h0", Filter(args), StringComparison.Ordinal);
        Assert.DoesNotContain("color=c=black", Filter(args), StringComparison.Ordinal);
        Assert.Contains("3:a:0?", args);
    }

    [Fact]
    public void QuadWithThreeChannelsFillsTheLastTileWithBlack()
    {
        var args = MultiviewService.BuildArguments(["http://a", "http://b", "http://c"], MultiviewLayout.Quad, 0, "/tmp/x");
        Assert.Equal(3, Inputs(args));
        Assert.Contains("color=c=black:s=960x540:r=30[t3]", Filter(args), StringComparison.Ordinal);
    }
}

public class LiveMultiviewTests
{
    [Fact]
    public void TapCopiesVideoAndConvertsAudioWithABuffer()
    {
        var args = LiveMultiviewService.TapArguments("http://a", "/tmp/c", copyVideo: true, bufferSegments: 900);
        var list = args.ToList();
        Assert.Equal("copy", list[list.IndexOf("-c:v") + 1]);
        Assert.Equal("aac", list[list.IndexOf("-c:a") + 1]);
        Assert.Equal("900", list[list.IndexOf("-hls_list_size") + 1]);
        Assert.EndsWith("index.m3u8", list[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void TapCanReencodeVideo()
    {
        var list = LiveMultiviewService.TapArguments("http://a", "/tmp/c", copyVideo: false, bufferSegments: 30).ToList();
        Assert.Equal("libx264", list[list.IndexOf("-c:v") + 1]);
    }
}

public class PlaylistTrimTests
{
    private const string Playlist = "#EXTM3U\n#EXT-X-VERSION:6\n#EXT-X-TARGETDURATION:2\n#EXT-X-MEDIA-SEQUENCE:0\n#EXTINF:2.0,\nseg000000.ts\n#EXTINF:2.0,\nseg000001.ts\n#EXTINF:2.0,\nseg000002.ts\n#EXTINF:2.0,\nseg000003.ts\n";

    [Fact]
    public void TrimKeepsSegmentsFromTheGivenNumber()
    {
        var trimmed = Jellyfin.Plugin.ImmichSync.Api.StingrayController.TrimPlaylist(Playlist, 2);
        Assert.Contains("#EXT-X-MEDIA-SEQUENCE:2", trimmed, StringComparison.Ordinal);
        Assert.DoesNotContain("seg000001.ts", trimmed, StringComparison.Ordinal);
        Assert.Contains("seg000002.ts", trimmed, StringComparison.Ordinal);
        Assert.Contains("seg000003.ts", trimmed, StringComparison.Ordinal);
        Assert.StartsWith("#EXTM3U\n", trimmed, StringComparison.Ordinal);
    }

    [Fact]
    public void TrimPastTheEndLeavesThePlaylistAlone()
    {
        Assert.Equal(Playlist, Jellyfin.Plugin.ImmichSync.Api.StingrayController.TrimPlaylist(Playlist, 99));
    }
}

public class SegmentHealthTests
{
    [Fact]
    public void LostFramesAreBad()
    {
        // FOX 7 after a feed switch: 75 frames in 5 seconds against 60 a second
        var usual = Jellyfin.Plugin.ImmichSync.Live.SegmentHealth.Learn(null, 59.94);
        var rate = Jellyfin.Plugin.ImmichSync.Live.SegmentHealth.Rate(75, 4.982);
        Assert.NotNull(rate);
        Assert.True(Jellyfin.Plugin.ImmichSync.Live.SegmentHealth.IsBad(usual, rate!.Value));
    }

    [Fact]
    public void SmallDipsAndUnknownRatesAreFine()
    {
        Assert.False(Jellyfin.Plugin.ImmichSync.Live.SegmentHealth.IsBad(59.94, 50));
        Assert.False(Jellyfin.Plugin.ImmichSync.Live.SegmentHealth.IsBad(null, 5));
        Assert.False(Jellyfin.Plugin.ImmichSync.Live.SegmentHealth.IsBad(8, 1));
        Assert.Null(Jellyfin.Plugin.ImmichSync.Live.SegmentHealth.Rate(0, 2));
        Assert.Null(Jellyfin.Plugin.ImmichSync.Live.SegmentHealth.Rate(30, 0.1));
    }

    [Fact]
    public void UsualRateIsTheHighestSeen()
    {
        Assert.Equal(59.94, Jellyfin.Plugin.ImmichSync.Live.SegmentHealth.Learn(29.97, 59.94));
        Assert.Equal(59.94, Jellyfin.Plugin.ImmichSync.Live.SegmentHealth.Learn(59.94, 20));
    }

    [Fact]
    public void RestartedCopyAppendsToThePlaylist()
    {
        var list = Jellyfin.Plugin.ImmichSync.Live.ChannelPool.TapArguments("http://a", "/tmp/c", true, 30, append: true).ToList();
        Assert.Contains("append_list", list[list.IndexOf("-hls_flags") + 1], StringComparison.Ordinal);
    }
}

public class PlaylistBreakTests
{
    private const string Playlist = "#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:2\n#EXT-X-MEDIA-SEQUENCE:0\n#EXTINF:2.0,\nseg000000.ts\n#EXT-X-DISCONTINUITY\n#EXTINF:2.0,\nseg000001.ts\n#EXTINF:2.0,\nseg000002.ts\n#EXT-X-DISCONTINUITY\n#EXTINF:2.0,\nseg000003.ts\n";

    [Fact]
    public void BreaksStayWithTheirSegments()
    {
        var trimmed = Jellyfin.Plugin.ImmichSync.Api.StingrayController.TrimPlaylist(Playlist, 2);
        Assert.Equal("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:2\n#EXT-X-MEDIA-SEQUENCE:2\n#EXTINF:2.0,\nseg000002.ts\n#EXT-X-DISCONTINUITY\n#EXTINF:2.0,\nseg000003.ts\n", trimmed);
    }
}

public class VideoEncoderTests
{
    [Fact]
    public void GpuServersEncodeOnTheGpu()
    {
        var urls = new[] { "/a/index.m3u8", "/b/index.m3u8" };
        var nvenc = Jellyfin.Plugin.ImmichSync.Multiview.MultiviewService.BuildArguments(urls, Jellyfin.Plugin.ImmichSync.Multiview.MultiviewLayout.SideBySide, 0, "/tmp/x", new Jellyfin.Plugin.ImmichSync.Multiview.EncoderChoice("nvenc", null, "auto")).ToList();
        Assert.Equal("h264_nvenc", nvenc[nvenc.IndexOf("-c:v") + 1]);
        Assert.Equal(2, nvenc.Count(a => a == "-hwaccel"));
        var cpu = Jellyfin.Plugin.ImmichSync.Multiview.MultiviewService.BuildArguments(urls, Jellyfin.Plugin.ImmichSync.Multiview.MultiviewLayout.SideBySide, 0, "/tmp/x").ToList();
        Assert.Equal("libx264", cpu[cpu.IndexOf("-c:v") + 1]);
        Assert.DoesNotContain("-hwaccel", cpu);
        Assert.Equal("veryfast", cpu[cpu.IndexOf("-preset") + 1]);
    }

    [Fact]
    public void VaapiUploadsThePictureAndJellyfinsPresetIsUsed()
    {
        var urls = new[] { "/a/index.m3u8", "/b/index.m3u8" };
        var vaapi = Jellyfin.Plugin.ImmichSync.Multiview.MultiviewService.BuildArguments(urls, Jellyfin.Plugin.ImmichSync.Multiview.MultiviewLayout.SideBySide, 0, "/tmp/x", new Jellyfin.Plugin.ImmichSync.Multiview.EncoderChoice("vaapi", "/dev/dri/renderD128", "auto")).ToList();
        Assert.Equal("h264_vaapi", vaapi[vaapi.IndexOf("-c:v") + 1]);
        Assert.Single(vaapi, a => a == "-init_hw_device");
        Assert.EndsWith("hwupload[vout]", vaapi[vaapi.IndexOf("-filter_complex") + 1], StringComparison.Ordinal);
        Assert.Equal("[vout]", vaapi[vaapi.IndexOf("-map") + 1]);
        var slow = Jellyfin.Plugin.ImmichSync.Multiview.VideoEncoder.OutputArguments(new Jellyfin.Plugin.ImmichSync.Multiview.EncoderChoice("cpu", null, "medium"), 6000).ToList();
        Assert.Equal("medium", slow[slow.IndexOf("-preset") + 1]);
        var nv = Jellyfin.Plugin.ImmichSync.Multiview.VideoEncoder.OutputArguments(new Jellyfin.Plugin.ImmichSync.Multiview.EncoderChoice("nvenc", null, "veryfast"), 6000).ToList();
        Assert.Equal("p2", nv[nv.IndexOf("-preset") + 1]);
    }

    [Theory]
    [InlineData("nvenc", "nvenc")]
    [InlineData("Nvenc", "nvenc")]
    [InlineData("qsv", "qsv")]
    [InlineData("vaapi", "vaapi")]
    [InlineData("none", "cpu")]
    [InlineData(null, "cpu")]
    public void KindsFallBackToTheCpu(string? type, string expected)
    {
        Assert.Equal(expected, Jellyfin.Plugin.ImmichSync.Multiview.VideoEncoder.Kind(type));
    }
}

public class PrewarmTests
{
    [Fact]
    public void NextChannelIsByNumberAndWraps()
    {
        var a = System.Guid.NewGuid(); var b = System.Guid.NewGuid(); var c = System.Guid.NewGuid();
        var order = new System.Collections.Generic.List<(System.Guid, double)> { (c, 36), (a, 7), (b, 24) };
        Assert.Equal(b, Jellyfin.Plugin.ImmichSync.Live.ChannelPool.NextChannel(order, a));
        Assert.Equal(a, Jellyfin.Plugin.ImmichSync.Live.ChannelPool.NextChannel(order, c));
        Assert.Null(Jellyfin.Plugin.ImmichSync.Live.ChannelPool.NextChannel(order, System.Guid.NewGuid()));
    }
}
