namespace Jellyfin.Plugin.ImmichSync.Tests;

using Jellyfin.Plugin.ImmichSync.Remote;
using Xunit;

public class PhoneAddressTests
{
    [Theory]
    [InlineData(null, "http://10.0.0.5:8096", "http://10.0.0.5:8096")]
    [InlineData("", "http://10.0.0.5:8096/", "http://10.0.0.5:8096")]
    [InlineData("  ", "http://10.0.0.5:8096", "http://10.0.0.5:8096")]
    [InlineData("https://jf.example.com/", "http://10.0.0.5:8096", "https://jf.example.com")]
    [InlineData("jf.example.com", "http://10.0.0.5:8096", "https://jf.example.com")]
    [InlineData("http://jf.lan:8096", "http://10.0.0.5:8096", "http://jf.lan:8096")]
    [InlineData("https://example.com/jellyfin/", null, "https://example.com/jellyfin")]
    public void PhoneBase(string? configured, string? tv, string expected)
    {
        Assert.Equal(expected, RemoteService.PhoneBase(configured, tv));
    }
}
