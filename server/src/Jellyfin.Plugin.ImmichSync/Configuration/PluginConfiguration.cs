using System.Collections.Generic;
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

    /// <summary>Gets or sets a value indicating whether Multiview and picture in picture are only offered to devices on the home network.</summary>
    public bool MultiviewHomeOnly { get; set; }

    /// <summary>Gets or sets a value indicating whether Stingray Web (/Stingray/) is offered.</summary>
    public bool CompanionEnabled { get; set; } = true;

    /// <summary>Gets or sets whether Multiview copies each channel's video as it is (light on the server) instead of re-encoding it.</summary>
    public bool MultiviewCopyVideo { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Stingray TVs share live channels through Stingray Server.</summary>
    public bool LiveSharedChannels { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether TVs may show the guide's live mini-preview (hover a channel to watch it in a corner). Off here turns it off for everyone; each person also has their own switch.</summary>
    public bool GuidePreviewEnabled { get; set; } = true;

    /// <summary>Gets or sets how long a live channel stays open after its last viewer leaves (a TV may ask for its own time).</summary>
    public int LiveKeepOpenMinutes { get; set; } = 5;

    /// <summary>Gets or sets a value indicating whether a channel's copy is restarted when it stalls or loses frames (for example after the TV service fails over to a backup feed).</summary>
    public bool LiveRepairStreams { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether, when restarting a channel's copy keeps failing (its source is dead), the server asks the TV service to switch the channel to a backup feed.</summary>
    public bool LiveFailoverStreams { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the Sports screen shows live scores from ESPN's public scoreboard (public game data only; none of the user's data is sent).</summary>
    public bool EspnScoresEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the next channel is opened ahead of time for faster surfing (needs Dispatcharr and two free streams).</summary>
    public bool LivePrewarm { get; set; } = true;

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

    /// <summary>Gets or sets how many of the TV service's streams are kept for viewers on the home network (0: none).</summary>
    public int HomeReservedStreams { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether, when every stream is in use, someone at home takes an outside viewer's
    /// stream at once (they're told), instead of being offered a takeover.
    /// </summary>
    public bool HomeTakesOutsideStreams { get; set; }

    /// <summary>Gets or sets Dispatcharr's address (optional), e.g. http://host:9191.</summary>
    public string DispatcharrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets a Dispatcharr administrator's API key.</summary>
    public string DispatcharrApiKey { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether My Local Channels adds an area's stations to Dispatcharr (in the Locals line-up) when someone enters their ZIP code.</summary>
    public bool LocalsAddToDispatcharr { get; set; }

    /// <summary>Gets or sets a value indicating whether local stations nobody needs any more (no one's ZIP code or teams' home area covers them, nobody's favourite, nothing recorded on them) are removed from Dispatcharr by themselves, once a day. Off: only when the administrator presses Remove on the plugin page.</summary>
    public bool LocalsRemoveUnused { get; set; }

    /// <summary>Gets or sets a value indicating whether Jellyfin's guide is refreshed when Dispatcharr's guide sources or line-up change (at most every fifteen minutes), so new event names and channels show within minutes.</summary>
    public bool GuideFollowDispatcharr { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Stingray Server adds a webhook to Dispatcharr's Connect settings, so
    /// Dispatcharr tells it straight away when it has refreshed its guide or playlist.</summary>
    public bool DispatcharrPushChanges { get; set; }

    /// <summary>Gets or sets the secret Dispatcharr's webhook sends (made by Stingray Server).</summary>
    public string DispatcharrHookSecret { get; set; } = string.Empty;

    /// <summary>Gets or sets the address Dispatcharr reaches this server at (optional; worked out when empty), e.g. http://jellyfin:8096.</summary>
    public string DispatcharrReachesServerAt { get; set; } = string.Empty;

    /// <summary>Gets or sets the Dispatcharr line-up (channel profile and group) local stations are added to.</summary>
    public string LocalsLineup { get; set; } = "Locals";

    /// <summary>Gets or sets the first channel number for added local stations.</summary>
    public int LocalsStartNumber { get; set; } = 5000;

    /// <summary>Gets or sets a value indicating whether On Demand films and episodes can be added to the library (downloaded, then imported by Radarr/Sonarr). Off by default.</summary>
    public bool LibraryAddEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether Seerr requests still unfilled after <see cref="LibraryAddWaitHours"/> are filled from the TV service's on-demand catalogue. Off by default.</summary>
    public bool LibraryAddFromRequests { get; set; }

    /// <summary>Gets or sets how long a request waits for the usual sources before the on-demand catalogue fills it.</summary>
    public int LibraryAddWaitHours { get; set; } = 24;

    /// <summary>Gets or sets the drop folder as Jellyfin sees it (downloads go here before Radarr/Sonarr import them).</summary>
    public string LibraryAddFolder { get; set; } = string.Empty;

    /// <summary>Gets or sets the same drop folder as Radarr and Sonarr see it.</summary>
    public string LibraryAddFolderArr { get; set; } = string.Empty;

    /// <summary>Gets or sets Radarr's address, when not taken from Seerr.</summary>
    public string RadarrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets Radarr's API key, when not taken from Seerr.</summary>
    public string RadarrApiKey { get; set; } = string.Empty;

    /// <summary>Gets or sets Sonarr's address, when not taken from Seerr.</summary>
    public string SonarrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets Sonarr's API key, when not taken from Seerr.</summary>
    public string SonarrApiKey { get; set; } = string.Empty;

    /// <summary>Gets or sets Wizarr's address (optional), e.g. http://wizarr:5690 or a container name.</summary>
    public string WizarrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets a Wizarr API key (Wizarr: Settings > API keys).</summary>
    public string WizarrApiKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the address guests open Wizarr at, for invitation links (empty means <see cref="WizarrUrl"/>).</summary>
    public string WizarrPublicUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether people are told on their TVs and in Stingray Web when their Wizarr access is about to end. Off by default.</summary>
    public bool WizarrExpiryNotices { get; set; }

    /// <summary>Gets or sets how many days before access ends people are told.</summary>
    public int WizarrNoticeDays { get; set; } = 3;

    /// <summary>Gets or sets a value indicating whether new Jellyfin accounts (made by Wizarr or anyone) get the defaults below. Off by default.</summary>
    public bool NewAccountDefaults { get; set; }

    /// <summary>Gets or sets a value indicating whether new accounts are blocked from adult channels (Jellyfin's Adult tag).</summary>
    public bool NewAccountBlockAdult { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether new accounts start with Watching Now sharing on.</summary>
    public bool NewAccountShareWatching { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether new accounts may use Live TV.</summary>
    public bool NewAccountLiveTv { get; set; } = true;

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

    /// <summary>Gets or sets the address phones use to reach this server (for example the proxy's https address); empty means the address the TV uses.</summary>
    public string RemotePhoneUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether TVs remember audio and subtitle languages per show (on the server, for every TV).</summary>
    public bool TrackPrefsEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Jellyfin's web app gets the Stingray look (one line in its Custom CSS).</summary>
    public bool WebThemeEnabled { get; set; }

    /// <summary>Gets or sets the web theme, one of the Roku app's (estuary, ocean, ember, forest, midnight, nord, twilight, sakura, gold, crimson, contrast, classic, custom).</summary>
    public string WebTheme { get; set; } = "estuary";

    /// <summary>Gets or sets the accent colour for the custom web theme, e.g. #12A6DC.</summary>
    public string WebThemeAccent { get; set; } = "#12A6DC";

    /// <summary>Gets or sets the tags each Jellyfin tuner's channels get (for example "Texas locals, News"), for filtering by person.</summary>
    public ChannelTagRule[] ChannelTags { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether each channel is also tagged with its group in the tuner's
    /// playlist (Dispatcharr's channel group, M3U "group-title"), so the groups people filter by follow the line-up.</summary>
    public bool TagByPlaylistGroup { get; set; }

    /// <summary>Gets or sets the channel tags Stingray Server added, as "channelId:tag", so it only ever removes its own.</summary>
    public string[] ChannelTagsAdded { get; set; } = [];

    /// <summary>Gets or sets the Jellyfin tuners (ids) whose channels are adult: they're tagged "Adult".</summary>
    public string[] AdultTunerIds { get; set; } = [];

    /// <summary>Gets or sets the channels (ids) Stingray Server tagged "Adult", so it only ever removes its own tags.</summary>
    public string[] AdultTaggedIds { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether series recordings that skip episodes you have record each episode once (the episode guard).</summary>
    public bool EpisodeGuardEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether Jellyfin restarts by itself, once nothing is recording or playing,
    /// when an update (Update Plugins, for one) is waiting for a restart. Off by default.
    /// </summary>
    public bool RestartWhenSafe { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Stingray on the TVs may update itself from this server (it downloads
    /// the newest Stingray the server has and installs it with the TV's developer password). On by default.
    /// </summary>
    public bool TvSelfUpdate { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the Get Stingray page (/Stingray/Get) is offered: what Stingray is, how
    /// to install it on a Roku, and a download that opens on this server. Anyone with the link can open it.
    /// </summary>
    public bool GetPageEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the address TVs elsewhere use to reach this server (for example the proxy's https address), for
    /// the Get Stingray page and its download; empty means the address the page was opened at.
    /// </summary>
    public string PublicServerUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether Comskip .edl files beside videos become advert markers.</summary>
    public bool ComskipMarkers { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether TVs offer programme reminders.</summary>
    public bool RemindersEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether TVs offer keyword alerts.</summary>
    public bool AlertsEnabled { get; set; } = true;

    /// <summary>Gets or sets how many minutes before a programme starts the TV says so (0 to 30).</summary>
    public int ReminderLeadMinutes { get; set; } = 2;

    /// <summary>Gets or sets the most keyword alerts one person may have.</summary>
    public int AlertsMaxKeywords { get; set; } = 20;

    /// <summary>Gets or sets a value indicating whether Stingray Server runs the nightly jobs in order (the night plan).</summary>
    public bool NightPlanEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether Stations (TV channels made from the library) are on.</summary>
    public bool StationsEnabled { get; set; }

    /// <summary>Gets or sets the first guide number for stations.</summary>
    public int StationsNumberStart { get; set; } = 900;

    /// <summary>Gets or sets the days before a film plays again on the same station.</summary>
    public int StationsRepeatDays { get; set; } = 14;

    /// <summary>Gets or sets the share of a station's titles, in percent, that count as its best for prime time.</summary>
    public int StationsPrimeSharePercent { get; set; } = 25;

    /// <summary>Gets or sets the least content, in hours, a starter station needs.</summary>
    public int StationsMinHours { get; set; } = 40;

    /// <summary>Gets or sets how many days ahead stations are planned.</summary>
    public int StationsPlanDays { get; set; } = 3;

    /// <summary>Gets or sets a value indicating whether regular stations lean into the time of year.</summary>
    public bool StationsSeasonal { get; set; } = true;

    /// <summary>Gets or sets the time zone stations follow (for example America/Chicago); empty for the server's own,
    /// which in Docker is often UTC.</summary>
    public string StationsTimeZone { get; set; } = string.Empty;

    /// <summary>Gets or sets the secret in the stations tuner's addresses (made on first use), so only Jellyfin finds them.</summary>
    public string StationsTunerKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the highest parental rating a station may play to be on the Live TV guide ("PG-13"); empty
    /// for every station. Live TV channels are shown to everyone allowed Live TV, so per-person limits can't apply.</summary>
    public string StationsGuideMaxRating { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether alerts from Dispatcharr's Guide Watchdog and Stream Guard show on administrators' TVs.</summary>
    public bool DispatcharrAlertsToTvs { get; set; }

    /// <summary>Gets or sets a value indicating whether My Local Channels also adds an area's regional news channels.</summary>
    public bool LocalsRegionalNews { get; set; }

    /// <summary>Gets or sets a value indicating whether people may make Wishlists (record anything matching a genre or words).</summary>
    public bool WishlistsEnabled { get; set; }

    /// <summary>Gets or sets the most Wishlists rules one person may have.</summary>
    public int WishlistsMaxRules { get; set; } = 10;

    /// <summary>Gets or sets the most recordings one rule schedules for the next three days.</summary>
    public int WishlistsMaxPerRule { get; set; } = 10;

    /// <summary>Gets or sets a value indicating whether Stingray Server keeps Stingray open as the home screen on the ticked Rokus.</summary>
    public bool HomeScreenEnabled { get; set; }

    /// <summary>Gets or sets the Rokus (IP addresses) where Stingray is the home screen.</summary>
    public List<string> HomeScreenRokus { get; set; } = [];

    /// <summary>Gets or sets Rokus added by address on the settings page (new or replacement TVs not yet running Stingray).</summary>
    public List<string> RokuDevices { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether Stingray Server checks GitHub once a day for a newer Stingray.</summary>
    public bool UpdateCheckEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether a newer Stingray is installed on idle Rokus at night (needs the saved developer password).</summary>
    public bool AutoInstallApp { get; set; }

    /// <summary>Gets or sets the hour (server time, 0 to 23) the nightly three-hour update window starts.</summary>
    public int AutoInstallHour { get; set; } = 3;

    /// <summary>Gets or sets Stingray's app id on the Rokus: "dev" when sideloaded.</summary>
    public string HomeScreenAppId { get; set; } = "dev";

    /// <summary>Gets or sets how many minutes the Roku home screen is left alone after pressing Home in Stingray.</summary>
    public int HomeScreenGraceMinutes { get; set; } = 10;

    /// <summary>Gets or sets a value indicating whether TVs can hand off what's playing to another Stingray TV.</summary>
    public bool HandoffEnabled { get; set; } = true;

    /// <summary>Gets or sets below how many GB free the recordings folder counts as nearly full (DVR screen, server notices).</summary>
    public int DvrLowSpaceGb { get; set; } = 50;

    /// <summary>Gets or sets a value indicating whether TVs show notices about the server (recordings space, TV service, restarts).</summary>
    public bool ServerNoticesEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether TVs are told about new episodes of the shows each person watches.</summary>
    public bool EpisodeNoticesEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether people can see what others in the house are watching and join them
    /// (each person can still hide themselves in Stingray's settings).
    /// </summary>
    public bool WatchingNowEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether Jellyfin's video and audio stream addresses need a valid sign-in
    /// (Jellyfin answers them without one, and item ids can be worked out from file paths). On by default.
    /// </summary>
    public bool StreamGuardEnabled { get; set; } = true;

    /// <summary>Gets or sets addresses (IPs or CIDR ranges) that may stream without a sign-in, such as a DLNA player.</summary>
    public string StreamGuardExceptions { get; set; } = string.Empty;
}

/// <summary>The tags one tuner's channels get.</summary>
public class ChannelTagRule
{
    /// <summary>Gets or sets the Jellyfin tuner's id.</summary>
    public string TunerId { get; set; } = string.Empty;

    /// <summary>Gets or sets the tags, separated by commas.</summary>
    public string Tags { get; set; } = string.Empty;
}
