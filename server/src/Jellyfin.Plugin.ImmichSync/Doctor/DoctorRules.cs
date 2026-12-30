using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.ImmichSync.Diagnostics;

namespace Jellyfin.Plugin.ImmichSync.Doctor;

/// <summary>Something the doctor check found: "problem" (something doesn't work), "warning" (worth a look) or "ok".</summary>
public sealed record Finding(string Level, string Title, string Fix);

/// <summary>What one Roku looks like to the server.</summary>
public sealed record RokuLook(string Ip, string Name, bool Answers, string ControlMode, bool DeveloperMode, Version? Stingray);

/// <summary>What Live TV looks like, for the doctor check.</summary>
/// <param name="Tuners">Jellyfin's tuners: (name, tags Stingray Server gives its channels).</param>
/// <param name="GuideProviders">How many guide sources Jellyfin has.</param>
/// <param name="Channels">How many channels.</param>
/// <param name="ChannelsWithoutGuide">Channels with nothing in the guide for the next 24 hours.</param>
/// <param name="ChannelsWithoutLogo">Channels without a picture.</param>
/// <param name="DuplicateNames">Channel names used more than once (name, count), within one tuner.</param>
/// <param name="EverySeries">Series recordings that record every airing, even episodes in the library.</param>
/// <param name="SkippingSeries">Series recordings that skip episodes in the library.</param>
/// <param name="GuardOn">Whether the episode guard is on.</param>
public sealed record LiveTvLook(
    IReadOnlyList<(string Name, int Tags)> Tuners,
    int GuideProviders,
    int Channels,
    int ChannelsWithoutGuide,
    int ChannelsWithoutLogo,
    IReadOnlyList<(string Name, int Count)> DuplicateNames,
    IReadOnlyList<string> EverySeries,
    int SkippingSeries,
    bool GuardOn);

/// <summary>One step of the Live TV checklist: Done, or not yet (Optional ones don't hold anything up), and how.</summary>
public sealed record ChecklistStep(string Title, bool Done, bool Optional, string Detail, string How);

/// <summary>The doctor check's rules, apart from gathering the facts (so they can be tested).</summary>
public static class DoctorRules
{
    public static IEnumerable<Finding> Rokus(IEnumerable<RokuLook> rokus, Version? newestApp)
    {
        foreach (var r in rokus)
        {
            var name = string.IsNullOrEmpty(r.Name) ? r.Ip : $"{r.Name} ({r.Ip})";
            if (!r.Answers)
            {
                yield return new Finding("problem", $"{name} isn't answering the server.", "Check it's on and connected. The server must reach it on port 8060 (across networks, your firewall must allow it), and on the Roku: Settings > System > Advanced system settings > Control by mobile apps must be Permissive.");
                continue;
            }

            if (r.ControlMode is "limited" or "disabled")
            {
                yield return new Finding("problem", $"{name} doesn't let the server control it ({r.ControlMode}).", "On the Roku: Settings > System > Advanced system settings > Control by mobile apps > Permissive. Needed for Apps, the home screen setting, the phone remote's buttons and Install.");
            }

            if (r.Stingray is null && !r.DeveloperMode)
            {
                yield return new Finding("warning", $"{name} has no Stingray, and developer mode is off.", "Turn developer mode on (on its remote: Home 3 times, Up 2, Right, Left, Right, Left, Right), then Install on the TVs tab.");
            }
            else if (r.Stingray is not null && newestApp is not null && newestApp > r.Stingray)
            {
                yield return new Finding("warning", $"{name} has Stingray {r.Stingray.ToString(3)}; {newestApp.ToString(3)} is out.", "TVs tab: tick it and press Install Stingray on ticked Rokus (or turn on automatic updates).");
            }
        }
    }

    /// <summary>
    /// The Live TV checklist: what a new set-up usually lacks, in the order it's set up (see docs/LIVE-TV-SETUP.md).
    /// Nothing when Live TV isn't set up at all and has no channels: not everyone wants it.
    /// </summary>
    /// <summary>
    /// The Live TV set-up as a checklist (docs/LIVE-TV-SETUP.md as ticks): tuner, guide, programmes and logos on the
    /// channels, tags when there are several tuners, series recordings that skip what you have, Dispatcharr.
    /// </summary>
    /// <param name="tv">What the server has.</param>
    /// <param name="recordingFolderSet">Whether a recordings folder is chosen.</param>
    /// <param name="dispatcharrLinked">Whether Stingray Server knows Dispatcharr.</param>
    /// <returns>The steps, in order.</returns>
    public static List<ChecklistStep> LiveTvChecklist(LiveTvLook tv, bool recordingFolderSet, bool dispatcharrLinked)
    {
        static int Pct(int part, int whole) => whole == 0 ? 0 : (int)Math.Round(100.0 * part / whole);
        var steps = new List<ChecklistStep>
        {
            new("Add your TV service as a tuner", tv.Tuners.Count > 0, false,
                tv.Tuners.Count == 0 ? "No tuner yet." : (tv.Tuners.Count == 1 ? $"1 tuner, {tv.Channels} channels." : $"{tv.Tuners.Count} tuners, {tv.Channels} channels."),
                "Dashboard > Live TV > Tuner Devices > +: M3U Tuner, with the M3U address of your TV service (in Dispatcharr: one per channel profile)."),
            new("Add the guide", tv.GuideProviders > 0, false,
                tv.GuideProviders == 0 ? "No guide yet." : $"{tv.GuideProviders} guide source(s).",
                "Dashboard > Live TV > TV Guide Data Providers > +: XMLTV, with your TV service's guide (EPG) address. Then Refresh Guide."),
        };

        if (tv.Channels > 0)
        {
            var noGuide = Pct(tv.ChannelsWithoutGuide, tv.Channels);
            steps.Add(new("Channels show what's on", noGuide <= 20, false,
                tv.ChannelsWithoutGuide == 0 ? "Every channel has programmes for the next day." : $"{tv.ChannelsWithoutGuide} of {tv.Channels} channels ({noGuide}%) have nothing in the guide.",
                "Match those channels to guide entries: in Dispatcharr (Channels > the channel > EPG, or a matching plugin), or Dashboard > Live TV > the guide > Map Channels. Then Refresh Guide."));
            var noLogo = Pct(tv.ChannelsWithoutLogo, tv.Channels);
            steps.Add(new("Channels have logos", noLogo <= 20, true,
                tv.ChannelsWithoutLogo == 0 ? "Every channel has a logo." : $"{tv.ChannelsWithoutLogo} of {tv.Channels} channels ({noLogo}%) have no logo.",
                "Logos come with the tuner's M3U (tvg-logo) or the guide. In Dispatcharr a logo plugin can fill them in."));
        }

        if (tv.Tuners.Count > 1)
        {
            var untagged = tv.Tuners.Where(t => t.Tags == 0).Select(t => t.Name).ToList();
            steps.Add(new("Tag each tuner's channels", untagged.Count == 0, false,
                untagged.Count == 0 ? "Every tuner has tags." : "No tags yet: " + string.Join(", ", untagged) + ".",
                "Below, in Channel tags: give each tuner a content or region tag (Sports, Texas locals, Adult). People filter the guide by them, hide them in Stingray, and you can block a tag per account in Jellyfin."));
        }

        steps.Add(new("Choose a recordings folder", recordingFolderSet, true,
            recordingFolderSet ? "Set." : "Jellyfin records into its own data folder.",
            "Dashboard > Live TV > DVR: Recording path, on a disk with room. Give accounts that may record \"Allow Live TV recording management\" (Users > the user)."));

        var everyAiring = tv.EverySeries.Count;
        steps.Add(new("Series recordings skip what you have", everyAiring == 0 && tv.GuardOn, false,
            !tv.GuardOn ? "The episode guard is off." : (everyAiring == 0 ? "Series recordings record each episode once." : $"{everyAiring} series recording(s) record every airing: " + string.Join(", ", tv.EverySeries.Take(3)) + "."),
            !tv.GuardOn ? "Turn on Record each episode once (Series recordings, below)." : "In Stingray, Recordings > Series > the series > What to record > Episodes I don't have."));

        steps.Add(new("Link Dispatcharr", dispatcharrLinked, true,
            dispatcharrLinked ? "Linked." : "Not linked.",
            "Dispatcharr (optional), below: its address and API key. Stingray then shows when every stream is in use, and the Doctor checks it."));
        return steps;
    }

    /// <summary>
    /// On-demand libraries (.strm files that stream from the TV service): anything that reads every video in them,
    /// such as trickplay previews or chapter images, streams each title from the provider in the background.
    /// </summary>
    /// <param name="libraries">Each on-demand library: name, trickplay on, chapter images on.</param>
    /// <param name="introSkipper">Whether the Intro Skipper plugin is installed.</param>
    /// <returns>Findings.</returns>
    public static IEnumerable<Finding> OnDemand(IEnumerable<(string Name, bool Trickplay, bool Chapters)> libraries, bool introSkipper)
    {
        var list = libraries.ToList();
        foreach (var (name, trickplay, chapters) in list)
        {
            var what = new List<string>();
            if (trickplay)
            {
                what.Add("trickplay previews");
            }

            if (chapters)
            {
                what.Add("chapter images");
            }

            if (what.Count > 0)
            {
                yield return new Finding("warning", $"The on-demand library {name} makes {string.Join(" and ", what)}, streaming every title from your TV service to do it.", $"Dashboard > Libraries > {name} > Manage library: untick {string.Join(" and ", what)} (they use your TV service's streams and can get an account flagged).");
            }
        }

        if (list.Count > 0 && introSkipper)
        {
            yield return new Finding("warning", "Intro Skipper may analyse the on-demand libraries, streaming every episode from your TV service.", "Dashboard > Plugins > Intro Skipper: leave the on-demand libraries out of its libraries to analyse.");
        }
    }

    public static IEnumerable<Finding> LiveTv(LiveTvLook tv)
    {
        const string Guide = " (docs/LIVE-TV-SETUP.md in Stingray's repository walks through it)";
        if (tv.Tuners.Count == 0)
        {
            yield break;
        }

        if (tv.GuideProviders == 0)
        {
            yield return new Finding("problem", "Live TV has tuners but no guide.", "Dashboard > Live TV > TV Guide Data Providers: add your XMLTV guide (Dispatcharr's EPG output, or Schedules Direct), then Refresh Guide." + Guide);
        }

        if (tv.Channels == 0)
        {
            yield return new Finding("problem", "Live TV has tuners but no channels.", "Check the tuner's address (Dashboard > Live TV), and that its line-up in Dispatcharr has channels with streams." + Guide);
            yield break;
        }

        if (tv.GuideProviders > 0 && tv.ChannelsWithoutGuide * 5 > tv.Channels)
        {
            yield return new Finding("warning", $"{tv.ChannelsWithoutGuide} of {tv.Channels} channels have nothing in the guide for the next day.", "Give those channels guide data in Dispatcharr (Stream-Mapparr or Lineuparr can match it), check each channel's guide mapping in Dashboard > Live TV, then Refresh Guide.");
        }

        if (tv.DuplicateNames.Count > 0)
        {
            var some = string.Join(", ", tv.DuplicateNames.Take(4).Select(d => $"{d.Name} ({d.Count})"));
            yield return new Finding("warning", $"{tv.DuplicateNames.Count} channel name(s) appear more than once: {some}.", "Usually one channel per stream from the provider. In Dispatcharr, Stream-Mapparr (or Lineuparr, for a real provider's line-up) puts all of a station's streams on one channel, keeping East and West apart.");
        }

        if (tv.ChannelsWithoutLogo * 5 > tv.Channels)
        {
            yield return new Finding("warning", $"{tv.ChannelsWithoutLogo} of {tv.Channels} channels have no logo.", "In Dispatcharr, a logo plugin (Logo Finder) or Lineuparr fills them in; Refresh Guide in Jellyfin afterwards.");
        }

        if (tv.Tuners.Count > 1 && tv.Tuners.All(t => t.Tags == 0))
        {
            yield return new Finding("warning", $"{tv.Tuners.Count} tuners, but none gives its channels tags.", "Live TV tab > Channel tags: name each tuner's group (for example Locals, Sports, Adult). People can then filter and hide groups in Stingray, and Jellyfin's parental control can block a tag per account.");
        }

        foreach (var name in tv.EverySeries.Take(3))
        {
            yield return new Finding("warning", $"The series recording \"{name}\" records every airing, even episodes you have.", "In Stingray: DVR > Series > the series > What to record > Episodes I don't have.");
        }

        if (tv.SkippingSeries > 0 && !tv.GuardOn)
        {
            yield return new Finding("warning", "The episode guard is off, so series recordings may record every repeat.", "Live TV tab > Series recordings: tick Record each episode once.");
        }
    }

    public static IEnumerable<Finding> Events(IReadOnlyList<HealthEvent> day)
    {
        foreach (var group in day.Where(e => e.Kind == "encoder").GroupBy(e => e.Subject))
        {
            yield return new Finding("warning", $"The {group.Key.ToUpperInvariant()} encoder didn't start {group.Count()} time(s) today, so Stingray encoded on the CPU.", "Check Dashboard > Playback > Transcoding, and that the GPU is passed through to Jellyfin (for Docker, the device and driver). Jellyfin's log has ffmpeg's message.");
        }

        foreach (var group in day.Where(e => e.Kind == "repair").GroupBy(e => e.Subject).Where(g => g.Count() >= 3))
        {
            yield return new Finding("warning", $"{group.Key}'s copy was repaired {group.Count()} times today.", "Its feed keeps failing or switching to a backup. Check the channel's sources in Dispatcharr (or your TV service).");
        }

        foreach (var group in day.Where(e => e.Kind == "failover").GroupBy(e => e.Subject).Where(g => g.Count() >= 2))
        {
            yield return new Finding("warning", $"{group.Key} switched to a backup feed {group.Count()} time(s) today, its main source having died.", "Reorder or replace this channel's sources in Dispatcharr (or your TV service) so a reliable feed is first.");
        }
    }

    public static IEnumerable<Finding> Crashes(IReadOnlyList<CrashReport> week)
    {
        foreach (var group in week.GroupBy(c => c.Device))
        {
            var newest = group.Max(c => c.At);
            yield return new Finding("warning", $"Stingray crashed {group.Count()} time(s) this week on {group.Key} (last {newest:yyyy-MM-dd HH:mm}, Stingray {group.First().AppVersion}).", "Jellyfin's log (Dashboard > Logs) has each crash under \"Stingray crashed on\". Updating the TV may fix it; if not, the log is what a bug report needs.");
        }
    }

    /// <summary>
    /// Skip Intro and Skip Credits need media segments. A TV library whose latest episodes have none gets a finding:
    /// no provider installed, or one installed but not producing markers for this library.
    /// </summary>
    /// <param name="library">The library's name.</param>
    /// <param name="sampled">How many recent episodes were looked at.</param>
    /// <param name="marked">How many of them have segments.</param>
    /// <param name="providers">How many segment providers Jellyfin has for them.</param>
    /// <returns>A finding, or null when markers are there (or too few episodes to tell).</returns>
    public static Finding? SkipIntro(string library, int sampled, int marked, int providers)
    {
        if (sampled < 5 || marked > 0)
        {
            return null;
        }

        return providers == 0
            ? new Finding("warning", $"Skip Intro won't show for \"{library}\": no intro or credits markers, and no segment provider is installed.", "Install a media segment provider such as the Intro Skipper plugin (Dashboard > Plugins > Catalog), enable it for this library (Dashboard > Libraries > the library > Media segment providers) and let it scan.")
            : new Finding("warning", $"Skip Intro won't show for \"{library}\": none of its {sampled} newest episodes has intro or credits markers.", "Enable the segment provider for this library (Dashboard > Libraries > the library > Media segment providers), then run its scan from Dashboard > Scheduled Tasks.");
    }

    /// <summary>The plugin's folder tells whether Jellyfin manages it (catalogue: "Stingray Server_0.21.4.0").</summary>
    /// <param name="folderName">The plugin folder's name.</param>
    /// <returns>A finding, or null when it came from the catalogue.</returns>
    public static Finding? InstalledByHand(string folderName) =>
        folderName.StartsWith("Stingray Server_", StringComparison.Ordinal)
            ? null
            : new Finding("warning", "Stingray Server was installed by hand, so Jellyfin won't update it.", "Add the repository https://raw.githubusercontent.com/sudoicezen/stingray/stingray/manifest.json under Dashboard > Plugins > Repositories, stop Jellyfin, delete this plugin's folder, start Jellyfin and install Stingray Server from the Catalog. Settings are kept.");
}
