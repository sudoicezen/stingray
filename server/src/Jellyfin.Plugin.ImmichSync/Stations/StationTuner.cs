using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml;

namespace Jellyfin.Plugin.ImmichSync.Stations;

/// <summary>What the guide shows for one programme, beyond its slot: read from the library.</summary>
/// <param name="Overview">The summary.</param>
/// <param name="Genres">Genres.</param>
/// <param name="Rating">Parental rating ("PG-13").</param>
/// <param name="Year">The year it came out.</param>
/// <param name="IsMovie">Whether it is a film.</param>
/// <param name="Season">Season number (episodes).</param>
/// <param name="Episode">Episode number (episodes).</param>
/// <param name="EpisodeTitle">The episode's own title (episodes).</param>
/// <param name="Image">A picture address, or null.</param>
public sealed record StationProgrammeInfo(string? Overview, IReadOnlyList<string> Genres, string? Rating, int? Year, bool IsMovie, int? Season, int? Episode, string? EpisodeTitle, string? Image);

/// <summary>
/// Stations as a Jellyfin tuner: an M3U channel list and an XMLTV programme guide, the same formats a TV service
/// gives Jellyfin, so stations are ordinary Live TV channels in every Jellyfin app. Pure: no Jellyfin here.
/// </summary>
public static class StationTuner
{
    /// <summary>The path every tuner address starts with (after the server's base address).</summary>
    public const string PathPrefix = "/Stingray/Stations/Tuner/";

    /// <summary>The guide id of a station (the M3U's tvg-id, the XMLTV channel id).</summary>
    /// <param name="stationId">The station's id.</param>
    /// <returns>The guide id.</returns>
    public static string GuideId(string stationId) => "stingray-station-" + stationId;

    /// <summary>The station id in a guide id, or null.</summary>
    /// <param name="guideId">The guide id.</param>
    /// <returns>The station id.</returns>
    public static string? StationOf(string? guideId) =>
        guideId is not null && guideId.StartsWith("stingray-station-", StringComparison.Ordinal) ? guideId["stingray-station-".Length..] : null;

    /// <summary>The channel list.</summary>
    /// <param name="channels">The stations on the guide, in number order.</param>
    /// <param name="baseUrl">The tuner's base address (…/Stingray/Stations/Tuner/{key}).</param>
    /// <param name="group">The group name every station carries ("Stations").</param>
    /// <returns>M3U text.</returns>
    public static string Playlist(IEnumerable<StationChannel> channels, string baseUrl, string group)
    {
        var sb = new StringBuilder("#EXTM3U\n");
        foreach (var c in channels)
        {
            var name = Clean(c.Name);
            sb.Append(CultureInfo.InvariantCulture, $"#EXTINF:-1 tvg-id=\"{GuideId(c.Id)}\" tvg-chno=\"{c.Number}\" tvg-name=\"{name}\" group-title=\"{Clean(group)}\",{name}\n");
            sb.Append(CultureInfo.InvariantCulture, $"{baseUrl.TrimEnd('/')}/{Uri.EscapeDataString(c.Id)}/stream.ts\n");
        }

        return sb.ToString();
    }

    /// <summary>The programme guide.</summary>
    /// <param name="channels">The stations on the guide.</param>
    /// <param name="slots">Each station's programmes.</param>
    /// <param name="info">What the library says about a programme's film or episode (null when it's gone).</param>
    /// <returns>XMLTV text.</returns>
    public static string Guide(IEnumerable<StationChannel> channels, Func<string, IEnumerable<StationSlot>> slots, Func<Guid, StationProgrammeInfo?> info)
    {
        var settings = new XmlWriterSettings { Indent = false, OmitXmlDeclaration = false, Encoding = new UTF8Encoding(false) };
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(new Utf8StringWriter(sb), settings))
        {
            w.WriteStartElement("tv");
            w.WriteAttributeString("generator-info-name", "Stingray Stations");
            var list = channels.ToList();
            foreach (var c in list)
            {
                w.WriteStartElement("channel");
                w.WriteAttributeString("id", GuideId(c.Id));
                w.WriteElementString("display-name", c.Name);
                w.WriteElementString("display-name", c.Number.ToString(CultureInfo.InvariantCulture));
                w.WriteEndElement();
            }

            foreach (var c in list)
            {
                foreach (var s in slots(c.Id))
                {
                    var i = info(s.ItemId);
                    w.WriteStartElement("programme");
                    w.WriteAttributeString("start", Time(s.Start));
                    w.WriteAttributeString("stop", Time(s.End));
                    w.WriteAttributeString("channel", GuideId(c.Id));
                    w.WriteElementString("title", s.Title);
                    if (i?.EpisodeTitle is { Length: > 0 } episodeTitle)
                    {
                        w.WriteElementString("sub-title", episodeTitle);
                    }

                    if (i?.Overview is { Length: > 0 } overview)
                    {
                        w.WriteElementString("desc", overview);
                    }

                    if (i?.Year is { } year)
                    {
                        w.WriteElementString("date", year.ToString(CultureInfo.InvariantCulture));
                    }

                    if (i is not null)
                    {
                        // Jellyfin marks films and series from these categories
                        w.WriteElementString("category", i.IsMovie ? "Movie" : "Series");
                        foreach (var g in i.Genres.Take(4))
                        {
                            w.WriteElementString("category", g);
                        }
                    }

                    if (i?.Image is { Length: > 0 } image)
                    {
                        w.WriteStartElement("icon");
                        w.WriteAttributeString("src", image);
                        w.WriteEndElement();
                    }

                    if (i is { IsMovie: false, Season: { } season, Episode: { } episode })
                    {
                        w.WriteStartElement("episode-num");
                        w.WriteAttributeString("system", "xmltv_ns");
                        w.WriteString(string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0, season - 1)}.{Math.Max(0, episode - 1)}."));
                        w.WriteEndElement();
                        w.WriteStartElement("episode-num");
                        w.WriteAttributeString("system", "onscreen");
                        w.WriteString(string.Create(CultureInfo.InvariantCulture, $"S{season:00}E{episode:00}"));
                        w.WriteEndElement();
                    }

                    if (i?.Rating is { Length: > 0 } rating)
                    {
                        w.WriteStartElement("rating");
                        w.WriteElementString("value", rating);
                        w.WriteEndElement();
                    }

                    w.WriteEndElement();
                }
            }

            w.WriteEndElement();
        }

        return sb.ToString();
    }

    /// <summary>Whether a station may go on the guide under a rating cut-off: everything it can play is at or below it.
    /// No cut-off: every station.</summary>
    /// <param name="highestLevel">The highest parental level among the titles its rules find (see <see cref="StationRules.Level"/>).</param>
    /// <param name="cutoff">The cut-off rating ("PG-13"), or empty.</param>
    /// <returns>True when it may.</returns>
    public static bool AllowedOnGuide(int highestLevel, string? cutoff) =>
        string.IsNullOrWhiteSpace(cutoff) || highestLevel <= StationRules.Level(cutoff);

    /// <summary>XMLTV time: yyyyMMddHHmmss +0000.</summary>
    /// <param name="utc">A UTC time.</param>
    /// <returns>The text.</returns>
    public static string Time(DateTime utc) => utc.ToUniversalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + " +0000";

    // A StringWriter says UTF-16 in the XML declaration; the guide is served as UTF-8, so say that
    private sealed class Utf8StringWriter(StringBuilder sb) : System.IO.StringWriter(sb, CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => new UTF8Encoding(false);
    }

    private static string Clean(string? text) => (text ?? string.Empty).Replace("\"", "'", StringComparison.Ordinal).Replace(",", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
}
