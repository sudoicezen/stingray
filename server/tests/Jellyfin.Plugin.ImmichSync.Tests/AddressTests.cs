namespace Jellyfin.Plugin.ImmichSync.Tests;

using Xunit;

public class AddressTests
{
    [Theory]
    [InlineData("immich-server", "http://immich-server:2283")]
    [InlineData(" immich-server/ ", "http://immich-server:2283")]
    [InlineData("immich-server/api", "http://immich-server:2283")]
    [InlineData("192.168.1.10:9000", "http://192.168.1.10:9000")]
    [InlineData("http://immich-server:2283/api", "http://immich-server:2283")]
    [InlineData("https://photos.example.com", "https://photos.example.com")]
    [InlineData("host/sub", "http://host:2283/sub")]
    [InlineData("", "")]
    public void BareNamesGetHttpAndThePort(string given, string expected) =>
        Assert.Equal(expected, Address.Normalize(given, 2283, "/api"));
}
