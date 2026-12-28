using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Jellyfin.Plugin.ImmichSync.Api;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class GetStingrayTests
{
    private static byte[] AppZip()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(archive.CreateEntry("manifest").Open());
            writer.Write("title=Stingray");
        }

        return stream.ToArray();
    }

    [Fact]
    public void TheDownloadNamesTheServerAndKeepsTheApp()
    {
        var zip = GetStingrayController.WithServer(AppZip(), "https://tv.example.com", "Home \"Media\"");
        using var archive = new ZipArchive(new MemoryStream(zip));
        Assert.NotNull(archive.GetEntry("manifest"));
        using var reader = new StreamReader(archive.GetEntry("stingray-server.json")!.Open());
        var json = JsonDocument.Parse(reader.ReadToEnd()).RootElement;
        Assert.Equal("https://tv.example.com", json.GetProperty("url").GetString());
        Assert.Equal("Home \"Media\"", json.GetProperty("name").GetString());
    }

    [Fact]
    public void AddingTwiceKeepsOneServerFile()
    {
        var zip = GetStingrayController.WithServer(GetStingrayController.WithServer(AppZip(), "https://a.example", "A"), "https://b.example", "B");
        using var archive = new ZipArchive(new MemoryStream(zip));
        Assert.Single(archive.Entries, e => e.FullName == "stingray-server.json");
    }

    [Fact]
    public void ThePageEscapesWhatItShows()
    {
        var html = GetPage.Html("<b>Mine</b>", "https://tv.example.com", "0.20.23", "https://github.com/x/y", "https://raw.example/x", "/Stingray/Get/stingray.zip");
        Assert.Contains("&lt;b&gt;Mine&lt;/b&gt;", html);
        Assert.Contains("--from https://tv.example.com", html);
        Assert.Contains("href=\"/Stingray/Get/stingray.zip\"", html);
        Assert.DoesNotContain("<b>Mine</b>", html);
    }

    [Fact]
    public void WithoutAnAppThePageSaysSo()
    {
        var html = GetPage.Html("Mine", "https://tv.example.com", null, "https://github.com/x/y", "https://raw.example/x", "/d");
        Assert.Contains("no copy of Stingray", html);
        Assert.DoesNotContain("href=\"/d\"", html);
    }

    [Fact]
    public void QuickConnectIsExplainedWhenItsOn()
    {
        Assert.Contains("Quick Connect", GetPage.Html("Mine", "https://tv.example.com", "0.20.29", "https://github.com/x/y", "https://raw.example/x", "/d", quickConnect: true));
        Assert.DoesNotContain("Quick Connect", GetPage.Html("Mine", "https://tv.example.com", "0.20.29", "https://github.com/x/y", "https://raw.example/x", "/d", quickConnect: false));
    }
}
