using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Jellyfin.Plugin.ImmichSync.Multiview;
using Jellyfin.Plugin.ImmichSync.Security;
using Jellyfin.Plugin.ImmichSync.Stations;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class StationTunerTests
{
    private static readonly StationChannel Laughs = new() { Id = "abc", Name = "Thor Laughs", Number = 702 };

    [Fact]
    public void PlaylistListsEachStationWithNumberGroupAndStream()
    {
        var m3u = StationTuner.Playlist([Laughs], "http://localhost:8096/Stingray/Stations/Tuner/KEY", "Stations");
        Assert.StartsWith("#EXTM3U", m3u);
        Assert.Contains("tvg-id=\"stingray-station-abc\"", m3u);
        Assert.Contains("tvg-chno=\"702\"", m3u);
        Assert.Contains("group-title=\"Stations\",Thor Laughs", m3u);
        Assert.Contains("http://localhost:8096/Stingray/Stations/Tuner/KEY/abc/stream.ts", m3u);
    }

    [Fact]
    public void GuideCarriesProgrammesWithEpisodeAndFilmDetails()
    {
        var start = new DateTime(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc);
        var film = Guid.NewGuid();
        var episode = Guid.NewGuid();
        var slots = new List<StationSlot>
        {
            new(film, start, start.AddMinutes(100), "Die Hard", "1988", null),
            new(episode, start.AddMinutes(100), start.AddMinutes(122), "Friends", "S2 E5 · The One", null)
        };
        var xml = StationTuner.Guide([Laughs], _ => slots, id => id == film
            ? new StationProgrammeInfo("A cop.", ["Action"], "R", 1988, true, null, null, null, "http://x/film.jpg")
            : new StationProgrammeInfo("Six friends.", ["Comedy"], "TV-PG", 1995, false, 2, 5, "The One", null));
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", xml);
        var doc = XDocument.Parse(xml);
        Assert.Equal("stingray-station-abc", doc.Root!.Element("channel")!.Attribute("id")!.Value);
        var programmes = doc.Root.Elements("programme").ToList();
        Assert.Equal(2, programmes.Count);
        Assert.Equal("20270101200000 +0000", programmes[0].Attribute("start")!.Value);
        Assert.Contains(programmes[0].Elements("category"), c => c.Value == "Movie");
        Assert.Equal("http://x/film.jpg", programmes[0].Element("icon")!.Attribute("src")!.Value);
        Assert.Equal("R", programmes[0].Element("rating")!.Element("value")!.Value);
        Assert.Equal("The One", programmes[1].Element("sub-title")!.Value);
        Assert.Equal("1.4.", programmes[1].Elements("episode-num").First(e => e.Attribute("system")!.Value == "xmltv_ns").Value);
        Assert.Contains(programmes[1].Elements("category"), c => c.Value == "Series");
    }

    [Theory]
    [InlineData(4, "", true)]
    [InlineData(4, "PG-13", false)]
    [InlineData(3, "PG-13", true)]
    [InlineData(2, "PG", true)]
    public void RatingCutOffForTheGuide(int level, string cutoff, bool allowed) => Assert.Equal(allowed, StationTuner.AllowedOnGuide(level, cutoff));

    [Fact]
    public void StreamArgumentsStartPartwayAndKeepTimestampsClimbing()
    {
        var args = StationStream.Arguments("/media/film.mkv", 754.5, 3600, 120.25, EncoderChoice.Cpu).ToList();
        Assert.Equal("754.5", args[args.IndexOf("-ss") + 1]);
        Assert.True(args.IndexOf("-ss") < args.IndexOf("-i"));
        Assert.Equal("3600", args[args.IndexOf("-t") + 1]);
        Assert.Equal("120.25", args[args.IndexOf("-output_ts_offset") + 1]);
        Assert.Contains("-re", args);
        Assert.Equal("mpegts", args[args.IndexOf("-f") + 1]);
        Assert.Contains(args, a => a.StartsWith("scale=1920:1080", StringComparison.Ordinal));
    }

    [Fact]
    public void GateTakesStationsOutOfSearchesAndRecommendations()
    {
        Assert.True(StationGate.FiltersAnswer("GET", "/Items", ["searchTerm", "limit"]));
        Assert.True(StationGate.FiltersAnswer("GET", "/Search/Hints", ["SearchTerm"]));
        Assert.True(StationGate.FiltersAnswer("GET", "/LiveTv/Programs/Recommended", ["userId"]));
        Assert.False(StationGate.FiltersAnswer("GET", "/LiveTv/Programs", ["channelIds"]));  // the guide itself
        Assert.False(StationGate.FiltersAnswer("POST", "/Items", ["searchTerm"]));

        var station = Guid.NewGuid();
        var other = Guid.NewGuid();
        var json = $"{{\"Items\":[{{\"Id\":\"{Guid.NewGuid():N}\",\"ChannelId\":\"{station:D}\"}},{{\"Id\":\"{station:N}\"}},{{\"Id\":\"{Guid.NewGuid():N}\",\"ChannelId\":\"{other:N}\"}}],\"TotalRecordCount\":3}}";
        var result = System.Text.Json.Nodes.JsonNode.Parse(StationGate.Without(json, new HashSet<string> { station.ToString("N") })!)!;
        Assert.Single(result["Items"]!.AsArray());
        Assert.Equal(1, (int)result["TotalRecordCount"]!);
        Assert.Null(StationGate.Without(json, new HashSet<string> { Guid.NewGuid().ToString("N") }));
    }

    [Fact]
    public void GateSpotsRecordingRequestsAndTheirChannel()
    {
        Assert.True(StationGate.IsRecording("POST", "/LiveTv/Timers"));
        Assert.True(StationGate.IsRecording("POST", "/LiveTv/SeriesTimers"));
        Assert.False(StationGate.IsRecording("GET", "/LiveTv/Timers"));
        var id = Guid.NewGuid();
        Assert.Equal(id.ToString("N"), StationGate.ChannelOf($"{{\"ChannelId\":\"{id:D}\",\"ProgramId\":\"x\"}}"));
        Assert.Null(StationGate.ChannelOf("not json"));
    }
}
