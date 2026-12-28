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
    public void TheCommandsOpenOnThisServer()
    {
        Assert.Equal("curl -fsSL https://raw.example/x/tools/install.sh | bash -s -- --from https://tv.example.com", GetPage.ShCommand("https://raw.example/x", "https://tv.example.com"));
        Assert.Contains("-From https://tv.example.com", GetPage.PsCommand("https://raw.example/x", "https://tv.example.com"));
    }
}
