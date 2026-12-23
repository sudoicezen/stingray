using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Rokus;

/// <summary>
/// Stingray as the home screen. For each Roku ticked in the settings, every few seconds: when the Roku shows its own
/// home screen (after being turned on, or after leaving Netflix or any other app), Stingray is opened again. When the
/// person goes to the Roku home screen from Stingray on purpose, it's left alone for the grace time, so Roku's own
/// settings stay reachable. TV inputs (HDMI and so on) and screensavers are never touched.
/// </summary>
public sealed class HomeScreenService(RokuEcp ecp, ILogger<HomeScreenService> logger) : BackgroundService
{
    private sealed class Watch
    {
        public string? LastApp { get; set; }

        public bool LastHome { get; set; }

        public string LastPower { get; set; } = "PowerOn";

        public DateTimeOffset LeaveAloneUntil { get; set; }

        public int HomeCount { get; set; }

        public DateTimeOffset LastLaunch { get; set; }
    }

    private readonly ConcurrentDictionary<string, Watch> _watches = new();

    /// <summary>What happened to a Roku, for the settings page: "Stingray opened at 4:12 pm" and so on.</summary>
    public ConcurrentDictionary<string, string> LastAction { get; } = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var config = Plugin.Instance?.Configuration;
            if (config is { HomeScreenEnabled: true })
            {
                var rokus = config.HomeScreenRokus.Where(RokuEcp.IsAddress).Distinct().ToList();
                await Task.WhenAll(rokus.Select(ip => CheckAsync(ip, config.HomeScreenAppId, TimeSpan.FromMinutes(Math.Clamp(config.HomeScreenGraceMinutes, 0, 240)), stoppingToken))).ConfigureAwait(false);
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken).ConfigureAwait(false);
            }
            catch (TaskCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Whether Stingray should be opened now; updates what was seen. Pure, so it can be tested.</summary>
    public static bool Decide(
        string stingrayId, bool home, bool screensaver, string appId, bool isInput, string power, DateTimeOffset now, TimeSpan grace,
        ref string? lastApp, ref bool lastHome, ref string lastPower, ref DateTimeOffset leaveAloneUntil, ref int homeCount)
    {
        var turnedOn = power == "PowerOn" && lastPower != "PowerOn";
        var firstLook = lastApp is null && !lastHome;
        if (home && !lastHome)
        {
            // Pressed Home in Stingray: the person wants the Roku home screen for a while
            leaveAloneUntil = lastApp == stingrayId ? now + grace : now;
            if (firstLook)
            {
                leaveAloneUntil = now + grace;
            }
        }

        if (turnedOn)
        {
            leaveAloneUntil = now;
        }

        lastPower = power;
        lastHome = home;
        if (!home)
        {
            lastApp = appId;
            homeCount = 0;
            return false;
        }

        // Two looks in a row on the home screen (so a passing moment while switching apps doesn't count), screen on
        homeCount++;
        return !screensaver && !isInput && power == "PowerOn" && homeCount >= 2 && now >= leaveAloneUntil;
    }

    private async Task CheckAsync(string ip, string stingrayId, TimeSpan grace, CancellationToken cancellationToken)
    {
        var state = await ecp.StateAsync(ip, cancellationToken).ConfigureAwait(false);
        if (state is null)
        {
            return;
        }

        var watch = _watches.GetOrAdd(ip, _ => new Watch());
        string? lastApp = watch.LastApp;
        bool lastHome = watch.LastHome;
        string lastPower = watch.LastPower;
        var leaveAlone = watch.LeaveAloneUntil;
        int homeCount = watch.HomeCount;
        var now = DateTimeOffset.UtcNow;
        var open = Decide(stingrayId, state.Home, state.Screensaver, state.Id, state.Id.StartsWith("tvinput", StringComparison.Ordinal), state.PowerMode, now, grace,
            ref lastApp, ref lastHome, ref lastPower, ref leaveAlone, ref homeCount);
        watch.LastApp = lastApp;
        watch.LastHome = lastHome;
        watch.LastPower = lastPower;
        watch.LeaveAloneUntil = leaveAlone;
        watch.HomeCount = homeCount;

        // Never more than once every 20 seconds, whatever happens
        if (open && now - watch.LastLaunch > TimeSpan.FromSeconds(20))
        {
            watch.LastLaunch = now;
            if (await ecp.LaunchAsync(ip, stingrayId, cancellationToken).ConfigureAwait(false))
            {
                logger.LogInformation("Opened Stingray on the Roku at {Ip} (it was on the Roku home screen)", ip);
                LastAction[ip] = $"Stingray opened at {DateTimeOffset.Now:t}";
            }
        }
    }
}
