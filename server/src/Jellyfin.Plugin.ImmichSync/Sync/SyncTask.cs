using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.ImmichSync.Sync;

public class SyncTask(AlbumSyncService syncService) : IScheduledTask
{
    public string Name => "Sync Immich albums";

    public string Key => "ImmichSyncAlbums";

    public string Description => "Copies previews and video links for the linked Immich albums.";

    public string Category => "Immich Sync";

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) =>
        syncService.SyncAsync(progress, cancellationToken);

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(6).Ticks }
    ];
}
