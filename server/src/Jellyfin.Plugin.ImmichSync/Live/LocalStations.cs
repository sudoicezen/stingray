using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>A licensed US TV station.</summary>
/// <param name="Call">Call sign without suffix (KXAN).</param>
/// <param name="City">Community of license.</param>
/// <param name="State">Its state.</param>
/// <param name="Lat">Latitude of the community.</param>
/// <param name="Lon">Longitude of the community.</param>
/// <param name="Network">Network, as the FCC lists it (may be empty).</param>
/// <param name="Virtual">Virtual channel number (may be empty).</param>
/// <param name="Kind">full, classa or low (power).</param>
/// <param name="Market">TV market name (may be empty).</param>
public sealed record LocalStation(string Call, string City, string State, double Lat, double Lon, string Network, string Virtual, string Kind, string Market);

/// <summary>A station near a ZIP code.</summary>
/// <param name="Station">The station.</param>
/// <param name="Miles">How far its community is.</param>
public sealed record NearStation(LocalStation Station, double Miles);

/// <summary>
/// My Local Channels' data: US TV stations (FCC licence database) and ZIP code centres (US Census), both public
/// domain, built by tools/locals-data.py into Live/Data/locals.json.gz. "Local" means a station whose community of
/// license is within antenna reach of the ZIP code: 60 miles for full power, 40 for Class A, 25 for low power.
/// </summary>
public static partial class LocalStations
{
    private static readonly Lazy<(Dictionary<string, LocalStation> Stations, Dictionary<string, (double Lat, double Lon)> Zips)> Data = new(Load);

    /// <summary>Gets the number of stations known.</summary>
    public static int Count => Data.Value.Stations.Count;

    /// <summary>Whether a ZIP code is known.</summary>
    /// <param name="zip">Five digits.</param>
    /// <returns>Whether it is.</returns>
    public static bool KnownZip(string? zip) => zip is { Length: 5 } && Data.Value.Zips.ContainsKey(zip);

    /// <summary>Where a ZIP code is, if known.</summary>
    /// <param name="zip">Five digits.</param>
    /// <returns>Its centre, or null.</returns>
    public static (double Lat, double Lon)? ZipPoint(string? zip) =>
        zip is { Length: 5 } && Data.Value.Zips.TryGetValue(zip, out var p) ? p : null;

    /// <summary>The station with a call sign, if known.</summary>
    /// <param name="call">The call sign.</param>
    /// <returns>The station, or null.</returns>
    public static LocalStation? Find(string call) => Data.Value.Stations.GetValueOrDefault(call);

    /// <summary>Stations within reach of a ZIP code, nearest and strongest first.</summary>
    /// <param name="zip">Five digits.</param>
    /// <returns>The stations.</returns>
    public static List<NearStation> Near(string zip)
    {
        if (!Data.Value.Zips.TryGetValue(zip, out var here))
        {
            return [];
        }

        return Data.Value.Stations.Values
            .Select(s => new NearStation(s, Math.Round(Miles(here.Lat, here.Lon, s.Lat, s.Lon), 1)))
            .Where(n => n.Miles <= Reach(n.Station.Kind))
            .OrderBy(n => KindOrder(n.Station.Kind))
            .ThenBy(n => n.Miles)
            .ThenBy(n => n.Station.Call, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The station call signs in a channel's name ("FOX 7 (KTBC)", "KXAN-DT"), known stations only.</summary>
    /// <param name="name">The channel's name.</param>
    /// <returns>The call signs.</returns>
    public static IEnumerable<string> CallSigns(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            yield break;
        }

        foreach (Match m in CallSign().Matches(name))
        {
            var call = m.Groups[1].Value;
            if (Data.Value.Stations.ContainsKey(call))
            {
                yield return call;
            }
        }
    }

    /// <summary>Whether a call sign appears in a name on its own (KXAN in "NBC 36 KXAN HD", not in "KXANT").</summary>
    /// <param name="call">The call sign.</param>
    /// <param name="name">The name.</param>
    /// <returns>Whether it does.</returns>
    public static bool Mentions(string call, string? name) =>
        !string.IsNullOrEmpty(name) && CallSign().Matches(name).Any(m => m.Groups[1].Value == call);

    /// <summary>The name a channel for a station gets, in the style "FOX 7 (KTBC)", or "KTBC Austin" without a network.</summary>
    /// <param name="station">The station.</param>
    /// <returns>The name.</returns>
    public static string ChannelName(LocalStation station)
    {
        var network = Network(station);
        var number = station.Virtual.Split('.')[0].Trim();
        return network.Length > 0
            ? $"{network}{(number.Length > 0 ? " " + number : string.Empty)} ({station.Call})"
            : $"{station.Call} {station.City.Replace(",", string.Empty, StringComparison.Ordinal)}";
    }

    /// <summary>The station's network as shown (empty for independent stations).</summary>
    /// <param name="station">The station.</param>
    /// <returns>The network.</returns>
    public static string Network(LocalStation station)
    {
        // The FCC lists a station's sub-channels too ("NBC, ME-TV"): keep the main network. A comma would also
        // break the channel list Jellyfin reads (it takes the name after the last comma).
        var n = station.Network.Split([',', '/', ';'], 2)[0].Trim();
        return n.Length == 0 || n is "IND" or "INDEPENDENT" or "NONE" or "N/A" ? string.Empty : n;
    }

    /// <summary>Great-circle distance in miles.</summary>
    /// <param name="lat1">First latitude.</param>
    /// <param name="lon1">First longitude.</param>
    /// <param name="lat2">Second latitude.</param>
    /// <param name="lon2">Second longitude.</param>
    /// <returns>The miles.</returns>
    public static double Miles(double lat1, double lon1, double lat2, double lon2)
    {
        static double Rad(double d) => d * Math.PI / 180;
        var a = Math.Pow(Math.Sin(Rad(lat2 - lat1) / 2), 2) + (Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Pow(Math.Sin(Rad(lon2 - lon1) / 2), 2));
        return 3958.8 * 2 * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private static double Reach(string kind) => kind switch { "full" => 60, "classa" => 40, _ => 25 };

    private static int KindOrder(string kind) => kind switch { "full" => 0, "classa" => 1, _ => 2 };

    private static (Dictionary<string, LocalStation>, Dictionary<string, (double, double)>) Load()
    {
        var stations = new Dictionary<string, LocalStation>(StringComparer.Ordinal);
        var zips = new Dictionary<string, (double, double)>(StringComparer.Ordinal);
        var resource = typeof(LocalStations).Assembly.GetManifestResourceStream("Jellyfin.Plugin.ImmichSync.Live.Data.locals.json.gz");
        if (resource is null)
        {
            return (stations, zips);
        }

        using (resource)
        using (var gzip = new GZipStream(resource, CompressionMode.Decompress))
        using (var doc = JsonDocument.Parse(gzip))
        {
            foreach (var s in doc.RootElement.GetProperty("stations").EnumerateArray())
            {
                var a = s.EnumerateArray().ToArray();
                var station = new LocalStation(a[0].GetString()!, a[1].GetString() ?? string.Empty, a[2].GetString() ?? string.Empty, a[3].GetDouble(), a[4].GetDouble(), a[5].GetString() ?? string.Empty, a[6].GetString() ?? string.Empty, a[7].GetString() ?? "low", a[8].GetString() ?? string.Empty);
                stations[station.Call] = station;
            }

            foreach (var z in doc.RootElement.GetProperty("zips").EnumerateObject())
            {
                zips[z.Name] = (z.Value[0].GetDouble(), z.Value[1].GetDouble());
            }
        }

        return (stations, zips);
    }

    // A call sign on its own: K or W and 2-3 more capitals, optionally -TV/-DT/-LD/-CD/-CA/-LP and a digit
    [GeneratedRegex(@"(?<![A-Za-z0-9])([KW][A-Z]{2,3})(?:-(?:TV|DT|LD|CD|CA|LP)\d?)?(?![A-Za-z])")]
    private static partial Regex CallSign();
}
