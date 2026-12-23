using Jellyfin.Plugin.ImmichSync.Immich;
using Jellyfin.Plugin.ImmichSync.Sync;
using Xunit;

namespace Jellyfin.Plugin.ImmichSync.Tests;

public class NamingTests
{
    private static readonly DateTimeOffset Taken = new(2024, 5, 6, 7, 8, 9, TimeSpan.Zero);

    [Fact]
    public void BaseName_DiffersForTimeOrderedIdsTakenInTheSameSecond()
    {
        var a = FileNames.BaseName(Guid.Parse("01890a5d-ac96-774b-bcce-b302099a8057"), Taken);
        var b = FileNames.BaseName(Guid.Parse("01890a5d-ac96-774b-bcce-b302099a8058"), Taken);
        Assert.Equal("2024-05-06 07.08.09 b302099a8057", a);
        Assert.NotEqual(a, b);
    }

    [Theory]
    [InlineData("2024-05-06 07.08.09 b302099a8057.jpg", true)]
    [InlineData("2024-05-06 07.08.09 b302099a8057-poster.webp", true)]
    [InlineData("2024-05-06 07.08.09 b302099a8057.nfo", false)]
    [InlineData("holiday.jpg", false)]
    public void OnlyOwnFilesAreRecognised(string name, bool owned) =>
        Assert.Equal(owned, FileNames.OwnedBaseName(name) is not null);

    [Theory]
    [InlineData("Trip: A/B", "Trip_ A_B")]
    [InlineData("..", "Album")]
    [InlineData("../../etc", "_.._etc")]
    public void AlbumFolder_CannotEscapeTheRoot(string name, string expected) =>
        Assert.Equal(expected, FileNames.AlbumFolder(name));

    [Theory]
    [InlineData("http://immich:2283/", "http://immich:2283")]
    [InlineData("http://immich:2283/api/", "http://immich:2283")]
    public void ImmichUrl_IsNormalised(string url, string expected) =>
        Assert.Equal(expected, ImmichClient.NormalizeUrl(url));

    [Fact]
    public void Link_HasNoQueryAndOnlyFitsItsAsset()
    {
        var id = Guid.NewGuid();
        Assert.DoesNotContain('?', StreamLinks.Create("http://127.0.0.1:8096", "secret", "link", id));
        var signature = StreamLinks.Sign("secret", "link", id);
        Assert.True(StreamLinks.IsValid("secret", "link", id, signature));
        Assert.False(StreamLinks.IsValid("secret", "other", id, signature));
        Assert.False(StreamLinks.IsValid("secret", "link", Guid.NewGuid(), signature));
        Assert.False(StreamLinks.IsValid(string.Empty, "link", id, StreamLinks.Sign(string.Empty, "link", id)));
    }

    [Theory]
    [InlineData(" https://photos.example.com/share/AbC-_9 ", "https://photos.example.com", "key=AbC-_9")]
    [InlineData("http://10.0.0.2:2283/share/AbC/photos/123?x=1", "http://10.0.0.2:2283", "key=AbC")]
    [InlineData("https://photos.example.com/s/our%20trip", "https://photos.example.com", "slug=our%20trip")]
    public void ShareLink_IsParsed(string text, string server, string query)
    {
        var link = ShareLink.Parse(text);
        Assert.Equal((server, query), (link.Server, link.Query));
    }

    [Fact]
    public void AlbumAddressIsRejectedWithAdvice() =>
        Assert.Contains("create a link", Assert.Throws<ShareLinkException>(() =>
            ShareLink.Parse("https://photos.example.com/albums/01890a5d-ac96-774b-bcce-b302099a8057")).Message, StringComparison.Ordinal);

    [Fact]
    public void Revision_ChangesWithThePictureEvenWhenMetadataIsHidden()
    {
        Assert.Equal(Taken.UtcDateTime, FileNames.Revision(Taken, "a"));
        Assert.Equal(FileNames.Revision(null, "a"), FileNames.Revision(null, "a"));
        Assert.NotEqual(FileNames.Revision(null, "a"), FileNames.Revision(null, "b"));
    }

    [Fact]
    public void FoldersBelongToTheirLink()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var first = AlbumSyncService.PickFolder(root, "Trip", "aaa");
            AlbumSyncService.ClaimFolder(first, "aaa");
            var second = AlbumSyncService.PickFolder(root, "Trip", "bbb");
            Assert.NotEqual(first, second);
            Assert.Equal(first, AlbumSyncService.PickFolder(root, "Trip", "aaa"));
            AlbumSyncService.ClaimFolder(second, "bbb");

            File.WriteAllText(Path.Combine(second, "mine.txt"), "keep");
            var unmarked = Directory.CreateDirectory(Path.Combine(root, "Other")).FullName;
            AlbumSyncService.DeleteFolders(root, (_, _) => true);
            Assert.False(Directory.Exists(first));
            Assert.True(File.Exists(Path.Combine(second, "mine.txt")));
            Assert.True(Directory.Exists(unmarked));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
