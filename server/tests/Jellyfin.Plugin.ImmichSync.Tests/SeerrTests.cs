using System.Text.Json.Nodes;
using Jellyfin.Plugin.ImmichSync.Seerr;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class SeerrTests
{
    [Theory]
    [InlineData("jellyseerr", "http://jellyseerr:5055")]
    [InlineData("http://192.168.1.10:5055/", "http://192.168.1.10:5055")]
    [InlineData("192.168.1.10:5055", "http://192.168.1.10:5055")]
    [InlineData("https://requests.example.com", "https://requests.example.com")]
    [InlineData("http://seerr:5055/api/v1", "http://seerr:5055")]
    [InlineData("", "")]
    public void CompletesTheAddress(string given, string expected) => Assert.Equal(expected, SeerrClient.Normalize(given));

    [Fact]
    public void EscapesEveryReservedCharacter() =>
        Assert.Equal("Ocean%27s%20Eleven%20%28and%29%21%2A%26", SeerrClient.EscapeQuery("Ocean's Eleven (and)!*&"));

    [Fact]
    public void FindsUsersByJellyfinIdWithOrWithoutDashes()
    {
        var users = SeerrClient.ParseUsers(JsonNode.Parse("""
            [{"id":1,"displayName":"Admin","jellyfinUserId":"0123456789abcdef0123456789ABCDEF","permissions":2},
             {"id":7,"displayName":"Kid","jellyfinUserId":"aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee","permissions":262144},
             {"id":9,"displayName":"Local only","permissions":32}]
            """)!.AsArray());
        Assert.Equal(2, users.Count);
        Assert.True(users["0123456789abcdef0123456789abcdef"].CanManage);
        var kid = users["aaaaaaaabbbbccccddddeeeeeeeeeeee"];
        Assert.Equal(7, kid.Id);
        Assert.True(kid.CanRequestMovies);
        Assert.False(kid.CanRequestShows);
        Assert.False(kid.CanManage);
    }

    [Fact]
    public void ShapesResultsAndSkipsPeople()
    {
        var titles = SeerrShapes.Titles(JsonNode.Parse("""
            {"results":[
              {"id":603,"mediaType":"movie","title":"The Matrix","releaseDate":"1999-03-30","posterPath":"/p.jpg","voteAverage":8.24,
               "mediaInfo":{"status":5,"jellyfinMediaId":"abc"}},
              {"id":1399,"mediaType":"tv","name":"Show","firstAirDate":"2011-04-17","mediaInfo":{"status":2}},
              {"id":1,"mediaType":"person","name":"Someone"}]}
            """));
        Assert.Equal(2, titles.Count);
        Assert.Equal("The Matrix", titles[0].Title);
        Assert.Equal("1999", titles[0].Year);
        Assert.Equal("https://image.tmdb.org/t/p/w342/p.jpg", titles[0].Poster);
        Assert.Equal("Available", titles[0].Status);
        Assert.Equal("abc", titles[0].JellyfinId);
        Assert.Equal(8.2, titles[0].Rating);
        Assert.Equal("Requested", titles[1].Status);
        Assert.Null(titles[1].JellyfinId);
    }

    [Fact]
    public void ShapesARequestWithItsTitleAndSeasons()
    {
        var request = SeerrShapes.Request(
            JsonNode.Parse("""
                {"id":42,"status":1,"type":"tv","createdAt":"2026-12-23T10:00:00.000Z","requestedBy":{"displayName":"Kid"},
                 "seasons":[{"seasonNumber":2},{"seasonNumber":1}],"media":{"tmdbId":1399,"mediaType":"tv","status":2}}
                """)!,
            JsonNode.Parse("""{"id":1399,"name":"Show","firstAirDate":"2011-04-17"}"""));
        Assert.Equal(42, request.Id);
        Assert.Equal("Pending approval", request.Status);
        Assert.Equal("Show", request.Title);
        Assert.Equal("1, 2", request.Seasons);
        Assert.Equal("Kid", request.Who);
        Assert.Equal("Requested", request.Availability);
    }
}
