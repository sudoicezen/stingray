using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.ImmichSync.Sync;

public static partial class FileNames
{
    /// <summary>
    /// Names sort by date taken. The id suffix keeps them unique and stops Jellyfin hiding a photo
    /// whose name starts with a video's name. It uses the END of the UUID because the start of a
    /// time-ordered UUID is shared by assets created together.
    /// </summary>
    public static string BaseName(Guid assetId, DateTimeOffset localDateTime) =>
        string.Create(CultureInfo.InvariantCulture, $"{localDateTime:yyyy-MM-dd HH.mm.ss} {assetId.ToString("N")[20..]}");

    public static string AlbumFolder(string albumName)
    {
        var chars = albumName.Select(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal) ? '_' : c);
        var name = string.Concat(chars).Trim('.', ' ');
        if (name.Length > 80)
        {
            name = name[..80].Trim('.', ' ');
        }

        return name.Length == 0 ? "Album" : name;
    }

    /// <summary>Returns the base name of a file this plugin wrote, or null for anything else.</summary>
    public static string? OwnedBaseName(string fileName)
    {
        var match = OwnedFile().Match(fileName);
        return match.Success ? match.Groups["base"].Value : null;
    }

    /// <summary>
    /// The file time that records which version of a preview was copied. Links that hide metadata give
    /// no update time, so the thumbnail hash, which changes when the picture does, stands in for it.
    /// </summary>
    public static DateTime Revision(DateTimeOffset? updatedAt, string? thumbhash) =>
        updatedAt is { } time
            ? DateTimeOffset.FromUnixTimeSeconds(time.ToUnixTimeSeconds()).UtcDateTime
            : DateTime.UnixEpoch.AddSeconds(BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes(thumbhash ?? string.Empty))) >> 2);

    public static string? ImageExtension(string? mediaType) => mediaType?.ToLowerInvariant() switch
    {
        "image/jpeg" => ".jpg",
        "image/webp" => ".webp",
        "image/png" => ".png",
        _ => null
    };

    [GeneratedRegex(@"^(?<base>\d{4}-\d{2}-\d{2} \d{2}\.\d{2}\.\d{2} [0-9a-f]{12})(-poster)?\.(jpg|webp|png|strm|part)$", RegexOptions.CultureInvariant)]
    private static partial Regex OwnedFile();
}
