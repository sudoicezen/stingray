namespace Jellyfin.Plugin.ImmichSync.Tests;

using System.IO;
using Jellyfin.Plugin.ImmichSync.Remote;
using Xunit;

public class QrCodeTests
{
    [Theory]
    [InlineData("http://192.168.1.10:8096/Stingray/Remote/Page?c=482913", 33)]
    [InlineData("HELLO", 21)]
    [InlineData("https://jellyfin.example.com/Stingray/Remote/Page?c=123456&t=0123456789abcdef0123456789abcdef0123456789", 41)]
    public void SizeFollowsLength(string text, int size)
    {
        var modules = QrCode.Encode(text);
        Assert.Equal(size, modules.GetLength(0));

        // For comparing with qrencode by hand: every mask, and the chosen one
        var dir = Path.Combine(Path.GetTempPath(), "qr");
        Directory.CreateDirectory(dir);
        var name = size.ToString(System.Globalization.CultureInfo.InvariantCulture);
        File.WriteAllLines(Path.Combine(dir, $"{name}-auto.txt"), QrCode.Rows(modules));
        for (var m = 0; m < 8; m++)
        {
            File.WriteAllLines(Path.Combine(dir, $"{name}-m{m}.txt"), QrCode.Rows(QrCode.Encode(text, m)));
        }
    }
}
