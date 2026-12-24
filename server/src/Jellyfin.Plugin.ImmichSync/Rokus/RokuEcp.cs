using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using MediaBrowser.Common.Net;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Rokus;

/// <summary>An app on a Roku: id ("12", "dev", "tvinput.hdmi1"), type ("appl" or "tvin") and name.</summary>
public sealed record RokuApp(string Id, string Type, string Name);

/// <summary>What a Roku is showing: an app, or its home screen (Id empty), and whether its screen is on.</summary>
public sealed record RokuState(string Id, string Name, bool Home, bool Screensaver, string PowerMode);

/// <summary>
/// Roku's External Control Protocol (port 8060), used from the server: a Roku app can't send it to its own device, so
/// Stingray Server lists a TV's apps, fetches their icons and opens them. The Roku must allow control from the
/// network (Settings > System > Advanced system settings > Control by mobile apps: Permissive or Enabled).
/// </summary>
public sealed class RokuEcp(IHttpClientFactory httpClientFactory, ILogger<RokuEcp> logger)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(4);

    public static bool IsAddress(string? text) => System.Net.IPAddress.TryParse(text, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;

    public async Task<List<RokuApp>> AppsAsync(string ip, CancellationToken cancellationToken)
    {
        var xml = await GetXmlAsync(ip, "query/apps", cancellationToken).ConfigureAwait(false);
        return xml?.Root?.Elements("app")
            .Select(a => new RokuApp((string?)a.Attribute("id") ?? string.Empty, (string?)a.Attribute("type") ?? string.Empty, a.Value.Trim()))
            .Where(a => a.Id.Length > 0)
            .ToList() ?? [];
    }

    public async Task<RokuState?> StateAsync(string ip, CancellationToken cancellationToken)
    {
        var active = await GetXmlAsync(ip, "query/active-app", cancellationToken).ConfigureAwait(false);
        if (active?.Root is null)
        {
            return null;
        }

        var app = active.Root.Element("app");
        var id = (string?)app?.Attribute("id") ?? string.Empty;
        var name = app?.Value.Trim() ?? string.Empty;
        var power = "PowerOn";
        var info = await GetXmlAsync(ip, "query/device-info", cancellationToken).ConfigureAwait(false);
        if (info?.Root?.Element("power-mode")?.Value is { Length: > 0 } mode)
        {
            power = mode;
        }

        // The home screen: <app id="562859" type="home" ui-location="home">Roku Dynamic Menu</app> (no app at all on older Rokus)
        var home = id.Length == 0
            || string.Equals((string?)app?.Attribute("type"), "home", StringComparison.OrdinalIgnoreCase)
            || string.Equals((string?)app?.Attribute("ui-location"), "home", StringComparison.OrdinalIgnoreCase);
        return new RokuState(home ? string.Empty : id, name, home, active.Root.Element("screensaver") is not null, power);
    }

    /// <summary>The version of the sideloaded app ("dev") on a Roku, or null when there is none.</summary>
    public async Task<string?> DevAppVersionAsync(string ip, CancellationToken cancellationToken)
    {
        var xml = await GetXmlAsync(ip, "query/apps", cancellationToken).ConfigureAwait(false);
        return xml?.Root?.Elements("app").Where(a => (string?)a.Attribute("id") == "dev").Select(a => (string?)a.Attribute("version")).FirstOrDefault();
    }

    /// <summary>A Roku's "Control by mobile apps" setting: permissive, enabled, limited or disabled (empty when unknown).</summary>
    public async Task<string> ControlModeAsync(string ip, CancellationToken cancellationToken)
    {
        var info = await GetXmlAsync(ip, "query/device-info", cancellationToken).ConfigureAwait(false);
        return info?.Root?.Element("ecp-setting-mode")?.Value?.Trim().ToLowerInvariant() ?? string.Empty;
    }

    /// <summary>Whether an address is a Roku: its name and whether it's in developer mode, or null.</summary>
    public async Task<(string Name, bool DeveloperMode)?> IdentifyAsync(string ip, CancellationToken cancellationToken)
    {
        var info = await GetXmlAsync(ip, "query/device-info", cancellationToken).ConfigureAwait(false);
        if (info?.Root is not { } root || root.Name.LocalName != "device-info")
        {
            return null;
        }

        var name = root.Element("user-device-name")?.Value is { Length: > 0 } n ? n : root.Element("friendly-device-name")?.Value ?? root.Element("model-name")?.Value ?? "Roku";
        return (name, string.Equals(root.Element("developer-enabled")?.Value, "true", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The media player's state on a Roku ("play", "pause", "buffer", "close", "stop"...), or null.</summary>
    public async Task<string?> PlayerStateAsync(string ip, CancellationToken cancellationToken)
    {
        var xml = await GetXmlAsync(ip, "query/media-player", cancellationToken).ConfigureAwait(false);
        return (string?)xml?.Root?.Attribute("state");
    }

    /// <summary>Presses a remote button on a Roku (Up, Down, Left, Right, Select, Back, Home, Play, Rev, Fwd, InstantReplay, Info, VolumeUp...).</summary>
    public async Task<bool> KeyAsync(string ip, string key, CancellationToken cancellationToken)
    {
        try
        {
            using var content = new StringContent(string.Empty);
            using var response = await Client().PostAsync($"http://{ip}:8060/keypress/{Uri.EscapeDataString(key)}", content, cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    public async Task<string?> NameAsync(string ip, CancellationToken cancellationToken)
    {
        var info = await GetXmlAsync(ip, "query/device-info", cancellationToken).ConfigureAwait(false);
        return info?.Root?.Element("user-device-name")?.Value ?? info?.Root?.Element("friendly-device-name")?.Value;
    }

    public async Task<(byte[] Bytes, string Type)?> IconAsync(string ip, string appId, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await Client().GetAsync($"http://{ip}:8060/query/icon/{Uri.EscapeDataString(appId)}", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            return (bytes, response.Content.Headers.ContentType?.MediaType ?? "image/png");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    public async Task<bool> LaunchAsync(string ip, string appId, CancellationToken cancellationToken)
    {
        try
        {
            using var content = new StringContent(string.Empty);
            // A Roku answers a launch once the app has started, which can take several seconds
            var client = httpClientFactory.CreateClient(NamedClient.Default);
            client.Timeout = TimeSpan.FromSeconds(20);
            using var response = await client.PostAsync($"http://{ip}:8060/launch/{Uri.EscapeDataString(appId)}", content, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Roku {Ip} refused to open {App}: {Status}", ip, appId, (int)response.StatusCode);
            }

            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Roku {Ip} didn't answer: {Error}", ip, ex.Message);
            return false;
        }
    }

    private async Task<XDocument?> GetXmlAsync(string ip, string path, CancellationToken cancellationToken)
    {
        try
        {
            var text = await Client().GetStringAsync($"http://{ip}:8060/{path}", cancellationToken).ConfigureAwait(false);
            return XDocument.Parse(text);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Xml.XmlException)
        {
            return null;
        }
    }

    private HttpClient Client()
    {
        var client = httpClientFactory.CreateClient(NamedClient.Default);
        client.Timeout = Timeout;
        return client;
    }
}
