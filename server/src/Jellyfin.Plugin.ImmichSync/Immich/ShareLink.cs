using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.ImmichSync.Immich;

/// <summary>A problem with one share link. The message is shown to the administrator and never contains the link.</summary>
public class ShareLinkException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>An Immich share link: https://host/share/KEY or, with a custom name, https://host/s/SLUG.</summary>
public sealed partial record ShareLink(string Server, string Parameter, string Value)
{
    /// <summary>Gets a short id for folders and video links. It does not reveal the key or depend on the host.</summary>
    public string Id { get; } =
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{Parameter}:{Value}")))[..12];

    public string Query => $"{Parameter}={Uri.EscapeDataString(Value)}";

    public static ShareLink Parse(string text)
    {
        var match = Pattern().Match(text.Trim());
        if (match.Success)
        {
            return new ShareLink(
                match.Groups["server"].Value,
                match.Groups["kind"].Value is "s" or "S" ? "slug" : "key",
                Uri.UnescapeDataString(match.Groups["value"].Value));
        }

        throw new ShareLinkException(text.Contains("/albums/", StringComparison.OrdinalIgnoreCase)
            ? "This is the album's private address, which only works when signed in. In Immich, open the album, choose Share, create a link and paste that instead."
            : "This is not an Immich share link. It should look like https://your-immich/share/... or https://your-immich/s/...");
    }

    public static IEnumerable<ShareLink> ParseValid(IEnumerable<string> links)
    {
        foreach (var text in links)
        {
            ShareLink link;
            try
            {
                link = Parse(text);
            }
            catch (ShareLinkException)
            {
                continue;
            }

            yield return link;
        }
    }

    [GeneratedRegex("^(?<server>https?://[^/?#]+)/(?<kind>share|s)/(?<value>[^/?#]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
