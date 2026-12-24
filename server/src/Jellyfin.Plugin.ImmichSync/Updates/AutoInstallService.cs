using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Rokus;
using MediaBrowser.Controller.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Updates;

/// <summary>
/// Installs a newer Stingray on the house's Rokus by itself, at night, on TVs that are idle: once the server owner has
/// turned it on and saved the Roku developer password. Only Rokus that already have Stingray are updated, and each
/// at most once a night (so a TV that refuses isn't tried over and over).
/// </summary>
public sealed class AutoInstallService(
    UpdateService updates,
    RokuEcp ecp,
    RokuInstaller installer,
    DevPasswordStore passwords,
    ISessionManager sessions,
    ILogger<AutoInstallService> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<string, DateOnly> _tried = new();

    /// <summary>Gets what the last automatic install on each Roku did, for the settings page.</summary>
    public ConcurrentDictionary<string, string> LastResult { get; } = new();

    /// <summary>Whether a time falls in the nightly window, which starts at an hour and lasts three hours (it may pass midnight).</summary>
    /// <param name="now">The time.</param>
    /// <param name="startHour">The hour the window starts, 0 to 23.</param>
    /// <returns>True inside the window.</returns>
    public static bool InWindow(DateTime now, int startHour)
    {
        var start = Math.Clamp(startHour, 0, 23);
        var hoursIn = (now.Hour - start + 24) % 24;
        return hoursIn < 3;
    }

    /// <summary>Whether a Roku's media player state means nobody is watching.</summary>
    /// <param name="state">The state from the Roku.</param>
    /// <returns>True when idle.</returns>
    public static bool IsIdle(string? state) => state is not ("play" or "buffer" or "pause" or "open" or "startup");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RunOnceAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Automatic Stingray update failed");
                }

                await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration;
        if (config?.AutoInstallApp != true || !InWindow(DateTime.Now, config.AutoInstallHour) || !passwords.HasSaved)
        {
            return;
        }

        var newest = new[] { updates.Latest?.App, updates.Dropped()?.Version }.Where(v => v is not null).Max();
        if (newest is null)
        {
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Now);
        (byte[] Zip, Version Version, string From)? app = null;
        foreach (var roku in RokuDirectory.Known(sessions))
        {
            if (_tried.TryGetValue(roku.Ip, out var day) && day == today)
            {
                continue;
            }

            // Only TVs that already have Stingray, are behind, and aren't being watched
            var installed = ReleaseInfo.Parse(await ecp.DevAppVersionAsync(roku.Ip, cancellationToken).ConfigureAwait(false));
            if (!ReleaseInfo.IsNewer(installed, newest) || !IsIdle(await ecp.PlayerStateAsync(roku.Ip, cancellationToken).ConfigureAwait(false)))
            {
                continue;
            }

            _tried[roku.Ip] = today;
            app ??= await updates.AppZipAsync(cancellationToken).ConfigureAwait(false);
            if (app is not { } got || passwords.Load() is not { } password)
            {
                return;
            }

            var result = await installer.InstallAsync(roku.Ip, got.Zip, password, cancellationToken).ConfigureAwait(false);
            LastResult[roku.Ip] = $"{DateTime.Now:yyyy-MM-dd HH:mm}: {got.Version.ToString(3)} {result.Message}";
            logger.LogInformation("Automatic Stingray update on {Roku} ({Ip}): {Installed} -> {Version}: {Message}", roku.Name, roku.Ip, installed, got.Version.ToString(3), result.Message);
        }
    }
}
