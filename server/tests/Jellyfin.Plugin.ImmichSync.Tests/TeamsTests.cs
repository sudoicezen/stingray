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
}
