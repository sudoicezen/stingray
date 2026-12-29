using MediaBrowser.Common.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.ImmichSync.Multiview;

/// <summary>
/// The owner's choice to keep Multiview and picture in picture to devices on the home network (they use more of
/// the server and of the upload than one channel). Home is what Jellyfin's own network settings call local.
/// </summary>
public static class HomeOnly
{
    /// <summary>What a device away from home is told.</summary>
    public const string Message = "Multiview and picture in picture are only available at home on this server.";

    /// <summary>Gets a value indicating whether the owner limited Multiview to the home network.</summary>
    public static bool Enabled => Plugin.Instance?.Configuration.MultiviewHomeOnly == true;

    /// <summary>Whether this request comes from away from home while Multiview is limited to home.</summary>
    /// <param name="context">The request.</param>
    /// <returns>True when Multiview should be refused.</returns>
    public static bool Refused(HttpContext context)
    {
        if (!Enabled)
        {
            return false;
        }

        var address = context.Connection.RemoteIpAddress;
        if (address is null)
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var network = context.RequestServices.GetService<INetworkManager>();
        return network is not null && !network.IsInLocalNetwork(address);
    }
}
