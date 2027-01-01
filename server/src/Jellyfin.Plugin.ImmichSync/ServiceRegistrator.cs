using Jellyfin.Plugin.ImmichSync.Immich;
using Jellyfin.Plugin.ImmichSync.Live;
using Jellyfin.Plugin.ImmichSync.Multiview;
using Jellyfin.Plugin.ImmichSync.Sync;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.ImmichSync;

public class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<ImmichClient>();
        serviceCollection.AddSingleton<AlbumSyncService>();
        serviceCollection.AddSingleton<MultiviewService>();
        serviceCollection.AddSingleton<DispatcharrClient>();
        serviceCollection.AddSingleton<Seerr.SeerrClient>();
        serviceCollection.AddSingleton<Seerr.SeerrNotices>();
        serviceCollection.AddSingleton<Wizarr.WizarrClient>();
        serviceCollection.AddScoped<MediaBrowser.Controller.Events.IEventConsumer<Jellyfin.Data.Events.Users.UserCreatedEventArgs>, Wizarr.NewAccountDefaults>();
        serviceCollection.AddSingleton<Remote.RemoteService>();
        serviceCollection.AddSingleton<Live.ReminderService>();
        serviceCollection.AddSingleton<Live.EspnScores>();
        serviceCollection.AddSingleton<Multiview.PresetService>();
        serviceCollection.AddSingleton<Playback.TrackPrefService>();
        serviceCollection.AddSingleton<Playback.UserPrefService>();
        serviceCollection.AddSingleton<Doctor.CrashReportService>();
        serviceCollection.AddSingleton<Rokus.RokuEcp>();
        serviceCollection.AddSingleton<Rokus.RokuInstaller>();
        serviceCollection.AddSingleton<Rokus.RokuScanner>();
        serviceCollection.AddSingleton<Rokus.DevPasswordStore>();
        serviceCollection.AddSingleton<Updates.UpdateService>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<Updates.UpdateService>());
        serviceCollection.AddSingleton<Updates.AutoInstallService>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<Updates.AutoInstallService>());
        serviceCollection.AddSingleton<Rokus.HomeScreenService>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<Rokus.HomeScreenService>());
        serviceCollection.AddHostedService<DispatcharrCheck>();
        serviceCollection.AddHostedService<Web.WebThemeBranding>();
        serviceCollection.AddSingleton<MediaBrowser.Controller.MediaSegments.IMediaSegmentProvider, Segments.ComskipSegmentProvider>();
        serviceCollection.AddSingleton<ChannelTagger>();
        // Jellyfin's stream addresses need a valid sign-in (Security/StreamGuard.cs)
        serviceCollection.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, Security.StreamGuardStartupFilter>();
        serviceCollection.AddSingleton<OnDemandLibraries>();
        serviceCollection.AddSingleton<TeamRecorder>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<TeamRecorder>());
        serviceCollection.AddSingleton<NightPlan>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<NightPlan>());
        serviceCollection.AddSingleton<ControlRoom>();
        serviceCollection.AddSingleton<WatcherAlerts>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<WatcherAlerts>());
        serviceCollection.AddSingleton<WishlistRecorder>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<WishlistRecorder>());
        serviceCollection.AddSingleton<OnDemandHealth>();
        serviceCollection.AddSingleton<EpisodeArrivals>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<EpisodeArrivals>());
        serviceCollection.AddSingleton<SafeRestart>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<SafeRestart>());
        serviceCollection.AddSingleton<EpisodeGuard>();
        serviceCollection.AddSingleton<EpisodeLookup>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<EpisodeGuard>());
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<ChannelTagger>());
        serviceCollection.AddSingleton<ChannelPool>();
        serviceCollection.AddSingleton<LibraryAdd.ArrClient>();
        serviceCollection.AddSingleton<LibraryAdd.ProviderDownloads>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<LibraryAdd.ProviderDownloads>());
        serviceCollection.AddSingleton<GuideRefresher>();
        serviceCollection.AddSingleton<GuideCheck>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<GuideRefresher>());
        serviceCollection.AddSingleton<LocalChannels>();
        serviceCollection.AddSingleton<LocalUpkeep>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<LocalUpkeep>());
        serviceCollection.AddSingleton<TeamStations>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<TeamStations>());
        serviceCollection.AddSingleton<StreamTakeover>();
        serviceCollection.AddSingleton<LiveMultiviewService>();
        serviceCollection.AddSingleton<Stations.StationService>();
        serviceCollection.AddSingleton<Stations.StationStream>();
        // Stations stay out of search and recommendations, and can't be recorded (Security/StationGate.cs)
        serviceCollection.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, Security.StationGateStartupFilter>();
        serviceCollection.AddHostedService(provider => provider.GetRequiredService<Stations.StationService>());
    }
}
