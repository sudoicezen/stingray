using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>A regional news channel: where it's for, and how TV services name its streams.</summary>
/// <param name="Name">The channel's name in the line-up ("CBS News Texas").</param>
/// <param name="Lat">Latitude of the area it covers.</param>
/// <param name="Lon">Longitude.</param>
/// <param name="Miles">How far from there it's offered.</param>
/// <param name="Search">A word or two Dispatcharr's stream search narrows by.</param>
/// <param name="Pattern">Stream names it matches (folded: lower case, punctuation as spaces).</param>
/// <param name="Guides">Guide entry names to try, besides <paramref name="Name"/>.</param>
public sealed record RegionalNewsChannel(string Name, double Lat, double Lon, double Miles, string Search, string Pattern, string[] Guides);

/// <summary>
/// Regional news for My Local Channels: with someone's ZIP code, the area's local stations are joined by its regional
/// news channels (a city's CBS News or FOX LOCAL stream, Spectrum News, News 12...), when the TV service carries them.
/// Like local stations, they're hidden from people in other areas. Names and places only; nothing licensed.
/// </summary>
public static partial class RegionalNews
{
    private static RegionalNewsChannel C(string name, double lat, double lon, string search, string pattern, double miles = 75, params string[] guides) =>
        new(name, lat, lon, miles, search, pattern, guides);

    /// <summary>Gets every regional news channel Stingray knows.</summary>
    public static IReadOnlyList<RegionalNewsChannel> All { get; } =
    [
        // CBS News 24/7 local streams
        C("CBS News Baltimore", 39.29, -76.61, "cbs news", @"^cbs news baltimore$"),
        C("CBS News Bay Area", 37.77, -122.42, "cbs news", @"^cbs news bay area$"),
        C("CBS News Boston", 42.36, -71.06, "cbs news", @"^cbs news boston$"),
        C("CBS News Chicago", 41.88, -87.63, "cbs news", @"^cbs news chicago$"),
        C("CBS News Colorado", 39.74, -104.99, "cbs news", @"^cbs news colorado$", 120),
        C("CBS News Detroit", 42.33, -83.05, "cbs news", @"^cbs news detroit$"),
        C("CBS News Los Angeles", 34.05, -118.24, "cbs news", @"^cbs news los angeles$"),
        C("CBS News Miami", 25.76, -80.19, "cbs news", @"^cbs news miami$"),
        C("CBS News Minnesota", 44.98, -93.27, "cbs news", @"^cbs news minnesota$", 120),
        C("CBS News New York", 40.71, -74.01, "cbs news", @"^cbs news new york$"),
        C("CBS News Philadelphia", 39.95, -75.17, "cbs news", @"^cbs news philadelphia$"),
        C("CBS News Pittsburgh", 40.44, -79.99, "cbs news", @"^cbs news pittsburgh$"),
        C("CBS News Sacramento", 38.58, -121.49, "cbs news", @"^cbs news sacramento$"),
        C("CBS News Texas", 32.78, -96.80, "cbs news", @"^cbs news texas$", 120),
        // FOX LOCAL
        C("FOX LOCAL Atlanta", 33.75, -84.39, "fox local", @"^fox local atlanta$"),
        C("FOX LOCAL Austin", 30.27, -97.74, "fox local", @"^fox local austin$"),
        C("FOX LOCAL Chicago", 41.88, -87.63, "fox local", @"^fox local chicago$"),
        C("FOX LOCAL Dallas-Fort Worth", 32.78, -96.80, "fox local", @"^fox local dallas( fort worth)?$"),
        C("FOX LOCAL Detroit", 42.33, -83.05, "fox local", @"^fox local detroit$"),
        C("FOX LOCAL Houston", 29.76, -95.37, "fox local", @"^fox local houston$"),
        C("FOX LOCAL Los Angeles", 34.05, -118.24, "fox local", @"^fox local los angeles$"),
        C("FOX LOCAL Milwaukee", 43.04, -87.91, "fox local", @"^fox local milwaukee$"),
        C("FOX LOCAL Minnesota", 44.98, -93.27, "fox local", @"^fox local minnesota$", 120),
        C("FOX LOCAL New York", 40.71, -74.01, "fox local", @"^fox local new york$"),
        C("FOX LOCAL Orlando", 28.54, -81.38, "fox local", @"^fox local orlando$"),
        C("FOX LOCAL Philadelphia", 39.95, -75.17, "fox local", @"^fox local philadelphia$"),
        C("FOX LOCAL San Francisco", 37.77, -122.42, "fox local", @"^fox local san francisco$"),
        C("FOX LOCAL Seattle", 47.61, -122.33, "fox local", @"^fox local seattle$"),
        C("FOX LOCAL Tampa Bay", 27.95, -82.46, "fox local", @"^fox local tampa( bay)?$"),
        C("FOX LOCAL Washington DC", 38.91, -77.04, "fox local", @"^fox local washington( dc)?$"),
        // NBC News local streams
        C("NBC News Boston", 42.36, -71.06, "nbc news", @"^(peacock live )?nbc news boston$"),
        C("NBC News Chicago", 41.88, -87.63, "nbc news", @"^(peacock live )?nbc news chicago$"),
        C("NBC News Los Angeles", 34.05, -118.24, "nbc news", @"^(peacock live )?nbc news (la|los angeles)$"),
        C("NBC News New York", 40.71, -74.01, "nbc news", @"^(peacock live )?nbc news new york$"),
        C("NBC News Philadelphia", 39.95, -75.17, "nbc news", @"^(peacock live )?nbc news philadelphia$"),
        // News 12 (New York area)
        C("News 12 The Bronx", 40.84, -73.86, "news", @"^news ?12 (the )?bronx$", 20),
        C("News 12 Brooklyn", 40.68, -73.94, "news", @"^news ?12 brooklyn$", 20),
        C("News 12 Connecticut", 41.15, -73.25, "news", @"^news ?12 conn?ecticut$", 40),
        C("News 12 Hudson Valley", 41.50, -74.00, "news", @"^news ?12 hudson valley$", 40),
        C("News 12 Long Island", 40.79, -73.13, "news", @"^news ?12 long island$", 40),
        C("News 12 New Jersey", 40.50, -74.40, "news", @"^news ?12 new jersey$", 45),
        C("News 12 Westchester", 41.03, -73.76, "news", @"^news ?12 westchester$", 20),
        // Spectrum News
        C("Spectrum News NY1", 40.71, -74.01, "spectrum", @"^spectrum news (1 )?ny1$", 30),
        C("Spectrum News Albany", 42.65, -73.76, "spectrum", @"^spectrum news (1 )?albany( capital region)?$", 80),
        C("Spectrum News Buffalo", 42.89, -78.88, "spectrum", @"^spectrum news (1 )?buffalo$", 70),
        C("Spectrum News Central NY", 43.05, -76.15, "spectrum", @"^spectrum news (1 )?central ny$", 70),
        C("Spectrum News Rochester", 43.16, -77.61, "spectrum", @"^spectrum news (1 )?rochester$", 60),
        C("Spectrum News Hudson Valley", 41.50, -74.00, "spectrum", @"^spectrum news (1 )?hudson valley$", 50),
        C("Spectrum News Southern Tier", 42.10, -75.92, "spectrum", @"^spectrum news (1 )?southern tier$", 60),
        C("Spectrum News Austin", 30.27, -97.74, "spectrum", @"^spectrum news (1 )?austin$", 80),
        C("Spectrum News San Antonio", 29.42, -98.49, "spectrum", @"^spectrum news (1 )?san antonio$", 80),
        C("Spectrum News Dallas-Fort Worth", 32.78, -96.80, "spectrum", @"^spectrum news (1 )?dallas( ft worth)?$", 80),
        C("Spectrum News El Paso", 31.76, -106.49, "spectrum", @"^spectrum news (1 )?el paso( texas)?$", 80),
        C("Spectrum News Charlotte", 35.23, -80.84, "spectrum", @"^spectrum news (1 )?charlotte$", 70),
        C("Spectrum News Raleigh", 35.78, -78.64, "spectrum", @"^spectrum news (1 )?raleigh$", 70),
        C("Spectrum News Greensboro", 36.07, -79.79, "spectrum", @"^spectrum news (1 )?greensboro$", 60),
        C("Spectrum News Wilmington", 34.23, -77.94, "spectrum", @"^spectrum news (1 )?(wilmington|coastal)$", 70),
        C("Spectrum News Carolinas Mountains", 35.60, -82.55, "spectrum", @"^spectrum news (1 )?(carolinas )?mountains?$", 70),
        C("Spectrum News Cincinnati", 39.10, -84.51, "spectrum", @"^spectrum news (1 )?(cincinnati|covington)$", 60),
        C("Spectrum News Cleveland", 41.50, -81.69, "spectrum", @"^spectrum news (1 )?cleveland( akron)?$", 60),
        C("Spectrum News Columbus", 39.96, -83.00, "spectrum", @"^spectrum news (1 )?columbus$", 60),
        C("Spectrum News Dayton", 39.76, -84.19, "spectrum", @"^spectrum news (1 )?dayton$", 50),
        C("Spectrum News Toledo", 41.65, -83.54, "spectrum", @"^spectrum news (1 )?toledo( lima)?$", 60),
        C("Spectrum News Louisville", 38.25, -85.76, "spectrum", @"^spectrum news (1 )?louisville$", 70),
        C("Spectrum News Lexington", 38.04, -84.50, "spectrum", @"^spectrum news (1 )?lexington$", 70),
        C("Spectrum News Evansville", 37.97, -87.57, "spectrum", @"^spectrum news (1 )?evansville$", 60),
        C("Spectrum News Kansas City", 39.10, -94.58, "spectrum", @"^spectrum news (1 )?kansas city$", 70),
        C("Spectrum News St. Louis", 38.63, -90.20, "spectrum", @"^spectrum news (1 )?(mo )?st louis( ip)?$", 70),
        C("Spectrum News Milwaukee", 43.04, -87.91, "spectrum", @"^spectrum news? (1 )?milwaukee$", 50),
        C("Spectrum News Wisconsin", 43.07, -89.40, "spectrum", @"^spectrum news (1 )?wisconsin$", 120),
        C("Spectrum News Worcester", 42.26, -71.80, "spectrum", @"^spectrum news (1 )?worcester$", 50),
        C("Spectrum News Maine", 43.66, -70.26, "spectrum", @"^spectrum news (1 )?maine$", 150),
        C("Spectrum News SoCal", 34.05, -118.24, "spectrum", @"^spectrum news (1 )?so ?cal$", 80),
        C("Spectrum News 13", 28.54, -81.38, "spectrum", @"^spectrum news 13$", 80, "Spectrum News 13"),
        C("Spectrum Bay News 9", 27.95, -82.46, "news", @"^(spectrum )?bay news 9( tampa)?$", 80, "Bay News 9"),
        // Local Now
        C("Local Now Austin", 30.27, -97.74, "local now", @"^local now austin$"),
        C("Local Now Las Vegas", 36.17, -115.14, "local now", @"^local now las vegas$"),
        C("Local Now Memphis", 35.15, -90.05, "local now", @"^local now memphis$"),
        C("Local Now New Orleans", 29.95, -90.07, "local now", @"^local now new orleans$"),
    ];

    /// <summary>A stream or channel name folded for matching: lower case, the leading country code and quality tags
    /// dropped, bracketed notes dropped, punctuation as single spaces.</summary>
    /// <param name="name">Name.</param>
    /// <returns>Folded name.</returns>
    public static string Fold(string? name)
    {
        var s = (name ?? string.Empty).ToLowerInvariant();
        s = Brackets().Replace(s, " ");
        s = Regex.Replace(s, @"^\s*(us|usa)\s*[:|]+\s*|^\s*(us|usa)\s+", string.Empty);
        s = NonWord().Replace(s, " ");
        s = Regex.Replace(s, @"\b(hd|fhd|uhd|sd|4k|hevc|backup)\b", " ");
        return string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Whether a stream is one of a channel's (geo-blocked copies left out).</summary>
    /// <param name="channel">Channel.</param>
    /// <param name="streamName">Stream name.</param>
    /// <returns>True on a match.</returns>
    public static bool Matches(RegionalNewsChannel channel, string? streamName) =>
        !(streamName ?? string.Empty).Contains("geo-blocked", StringComparison.OrdinalIgnoreCase)
        && Regex.IsMatch(Fold(streamName), channel.Pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>The regional news channel a line-up channel is (by its exact name), if any.</summary>
    /// <param name="channelName">The channel's name.</param>
    /// <returns>The channel, or null.</returns>
    public static RegionalNewsChannel? Find(string? channelName) =>
        All.FirstOrDefault(c => string.Equals(c.Name, channelName?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The regional news channels for a place, nearest first.</summary>
    /// <param name="lat">Latitude.</param>
    /// <param name="lon">Longitude.</param>
    /// <returns>Channels within their reach.</returns>
    public static List<RegionalNewsChannel> Near(double lat, double lon) =>
        All.Select(c => (Channel: c, Miles: LocalStations.Miles(lat, lon, c.Lat, c.Lon)))
            .Where(x => x.Miles <= x.Channel.Miles)
            .OrderBy(x => x.Miles)
            .Select(x => x.Channel)
            .ToList();

    /// <summary>The regional news channels for a ZIP code.</summary>
    /// <param name="zip">Five digits.</param>
    /// <returns>Channels, nearest first; none for an unknown ZIP code.</returns>
    public static List<RegionalNewsChannel> Near(string? zip) =>
        LocalStations.ZipPoint(zip) is { } p ? Near(p.Lat, p.Lon) : [];

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)|®")]
    private static partial Regex Brackets();

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NonWord();
}
