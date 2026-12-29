using Jellyfin.Plugin.ImmichSync.Live;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class WatcherAlertsTests
{
    [Fact]
    public void Clean_joins_lines_and_shortens()
    {
        Assert.Equal("Source sd stale · 40 h without a refresh", WatcherAlerts.Clean("Source sd stale\r\n\n  40 h without a refresh  "));
        var long1 = new string('x', 500);
        Assert.Equal(400, WatcherAlerts.Clean(long1).Length);
        Assert.Equal(string.Empty, WatcherAlerts.Clean(null));
    }
}
