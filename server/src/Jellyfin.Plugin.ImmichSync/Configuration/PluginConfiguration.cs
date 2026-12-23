using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.ImmichSync.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets the Immich album share links, as copied from Immich.</summary>
    public string[] ShareLinks { get; set; } = [];

    /// <summary>Gets or sets the address used to reach Immich. Empty means the address in each link.</summary>
    public string ImmichUrl { get; set; } = string.Empty;

    public bool SyncVideos { get; set; } = true;

    /// <summary>Gets or sets the address written into .strm files. Empty means loopback.</summary>
    public string JellyfinUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the key that signs video links. Generated on first start.</summary>
    public string StreamSecret { get; set; } = string.Empty;

    /// <summary>Gets or sets how many minutes of each Multiview channel are kept, for pause, rewind and recording.</summary>
    public int MultiviewBufferMinutes { get; set; } = 30;

    /// <summary>Gets or sets whether Multiview copies each channel's video as it is (light on the server) instead of re-encoding it.</summary>
    public bool MultiviewCopyVideo { get; set; } = true;
}
