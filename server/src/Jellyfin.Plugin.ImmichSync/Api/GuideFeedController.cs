using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>
/// The TV guide's programmes in a compact form for Stingray's TV apps: the field names once, then one row of values
/// per programme, with only what the guide shows. Jellyfin's own LiveTv/Programs sends every programme as a full
/// record, and reading those is most of the time a Roku spends loading the guide.
/// </summary>
[ApiController]
[Route("Stingray/Guide/Programs")]
[Authorize]
public class GuideFeedController(ILiveTvManager liveTv, IUserManager users) : ControllerBase
{
    /// <summary>The fields of each row, in order.</summary>
    public static readonly string[] Fields =
    [
        "Id", "Name", "StartDate", "EndDate", "ChannelId", "TimerId", "SeriesTimerId", "IsSeries", "IsLive", "IsRepeat",
        "EpisodeTitle", "PrimaryImageTag", "IndexNumber", "ParentIndexNumber", "Type"
    ];

    /// <summary>Programmes of some channels between two times.</summary>
    /// <param name="body">ChannelIds, MinEndDate, MaxStartDate.</param>
    /// <returns>{ Fields, Rows }.</returns>
    [HttpPost]
    public async Task<ActionResult> Post([FromBody] FeedQuery body)
    {
        if (!Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var userId) || users.GetUserById(userId) is not { } user)
        {
            return Unauthorized();
        }

        var channels = (body.ChannelIds ?? []).Select(id => Guid.TryParse(id, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToArray();
        if (channels.Length == 0)
        {
            return Ok(new { Fields, Rows = Array.Empty<object[]>() });
        }

        var query = new InternalItemsQuery(user)
        {
            ChannelIds = channels,
            MinEndDate = body.MinEndDate?.ToUniversalTime(),
            MaxStartDate = body.MaxStartDate?.ToUniversalTime(),
            OrderBy = [(ItemSortBy.StartDate, Jellyfin.Database.Implementations.Enums.SortOrder.Ascending)],
            Limit = 20000
        };
        var options = new DtoOptions(false) { EnableImages = true, ImageTypeLimit = 1, ImageTypes = [ImageType.Primary], EnableUserData = false };
        var result = await liveTv.GetPrograms(query, options, HttpContext.RequestAborted).ConfigureAwait(false);
        var rows = result.Items.Select(p => new object?[]
        {
            p.Id.ToString("N"),
            p.Name,
            p.StartDate?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
            p.EndDate?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
            p.ChannelId?.ToString("N"),
            string.IsNullOrEmpty(p.TimerId) ? null : p.TimerId,
            string.IsNullOrEmpty(p.SeriesTimerId) ? null : p.SeriesTimerId,
            p.IsSeries == true,
            p.IsLive == true,
            p.IsRepeat == true,
            p.EpisodeTitle,
            p.ImageTags is { } tags && tags.TryGetValue(ImageType.Primary, out var tag) ? tag : null,
            p.IndexNumber,
            p.ParentIndexNumber,
            p.Type.ToString()
        }).ToList();
        return Ok(new { Fields, Rows = rows });
    }

    /// <summary>What the guide asks for.</summary>
    public sealed class FeedQuery
    {
        /// <summary>Gets or sets the channels.</summary>
        public List<string>? ChannelIds { get; set; }

        /// <summary>Gets or sets the earliest end.</summary>
        public DateTime? MinEndDate { get; set; }

        /// <summary>Gets or sets the latest start.</summary>
        public DateTime? MaxStartDate { get; set; }
    }
}
