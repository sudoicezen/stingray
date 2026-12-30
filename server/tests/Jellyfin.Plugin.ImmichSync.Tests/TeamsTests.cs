using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class TeamsTests
{
    [Fact]
    public void BuiltInTeamsMatchByFullNameOrNickname()
    {
        Assert.Equal("Dallas Cowboys", Teams.Match(["Dallas Cowboys"], "NFL 17: Jacksonville Jaguars @ Dallas Cowboys | Home Stream | 8:20 PM"));
        Assert.Equal("Dallas Cowboys", Teams.Match(["Dallas Cowboys"], "NFL | 4k SNF 8:20pm Jaguars at Cowboys"));
        Assert.Null(Teams.Match(["Dallas Cowboys"], "Cowboy Bebop"));
        Assert.Equal("Toronto Maple Leafs", Teams.Match(["Toronto Maple Leafs"], "Leafs vs Canadiens", "Maple Leafs at Habs"));
        Assert.Equal("Red Sox", Teams.Nickname("Boston Red Sox"));
        Assert.Equal("Trail Blazers", Teams.Nickname("Portland Trail Blazers"));
    }

    [Fact]
    public void ATypedTeamMatchesAsTyped()
    {
        Assert.Equal("Arsenal", Teams.Match(["Arsenal"], "Premier League: Arsenal vs Chelsea"));
        Assert.Null(Teams.Match(["Arsenal"], "Arsenals of history"));
    }

    [Fact]
    public void PlayingTeamsComeFromGameNames()
    {
        var playing = Teams.Playing(["Lakers vs Grizzlies (Grizzlies In Arena)", "Jets", "NBA 05: Charlotte Hornets @ Miami Heat"]);
        Assert.Contains(playing, t => t.Name == "Los Angeles Lakers");
        Assert.Contains(playing, t => t.Name == "Miami Heat");
        // "Jets" alone isn't a game
        Assert.DoesNotContain(playing, t => t.Name == "New York Jets");
    }

    [Fact]
    public void EachGameIsRecordedOnce()
    {
        var start = new DateTime(2026, 12, 28, 1, 20, 0, DateTimeKind.Utc);
        var games = new List<TeamRecorder.Game>
        {
            new("a", "Jaguars at Cowboys | Home Stream", start),
            new("b", "Jaguars at Cowboys | Away Stream", start),
            new("c", "Cowboys at Eagles", start.AddDays(1))
        };
        Assert.Equal(["a", "c"], TeamRecorder.ToSchedule(games, new HashSet<string>()).Select(g => g.Id));
        Assert.Equal(["c"], TeamRecorder.ToSchedule(games, new HashSet<string> { "b" }).Select(g => g.Id));
    }

    [Fact]
    public void BlocksAroundAnEventArentTheGame()
    {
        Assert.Null(Teams.Match(["Detroit Lions"], "Coming up: NFL · 16 MNF Giants at Lions"));
        Assert.Null(Teams.Match(["Detroit Lions"], "Ended: Giants vs. Lions"));
        Assert.Equal("Detroit Lions", Teams.Match(["Detroit Lions"], "NFL · 16 MNF Giants at Lions"));
    }

    [Fact]
    public void ASharedNicknameNeedsAClueToTheLeague()
    {
        Assert.Equal("New York Giants", Teams.Match(["New York Giants"], "MNF Giants at Lions"));
        Assert.Null(Teams.Match(["San Francisco Giants"], "MNF Giants at Lions"));
        Assert.Equal("San Francisco Giants", Teams.Match(["San Francisco Giants"], "MLB: Giants vs Dodgers"));
        Assert.Equal("New York Giants", Teams.Match(["New York Giants"], "Giants vs Eagles"));
        Assert.DoesNotContain(Teams.Playing(["Football: Giants vs. Lions"]), t => t.Name == "San Francisco Giants");
    }

    [Fact]
    public void OneGameUnderSeveralNamesIsRecordedOnce()
    {
        var start = new DateTime(2026, 12, 29, 1, 15, 0, DateTimeKind.Utc);
        var games = new List<TeamRecorder.Game>
        {
            new("a", "NFL · 16 MNF Giants at Lions", start, "Detroit Lions"),
            new("b", "Football: Giants vs. Lions (ESP)", start.AddMinutes(5), "Detroit Lions"),
            new("c", "Lions at Bears", start.AddDays(7), "Detroit Lions")
        };
        Assert.Equal(["a", "c"], TeamRecorder.ToSchedule(games, new HashSet<string>()).Select(g => g.Id));
    }

    [Fact]
    public void TeamsHaveHomeAreas()
    {
        Assert.Equal("15222", TeamStations.HomeZip("Pittsburgh Steelers"));
        Assert.Equal("27601", TeamStations.HomeZip("Carolina Hurricanes"));
        Assert.Equal("28202", TeamStations.HomeZip("Carolina Panthers"));
        Assert.Equal("10001", TeamStations.HomeZip("New York Jets"));
        Assert.Null(TeamStations.HomeZip("Toronto Maple Leafs"));
        Assert.Null(TeamStations.HomeZip("Arsenal"));
    }

    [Fact]
    public void GamesAreFoundInAGuide()
    {
        const string xml = """
            <tv>
              <channel id="a"><display-name>WPGH-DT</display-name><display-name>FOX</display-name></channel>
              <channel id="b"><display-name>KTBC</display-name></channel>
              <channel id="c"><display-name>Some Cable Channel</display-name></channel>
              <programme start="20270103180000 +0000" channel="a"><title>NFL Football</title><sub-title>Baltimore Ravens at Pittsburgh Steelers</sub-title><desc>Week 18.</desc></programme>
              <programme start="20270103180000 +0000" channel="b"><title>NFL Football</title><sub-title>Dallas Cowboys at New York Giants</sub-title></programme>
              <programme start="20270103180000 +0000" channel="c"><title>Steelers Classic</title><sub-title>Pittsburgh Steelers</sub-title></programme>
              <programme start="20270120180000 +0000" channel="a"><title>NFL Football</title><sub-title>Pittsburgh Steelers playoff</sub-title></programme>
            </tv>
            """;
        using var stream = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));
        var games = TeamStations.ReadGames(stream, ["Pittsburgh Steelers"], new System.DateTime(2027, 1, 1, 0, 0, 0, System.DateTimeKind.Utc), new System.DateTime(2027, 1, 7, 0, 0, 0, System.DateTimeKind.Utc));
        Assert.Equal(["WPGH"], games.Select(g => g.Call));
    }

    [Fact]
    public void XmltvTimesAreRead()
    {
        Assert.Equal(new System.DateTime(2027, 1, 3, 23, 0, 0, System.DateTimeKind.Utc), TeamStations.ParseXmltvTime("20270103180000 -0500"));
        Assert.Null(TeamStations.ParseXmltvTime("garbage"));
    }

    [Fact]
    public void OnlyGamesCount()
    {
        Assert.True(TeamStations.IsGame("Pittsburgh Steelers", "Live: NFL Football | The Pittsburgh Steelers host the Carolina Panthers"));
        Assert.False(TeamStations.IsGame("Carolina Panthers", "Panthers 360 | Inside the Panthers"));
        Assert.False(TeamStations.IsGame("Dallas Cowboys", "Ride in the Whirlwind | Cowboys Wes and Vern"));
        Assert.False(TeamStations.IsGame("New Orleans Saints", "WWL Louisiana Sports Special: Saints vs. Carolina Panthers Show | Football preview"));
    }

    [Theory]
    [InlineData("Houston Rockets at Los Angeles Lakers", true)]
    [InlineData("Louisville vs. Auburn", true)]
    [InlineData("Toledo at Michigan", true)]
    [InlineData("Lakers @ Celtics", true)]
    [InlineData("Access SportsNet: Lakers", false)]
    [InlineData("Backstage: Lakers", false)]
    [InlineData("NFL Total Access", false)]
    [InlineData("Just Football", false)]
    [InlineData("", false)]
    public void MatchupLooksLikeAGame(string name, bool expected)
    {
        Assert.Equal(expected, Teams.IsMatchup(name));
    }
}
