using System;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>Jellyfin's programmes as <see cref="ShowCatalog.Airing"/>s.</summary>
public static class ShowAirings
{
    /// <summary>Whether a programme is a first run: a premiere, or an episode not marked as a repeat.</summary>
    /// <param name="p">Programme.</param>
    /// <returns>True for a first run.</returns>
    public static bool IsFirstRun(LiveTvProgram p) => p.IsPremiere || (p.IsSeries && !p.IsRepeat);

    /// <summary>A programme as an airing.</summary>
    /// <param name="p">Programme.</param>
    /// <param name="channel">Its channel, if known.</param>
    /// <returns>Airing.</returns>
    public static ShowCatalog.Airing From(LiveTvProgram p, LiveTvChannel? channel) => new(
        p.Id.ToString("N"),
        (channel?.Id ?? p.ChannelId).ToString("N"),
        channel?.Name ?? string.Empty,
        channel?.Number ?? string.Empty,
        p.Name ?? string.Empty,
        p.EpisodeTitle ?? string.Empty,
        p.StartDate,
        p.EndDate ?? p.StartDate,
        p.Genres ?? [],
        p.ExternalSeriesId ?? string.Empty,
        p.IsMovie,
        IsFirstRun(p),
        p.Overview ?? string.Empty,
        p.HasImage(ImageType.Primary));
}
