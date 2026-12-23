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

    /// <summary>Gets or sets a value indicating whether Stingray TVs share live channels through Stingray Server.</summary>
    public bool LiveSharedChannels { get; set; } = true;

    /// <summary>Gets or sets how long a live channel stays open after its last viewer leaves (a TV may ask for its own time).</summary>
    public int LiveKeepOpenMinutes { get; set; } = 5;

    /// <summary>Gets or sets the most channels kept open while nobody watches them.</summary>
    public int LiveMaxIdleChannels { get; set; } = 4;

    /// <summary>Gets or sets a value indicating whether viewers may take over a stream when all are in use.</summary>
    public bool TakeoverEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether streams administrators are watching are never taken over.</summary>
    public bool TakeoverProtectAdmins { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether other apps' streams may be stopped through Dispatcharr (never an administrator's).</summary>
    public bool TakeoverOtherApps { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Stingray asks before taking a stream over.</summary>
    public bool TakeoverConfirm { get; set; } = true;

    /// <summary>Gets or sets Dispatcharr's address (optional), e.g. http://host:9191.</summary>
    public string DispatcharrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets a Dispatcharr administrator's API key.</summary>
    public string DispatcharrApiKey { get; set; } = string.Empty;

    /// <summary>Gets or sets Seerr's address (optional), e.g. http://host:5055 or a container name.</summary>
    public string SeerrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets Seerr's API key (Seerr: Settings > General).</summary>
    public string SeerrApiKey { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether TVs tell people when something they requested has arrived (or was declined).</summary>
    public bool SeerrNotifyReady { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether TVs tell those who approve requests about new ones.</summary>
    public bool SeerrNotifyNewRequests { get; set; } = true;

    /// <summary>Gets or sets how often (seconds) TVs ask for notices; at least 30.</summary>
    public int SeerrNoticeSeconds { get; set; } = 120;

    /// <summary>Gets or sets a value indicating whether TVs show an "On This Day" row of photos from the shared albums.</summary>
    public bool OnThisDayEnabled { get; set; } = true;

    /// <summary>Gets or sets how many days either side of the date count as "this day" (0 to 7).</summary>
    public int OnThisDayDays { get; set; } = 0;

    /// <summary>Gets or sets the most photos in the row.</summary>
    public int OnThisDayMax { get; set; } = 60;

    /// <summary>Gets or sets a value indicating whether TVs offer the phone remote.</summary>
    public bool RemoteEnabled { get; set; } = true;

    /// <summary>Gets or sets how many hours a phone stays paired with a TV (1 to 168).</summary>
    public int RemoteHours { get; set; } = 12;
}
