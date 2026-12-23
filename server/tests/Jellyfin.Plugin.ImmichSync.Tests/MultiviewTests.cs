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
