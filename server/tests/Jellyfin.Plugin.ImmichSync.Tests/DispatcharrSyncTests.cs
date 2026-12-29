using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class DispatcharrSyncTests
{
    private static List<JsonElement> Json(string text) => JsonDocument.Parse(text).RootElement.EnumerateArray().ToList();

    private const string Channels = """
        [{"id":1,"channel_number":7.0,"effective_channel_number":7.0,"name":"FOX 7","effective_name":"FOX 7","channel_group_id":3,"effective_channel_group_id":3,"hidden_from_output":false,"epg_data_id":10},
         {"id":2,"channel_number":1004.0,"effective_channel_number":1004.0,"name":"Fox News","effective_name":"Fox News","channel_group_id":4,"effective_channel_group_id":4,"hidden_from_output":false,"epg_data_id":11}]
        """;

    private const string Profiles = """[{"id":3,"name":"News","channels":[1,2]}]""";

    [Fact]
    public void NothingChangedSaysNothing()
    {
        var a = DispatcharrSync.Lineup(Json(Channels), Json(Profiles));
        var b = DispatcharrSync.Lineup(Json(Channels), Json(Profiles));
        Assert.Equal(string.Empty, DispatcharrSync.Describe(a, b));
    }

    [Fact]
    public void ChangesAreCountedAndNamed()
    {
        var before = DispatcharrSync.Lineup(Json(Channels), Json(Profiles));
        var after = DispatcharrSync.Lineup(
            Json(Channels.Replace("1004.0", "100.0").Replace("\"channel_group_id\":4,\"effective_channel_group_id\":4", "\"channel_group_id\":9,\"effective_channel_group_id\":9")
                .Replace("{\"id\":1,", "{\"id\":5,")),
            Json("""[{"id":3,"name":"News","channels":[5,2]}]"""));
        Assert.Equal("1 added, 1 removed, 1 renumbered, 1 moved to another group", DispatcharrSync.Describe(before, after));
    }

    [Fact]
    public void MovingBetweenLineupsCounts()
    {
        var before = DispatcharrSync.Lineup(Json(Channels), Json(Profiles));
        var after = DispatcharrSync.Lineup(Json(Channels), Json("""[{"id":3,"name":"News","channels":[1]},{"id":4,"name":"Ent","channels":[2]}]"""));
        Assert.Equal("1 moved between line-ups", DispatcharrSync.Describe(before, after));
    }

    [Fact]
    public void NewLogosCount()
    {
        var before = DispatcharrSync.Lineup(Json(Channels), Json(Profiles));
        var after = DispatcharrSync.Lineup(Json(Channels.Replace("\"epg_data_id\":10}", "\"epg_data_id\":10,\"logo_id\":7}")), Json(Profiles));
        Assert.Equal("1 given another logo", DispatcharrSync.Describe(before, after));
    }

    [Fact]
    public void AddressFacingPicksTheSameNetwork()
    {
        var locals = new List<(IPAddress, IPAddress?)>
        {
            (IPAddress.Loopback, IPAddress.Parse("255.0.0.0")),
            (IPAddress.Parse("192.168.1.20"), IPAddress.Parse("255.255.255.0")),
            (IPAddress.Parse("172.18.0.5"), IPAddress.Parse("255.255.0.0")),
        };
        Assert.Equal(IPAddress.Parse("172.18.0.5"), DispatcharrSync.AddressFacing(IPAddress.Parse("172.18.0.9"), locals));
        Assert.Equal(IPAddress.Parse("192.168.1.20"), DispatcharrSync.AddressFacing(IPAddress.Parse("10.0.0.1"), locals));
        Assert.Equal(IPAddress.Parse("192.168.1.20"), DispatcharrSync.AddressFacing(null, locals));
        Assert.Null(DispatcharrSync.AddressFacing(null, [(IPAddress.Loopback, null)]));
    }

    [Fact]
    public void SecretsMustMatchExactly()
    {
        Assert.True(DispatcharrSync.SecretMatches("abc123", "abc123"));
        Assert.False(DispatcharrSync.SecretMatches("abc124", "abc123"));
        Assert.False(DispatcharrSync.SecretMatches("", ""));
        Assert.False(DispatcharrSync.SecretMatches(null, "abc"));
    }
}
