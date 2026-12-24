namespace Jellyfin.Plugin.ImmichSync.Tests;

using System;
using Jellyfin.Plugin.ImmichSync.Rokus;
using Jellyfin.Plugin.ImmichSync.Updates;
using Xunit;

public class UpdateTests
{
    [Fact]
    public void VersionsFromTagsNotesAndManifests()
    {
        Assert.Equal(new Version(0, 16, 0), ReleaseInfo.FromTag("v0.16.0"));
        Assert.Equal(new Version(0, 18, 1), ReleaseInfo.ServerFromNotes("## 0.16.0 / Stingray Server 0.18.1\n\n- things"));
        Assert.Null(ReleaseInfo.ServerFromNotes("## 0.15.0\n\n- app only"));
        Assert.Equal(new Version(0, 16, 0), ReleaseInfo.FromManifest("title=Stingray\nmajor_version=0\nminor_version=16\nbuild_version=0\n"));
        Assert.Equal(new Version(0, 18, 1), ReleaseInfo.Parse("0.18.1.0"));
        Assert.Null(ReleaseInfo.FromManifest("title=x"));
    }

    [Fact]
    public void NewerIsNewer()
    {
        Assert.True(ReleaseInfo.IsNewer(new Version(0, 15, 0), new Version(0, 16, 0)));
        Assert.False(ReleaseInfo.IsNewer(new Version(0, 16, 0), new Version(0, 16, 0)));
        Assert.False(ReleaseInfo.IsNewer(null, new Version(0, 16, 0)));
        Assert.True(ReleaseInfo.IsNewer(ReleaseInfo.Parse("0.14.1"), ReleaseInfo.FromTag("v0.16.0")));
    }

    [Theory]
    [InlineData(200, "<font color=\"red\">Install Success.</font>", true, "Installed.")]
    [InlineData(200, "Identical to previous version -- not replacing.", true, "Already up to date.")]
    [InlineData(401, "", false, "Wrong developer password.")]
    [InlineData(200, "Install Failure: Compilation Failed.", false, "The Roku refused the app.")]
    [InlineData(200, "Roku Development Kit Failure: Form Error: mysubmit Field Not Found", false, "The Roku refused the app.")]
    [InlineData(200, "<html>something else</html>", false, "Sent.")]
    public void InstallPageIsRead(int status, string page, bool ok, string message)
    {
        Assert.Equal((ok, message), RokuInstaller.Read(status, page));
    }
}

public class AutoInstallTests
{
    [Theory]
    [InlineData(3, 3, true)]
    [InlineData(5, 3, true)]
    [InlineData(6, 3, false)]
    [InlineData(2, 3, false)]
    [InlineData(23, 23, true)]
    [InlineData(1, 23, true)]
    [InlineData(2, 23, false)]
    public void TheWindowLastsThreeHours(int hour, int start, bool inside)
    {
        Assert.Equal(inside, Jellyfin.Plugin.ImmichSync.Updates.AutoInstallService.InWindow(new System.DateTime(2026, 12, 24, hour, 30, 0), start));
    }

    [Theory]
    [InlineData("play", false)]
    [InlineData("pause", false)]
    [InlineData("buffer", false)]
    [InlineData("close", true)]
    [InlineData("stop", true)]
    [InlineData(null, true)]
    public void OnlyIdleTvsAreUpdated(string? state, bool idle)
    {
        Assert.Equal(idle, Jellyfin.Plugin.ImmichSync.Updates.AutoInstallService.IsIdle(state));
    }
}

public class DigestTests
{
    [Fact]
    public void AnswersTheRfcExample()
    {
        // RFC 2617 section 3.5: Mufasa / Circle Of Life
        var header = Jellyfin.Plugin.ImmichSync.Rokus.RokuInstaller.DigestAnswer(
            "realm=\"testrealm@host.com\", qop=\"auth,auth-int\", nonce=\"dcd98b7102dd2f0e8b11d0f600bfb0c093\", opaque=\"5ccc069c403ebaf9f0171e9517f40e41\"",
            "Mufasa", "Circle Of Life", "GET", "/dir/index.html", "0a4f113b");
        Assert.Contains("response=\"6629fae49393a05397450978507c4ef1\"", header, StringComparison.Ordinal);
        Assert.Contains("qop=auth, nc=00000001, cnonce=\"0a4f113b\"", header, StringComparison.Ordinal);
        Assert.Contains("opaque=\"5ccc069c403ebaf9f0171e9517f40e41\"", header, StringComparison.Ordinal);
    }
}

public class ScanTests
{
    [Theory]
    [InlineData("192.168.30.0/24", 254, "192.168.30.1", "192.168.30.254")]
    [InlineData("192.168.30.77/24", 254, "192.168.30.1", "192.168.30.254")]
    [InlineData("192.168.30.10-20", 11, "192.168.30.10", "192.168.30.20")]
    [InlineData("192.168.30.250-192.168.31.5", 12, "192.168.30.250", "192.168.31.5")]
    [InlineData("192.168.30.100", 1, "192.168.30.100", "192.168.30.100")]
    [InlineData("10.0.0.0/22", 1022, "10.0.0.1", "10.0.3.254")]
    public void RangesExpand(string range, int count, string first, string last)
    {
        var list = Jellyfin.Plugin.ImmichSync.Rokus.RokuScanner.Expand(range);
        Assert.NotNull(list);
        Assert.Equal(count, list!.Count);
        Assert.Equal(first, list[0]);
        Assert.Equal(last, list[^1]);
    }

    [Theory]
    [InlineData("10.0.0.0/16")]
    [InlineData("192.168.30.20-10")]
    [InlineData("nonsense")]
    [InlineData("")]
    [InlineData("fe80::1/120")]
    public void BadOrHugeRangesAreRefused(string range)
    {
        Assert.Null(Jellyfin.Plugin.ImmichSync.Rokus.RokuScanner.Expand(range));
    }

    [Fact]
    public void SuggestsTheKnownNetworks()
    {
        Assert.Equal(new[] { "192.168.30.0/24" }, Jellyfin.Plugin.ImmichSync.Rokus.RokuScanner.Suggest(new[] { "192.168.30.100", "192.168.30.104" }));
    }
}

public class WholeNetworkTests
{
    [Fact]
    public void KnownNetworksComeFirstThenTheLan()
    {
        var ranges = Jellyfin.Plugin.ImmichSync.Rokus.RokuScanner.WholeNetwork(new[] { "192.168.30.100" }, new[] { "192.168.0.0/16", "10.0.0.0/8", "fe80::/10" });
        Assert.Equal(new[] { "192.168.30.0/24", "192.168.0.0/16" }, ranges);
        Assert.Equal(65534, Jellyfin.Plugin.ImmichSync.Rokus.RokuScanner.Expand("192.168.0.0/16", 65536, 16)!.Count);
    }
}
