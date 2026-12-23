using System.Security.Cryptography;
using System.Text;

namespace Jellyfin.Plugin.ImmichSync.Sync;

/// <summary>
/// Signed video links. The signature is in the path because the Roku app drops the query string
/// of loopback URLs.
/// </summary>
public static class StreamLinks
{
    public static string Sign(string secret, string linkId, Guid assetId) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{linkId}/{assetId:N}")))[..32];

    public static bool IsValid(string secret, string linkId, Guid assetId, string signature) =>
        !string.IsNullOrEmpty(secret)
        && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(Sign(secret, linkId, assetId)),
            Encoding.UTF8.GetBytes(signature));

    public static string Create(string serverUrl, string secret, string linkId, Guid assetId) =>
        $"{serverUrl.TrimEnd('/')}/ImmichSync/Videos/{linkId}/{assetId:D}/{Sign(secret, linkId, assetId)}/video.mp4";
}
