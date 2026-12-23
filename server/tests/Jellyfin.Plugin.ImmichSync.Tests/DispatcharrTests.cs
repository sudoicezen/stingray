using System.Text.Json;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class DispatcharrTests
{
    private static DispatcharrStatus Parse(string accounts, string stats)
    {
        using var a = JsonDocument.Parse(accounts);
        using var s = JsonDocument.Parse(stats);
        return DispatcharrClient.Parse(a.RootElement, s.RootElement);
    }

    private const string TwoLive = """{"live":{"channels":[{"channel_id":"AAAAAAAA-0000-0000-0000-000000000001","channel_name":"TLC"},{"channel_id":"aaaaaaaa-0000-0000-0000-000000000002","name":"CNN"}],"count":2}}""";

    [Fact]
    public void AddsUpActiveProfilesAndCountsLiveChannels()
    {
        var status = Parse(
            """[{"is_active":true,"max_streams":3,"profiles":[{"is_active":true,"max_streams":3},{"is_active":true,"max_streams":2},{"is_active":false,"max_streams":9}]}]""",
            TwoLive);
        Assert.Equal(5, status.Limit);
        Assert.Equal(2, status.InUse);
        Assert.Equal(3, status.Free);
        Assert.Contains("aaaaaaaa-0000-0000-0000-000000000001", status.LiveChannels);
        Assert.Equal("TLC", status.Names["aaaaaaaa-0000-0000-0000-000000000001"]);
        Assert.Equal("CNN", status.Names["aaaaaaaa-0000-0000-0000-000000000002"]);
    }

    [Fact]
    public void ZeroMeansUnlimited()
    {
        var status = Parse("""[{"is_active":true,"max_streams":0,"profiles":[{"is_active":true,"max_streams":0}]}]""", TwoLive);
        Assert.Null(status.Limit);
        Assert.Null(status.Free);
    }

    [Fact]
    public void SkipsInactiveAndBuiltInAccountsAndReadsPages()
    {
        var status = Parse(
            """{"results":[{"is_active":true,"locked":true,"max_streams":0,"profiles":[]},{"is_active":false,"max_streams":0},{"is_active":true,"max_streams":4,"profiles":[]}]}""",
            TwoLive);
        Assert.Equal(4, status.Limit);
        Assert.Equal(2, status.Free);
    }

    [Fact]
    public void FreeNeverGoesBelowZero()
    {
        var status = Parse("""[{"is_active":true,"max_streams":1,"profiles":[{"is_active":true,"max_streams":1}]}]""", TwoLive);
        Assert.Equal(0, status.Free);
    }
}

public class DispatcharrAddressTests
{
    [Theory]
    [InlineData("dispatcharr", "http://dispatcharr:9191")]
    [InlineData("  http://dispatcharr/ ", "http://dispatcharr:9191")]
    [InlineData("192.168.1.10:32794", "http://192.168.1.10:32794")]
    [InlineData("http://192.168.1.10:32794/", "http://192.168.1.10:32794")]
    [InlineData("https://tv.example.com:443", "https://tv.example.com:443")]
    [InlineData("", "")]
    public void CompletesTheAddress(string given, string expected) =>
        Assert.Equal(expected, DispatcharrClient.Normalize(given));
}
