namespace Jellyfin.Plugin.ImmichSync.Tests;

using Jellyfin.Plugin.ImmichSync.Playback;
using Xunit;

public class UserPrefTests
{
    [Fact]
    public void SettingsAreAnObjectOfSimpleValues()
    {
        Assert.NotNull(UserPrefService.Check("settings", "{\"stingray.layout\":\"bingie\",\"stingray.clock\":true}"));
        Assert.Null(UserPrefService.Check("settings", "{\"a\":{\"nested\":1}}"));
        Assert.Null(UserPrefService.Check("settings", "[1,2]"));
        Assert.Null(UserPrefService.Check("settings", "not json"));
    }

    [Fact]
    public void HiddenChannelsAreAListOfIds()
    {
        Assert.NotNull(UserPrefService.Check("hiddenChannels", "[\"9b0b418863e8ffb41e25bf64a5e8c0e7\"]"));
        Assert.Null(UserPrefService.Check("hiddenChannels", "[\"nope\"]"));
        Assert.Null(UserPrefService.Check("hiddenChannels", "{}"));
    }

    [Fact]
    public void OnlyKnownPartsAndNotTooBig()
    {
        Assert.Null(UserPrefService.Check("anything", "{}"));
        Assert.Null(UserPrefService.Check("settings", "{\"a\":\"" + new string('x', 40000) + "\"}"));
    }

    [Fact]
    public void WishlistHoldsSeerrTitlesOnly()
    {
        Assert.NotNull(UserPrefService.Check("wishlist", "[{\"TmdbId\":603,\"Type\":\"movie\",\"Title\":\"The Matrix\",\"Year\":\"1999\",\"Poster\":\"https://image.tmdb.org/t/p/w342/x.jpg\"}]"));
        Assert.NotNull(UserPrefService.Check("wishlist", "[]"));
        var lower = UserPrefService.Check("wishlist", "[{\"tmdbid\":603,\"type\":\"movie\",\"title\":\"The Matrix\"}]");
        Assert.Equal(603, lower![0]!["TmdbId"]!.GetValue<int>());
        Assert.Null(UserPrefService.Check("wishlist", "[{\"TmdbId\":0,\"Type\":\"movie\"}]"));
        Assert.Null(UserPrefService.Check("wishlist", "[{\"TmdbId\":5,\"Type\":\"book\"}]"));
        Assert.Null(UserPrefService.Check("wishlist", "[{\"TmdbId\":5,\"Type\":\"tv\",\"Poster\":\"http://elsewhere.example/p.jpg\"}]"));
        Assert.Null(UserPrefService.Check("wishlist", "[{\"TmdbId\":5,\"Type\":\"tv\",\"Extra\":\"x\"}]"));
    }
}
