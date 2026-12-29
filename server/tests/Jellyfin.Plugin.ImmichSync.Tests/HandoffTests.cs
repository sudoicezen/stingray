using Jellyfin.Plugin.ImmichSync.Api;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class HandoffTests
{
    [Theory]
    [InlineData("Stingray", true)]
    [InlineData("Stingray Android TV", true)]
    [InlineData("Stingray Android TV (debug)", true)]
    [InlineData("Stingray Web", false)]
    [InlineData("Jellyfin Web", false)]
    [InlineData(null, false)]
    public void OnlyStingrayTvAppsCollectHandOffs(string? client, bool expected) =>
        Assert.Equal(expected, HandoffController.IsStingrayTv(client));
}
