using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.ImmichSync.Diagnostics;

namespace Jellyfin.Plugin.ImmichSync.Doctor;

/// <summary>Something the doctor check found: "problem" (something doesn't work), "warning" (worth a look) or "ok".</summary>
public sealed record Finding(string Level, string Title, string Fix);

/// <summary>What one Roku looks like to the server.</summary>
public sealed record RokuLook(string Ip, string Name, bool Answers, string ControlMode, bool DeveloperMode, Version? Stingray);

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
