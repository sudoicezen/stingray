using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.ImmichSync.Updates;

/// <summary>Reading versions from GitHub releases and from a Stingray app zip's manifest.</summary>
public static partial class ReleaseInfo
{
    /// <summary>The app version from a tag such as "v0.16.0", or null.</summary>
    /// <param name="tag">The tag.</param>
    /// <returns>A version, or null.</returns>
    public static Version? FromTag(string? tag) => Parse((tag ?? string.Empty).TrimStart('v', 'V'));

    /// <summary>The Stingray Server version named in release notes ("## 0.16.0 / Stingray Server 0.18.1"), or null.</summary>
    /// <param name="notes">The release notes.</param>
    /// <returns>A version, or null.</returns>
    public static Version? ServerFromNotes(string? notes)
    {
        var match = ServerVersion().Match(notes ?? string.Empty);
        return match.Success ? Parse(match.Groups[1].Value) : null;
    }

    /// <summary>The version in a Roku app manifest (major_version, minor_version, build_version), or null.</summary>
    /// <param name="manifest">The manifest's text.</param>
    /// <returns>A version, or null.</returns>
    public static Version? FromManifest(string? manifest)
    {
        int? Part(string name)
        {
            var match = Regex.Match(manifest ?? string.Empty, "^" + name + @"\s*=\s*(\d+)\s*$", RegexOptions.Multiline);
            return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
        }

        return Part("major_version") is { } major && Part("minor_version") is { } minor
            ? new Version(major, minor, Part("build_version") ?? 0)
            : null;
    }

    /// <summary>A version such as "0.16.0" or "0.18.1.0", compared on its first three parts.</summary>
    /// <param name="text">The text.</param>
    /// <returns>A version, or null.</returns>
    public static Version? Parse(string? text)
    {
        if (!Version.TryParse((text ?? string.Empty).Trim(), out var v))
        {
            return null;
        }

        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    /// <summary>Whether a newer version is out.</summary>
    /// <param name="installed">What is installed.</param>
    /// <param name="latest">The newest known.</param>
    /// <returns>True when latest is newer.</returns>
    public static bool IsNewer(Version? installed, Version? latest) => installed is not null && latest is not null && latest > installed;

    /// <summary>The file name the server keeps a Stingray for Android TV download under.</summary>
    /// <param name="version">Its version.</param>
    /// <returns>For example "stingray-androidtv-0.4.0.apk".</returns>
    public static string AndroidFileName(Version version) => $"stingray-androidtv-{version.ToString(3)}.apk";

    /// <summary>The version in a kept (or dropped) Android download's name, such as "stingray-androidtv-0.4.0.apk" or
    /// "stingray-androidtv-v0.4.0.apk", or null.</summary>
    /// <param name="fileName">The file name.</param>
    /// <returns>A version, or null.</returns>
    public static Version? FromAndroidFileName(string? fileName)
    {
        var match = AndroidFile().Match(fileName ?? string.Empty);
        return match.Success ? Parse(match.Groups[1].Value) : null;
    }

    [GeneratedRegex(@"Stingray Server (\d+\.\d+\.\d+)")]
    private static partial Regex ServerVersion();

    [GeneratedRegex(@"^stingray-androidtv-v?(\d+\.\d+\.\d+)\.apk$", RegexOptions.IgnoreCase)]
    private static partial Regex AndroidFile();
}
