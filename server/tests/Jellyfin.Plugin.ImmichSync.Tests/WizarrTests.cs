using System;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.ImmichSync.Wizarr;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class WizarrTests
{
    [Theory]
    [InlineData("wizarr", "http://wizarr:5690")]
    [InlineData("wizarr:8080", "http://wizarr:8080")]
    [InlineData("https://invite.example.com/", "https://invite.example.com")]
    [InlineData("http://10.0.0.5:5690/api", "http://10.0.0.5:5690")]
    [InlineData("  ", "")]
    public void AddressesAreTidied(string typed, string expected) => Assert.Equal(expected, WizarrClient.Normalize(typed));

    [Fact]
    public void UsersAreReadWithTheirExpiry()
    {
        var user = WizarrClient.Parse(JsonNode.Parse("""{"id":3,"username":"Dad","server":"Thor","server_type":"jellyfin","expires":"2027-01-02T00:00:00"}""")!.AsObject());
        Assert.NotNull(user);
        Assert.Equal(new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc), user!.Expires);
        Assert.Null(WizarrClient.Parse(JsonNode.Parse("""{"id":4,"expires":null}""")!.AsObject()));
    }

    [Fact]
    public void ExpiryIsMatchedByJellyfinNameOnJellyfinServersOnly()
    {
        var soon = new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var users = new[]
        {
            new WizarrUser("dad", "Plex box", "plex", soon.AddDays(-1)),
            new WizarrUser("Dad", "Thor", "jellyfin", soon),
            new WizarrUser("Mum", "Thor", "jellyfin", null)
        };
        Assert.Equal(soon, WizarrClient.ExpiryFor(users, "DAD"));
        Assert.Null(WizarrClient.ExpiryFor(users, "Mum"));
        Assert.Null(WizarrClient.ExpiryFor(users, "Someone"));
    }

    [Fact]
    public void PeopleAreWarnedOnlyInTheLastDays()
    {
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.Null(WizarrClient.ExpiryText(now.AddDays(5), now, 3, "Thor"));
        Assert.Contains("in 3 days", WizarrClient.ExpiryText(now.AddDays(2.5), now, 3, "Thor"));
        Assert.Contains("within a day", WizarrClient.ExpiryText(now.AddHours(5), now, 3, "Thor"));
        Assert.Null(WizarrClient.ExpiryText(now.AddHours(-1), now, 3, "Thor"));
    }
}
