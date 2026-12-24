using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.Session;

namespace Jellyfin.Plugin.ImmichSync.Rokus;

/// <summary>A Roku Stingray Server knows of: its address, the name Jellyfin has for it, and whether it was added by address.</summary>
public sealed record KnownRoku(string Ip, string Name, bool Added);

/// <summary>The house's Rokus: those Stingray has been used on lately, those ticked for the home screen, and those added by address.</summary>
public static class RokuDirectory
{
    public static List<KnownRoku> Known(ISessionManager sessions)
    {
        var config = Plugin.Instance?.Configuration;
        var added = config?.RokuDevices ?? [];
        var list = sessions.Sessions
            .Where(s => s.Client == "Stingray" && RokuEcp.IsAddress(s.RemoteEndPoint))
            .GroupBy(s => s.RemoteEndPoint)
            .Select(g => new KnownRoku(g.Key, g.OrderByDescending(s => s.LastActivityDate).First().DeviceName, added.Contains(g.Key)))
            .ToList();
        foreach (var ip in added.Concat(config?.HomeScreenRokus ?? []).Where(RokuEcp.IsAddress).Distinct())
        {
            if (list.All(r => r.Ip != ip))
            {
                list.Add(new KnownRoku(ip, string.Empty, added.Contains(ip)));
            }
        }

        return list;
    }
}
