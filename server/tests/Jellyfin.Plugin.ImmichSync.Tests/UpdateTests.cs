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
    public void InstallPageIsRead(int status, string page, bool ok, string message)
    {
        Assert.Equal((ok, message), RokuInstaller.Read(status, page));
    }
}
