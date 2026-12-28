using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Updates;

/// <summary>The newest Stingray release known: the app's version and download, and the server plugin's version.</summary>
public sealed record LatestRelease(Version App, Version? Server, string Url, string? AppZipUrl, DateTimeOffset CheckedAt);

/// <summary>A Stingray app zip the server owner dropped into the server's app folder.</summary>
public sealed record DroppedApp(Version Version, string Path, DateTimeOffset Modified);

/// <summary>
/// Tells the server owner when Stingray has a newer release: checks GitHub once a day (can be turned off), and reads a
/// stingray.zip dropped into plugins/configurations/Stingray/app/ (for servers that shouldn't reach GitHub).
/// </summary>
public sealed class UpdateService(IApplicationPaths paths, IHttpClientFactory httpClientFactory, ILogger<UpdateService> logger) : BackgroundService
{
    public const string Repository = "sudoicezen/stingray";

    public LatestRelease? Latest { get; private set; }

    /// <summary>Gets when the service started (the first check runs a minute later).</summary>
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    public string AppFolder => Path.Combine(paths.PluginConfigurationsPath, "Stingray", "app");

    /// <summary>The newest stingray*.zip in the app folder, by the version in its manifest.</summary>
    /// <returns>The dropped app, or null.</returns>
    public DroppedApp? Dropped()
    {
        try
        {
            if (!Directory.Exists(AppFolder))
            {
                Directory.CreateDirectory(AppFolder);
                return null;
            }

            DroppedApp? best = null;
            foreach (var file in Directory.GetFiles(AppFolder, "*.zip"))
            {
                using var zip = ZipFile.OpenRead(file);
                var entry = zip.GetEntry("manifest");
                if (entry is null)
                {
                    continue;
                }

                using var reader = new StreamReader(entry.Open());
                if (ReleaseInfo.FromManifest(reader.ReadToEnd()) is { } version && (best is null || version > best.Version))
                {
                    best = new DroppedApp(version, file, File.GetLastWriteTimeUtc(file));
                }
            }

            return best;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not read the Stingray app folder {Folder}: {Message}", AppFolder, ex.Message);
            return null;
        }
    }

    /// <summary>Asks GitHub for the newest release now.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The newest release, or null when GitHub couldn't be asked.</returns>
    public async Task<LatestRelease?> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            var client = httpClientFactory.CreateClient(NamedClient.Default);
            client.Timeout = TimeSpan.FromSeconds(20);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases?per_page=10");
            request.Headers.UserAgent.ParseAdd("Stingray-Server");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken).ConfigureAwait(false);

            LatestRelease? latest = null;
            Version? server = null;
            foreach (var release in json.RootElement.EnumerateArray())
            {
                if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean())
                {
                    continue;
                }

                var notes = release.TryGetProperty("body", out var body) ? body.GetString() : null;
                // The newest release that names a server version (an app-only release leaves the server as it was)
                server ??= ReleaseInfo.ServerFromNotes(notes);
                if (latest is null && ReleaseInfo.FromTag(release.GetProperty("tag_name").GetString()) is { } app)
                {
                    var zip = release.GetProperty("assets").EnumerateArray()
                        .Where(a => a.GetProperty("name").GetString() == "stingray.zip")
                        .Select(a => a.GetProperty("browser_download_url").GetString())
                        .FirstOrDefault();
                    latest = new LatestRelease(app, null, release.GetProperty("html_url").GetString() ?? string.Empty, zip, DateTimeOffset.UtcNow);
                }
            }

            if (latest is not null)
            {
                Latest = latest with { Server = server };
                logger.LogInformation("Stingray's newest release is {App} (Stingray Server {Server})", Latest.App, Latest.Server?.ToString() ?? "unchanged");
            }

            return Latest;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            logger.LogWarning("Could not check GitHub for a newer Stingray: {Message}", ex.Message);
            return null;
        }
    }

    /// <summary>The newest release, asking GitHub first when the server doesn't know it yet (just after a restart) or
    /// last asked more than 12 hours ago.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The newest release, or null when GitHub couldn't be asked.</returns>
    public async Task<LatestRelease?> FreshLatestAsync(CancellationToken cancellationToken)
    {
        if (Latest is { } l && DateTimeOffset.UtcNow - l.CheckedAt < TimeSpan.FromHours(12))
        {
            return l;
        }

        return await CheckAsync(cancellationToken).ConfigureAwait(false) ?? Latest;
    }

    /// <summary>The app zip to install: a dropped one when it's at least as new as GitHub's, else GitHub's.</summary>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The zip's bytes and version, or null.</returns>
    public async Task<(byte[] Zip, Version Version, string From)?> AppZipAsync(CancellationToken cancellationToken)
    {
        // TVs updating themselves all ask for the same zip: keep the last one GitHub gave
        if (_cached is { } c && (Latest is null || c.Version >= Latest.App) && (Dropped() is not { } d || c.Version >= d.Version))
        {
            return c;
        }

        var result = await FetchAppZipAsync(cancellationToken).ConfigureAwait(false);
        if (result is { From: "GitHub" })
        {
            _cached = result;
        }

        return result;
    }

    private (byte[] Zip, Version Version, string From)? _cached;

    /// <summary>The newest Stingray the server can hand out (GitHub's, or a dropped one), or null.</summary>
    /// <returns>The version.</returns>
    public Version? NewestApp() => new[] { Latest?.App, Dropped()?.Version }.Where(v => v is not null).Max();

    private async Task<(byte[] Zip, Version Version, string From)?> FetchAppZipAsync(CancellationToken cancellationToken)
    {
        var dropped = Dropped();
        var latest = Latest ?? await CheckAsync(cancellationToken).ConfigureAwait(false);
        if (dropped is not null && (latest?.AppZipUrl is null || dropped.Version >= latest.App))
        {
            return (await File.ReadAllBytesAsync(dropped.Path, cancellationToken).ConfigureAwait(false), dropped.Version, "the app folder");
        }

        if (latest?.AppZipUrl is not { } url)
        {
            return null;
        }

        var client = httpClientFactory.CreateClient(NamedClient.Default);
        client.Timeout = TimeSpan.FromMinutes(2);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("Stingray-Server");
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false), latest.App, "GitHub");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                if (Plugin.Instance?.Configuration.UpdateCheckEnabled != false)
                {
                    await CheckAsync(stoppingToken).ConfigureAwait(false);
                }

                await Task.Delay(TimeSpan.FromHours(24), stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
