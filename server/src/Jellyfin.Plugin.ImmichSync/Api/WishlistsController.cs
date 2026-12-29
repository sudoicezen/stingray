using System;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Live;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Model.LiveTv;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ImmichSync.Api;

/// <summary>Wishlists: each person's "record anything like this" rules (see <see cref="WishlistRecorder"/>).</summary>
[ApiController]
[Route("Stingray/Wishlists")]
[Authorize]
public class WishlistsController(ReminderService reminders, WishlistRecorder recorder, ILibraryManager library, ILiveTvManager liveTv, IUserManager users) : ControllerBase
{
    private Guid UserId => Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var id) ? id : Guid.Empty;

    /// <summary>The person's rules, each with the recordings it has set up that haven't started.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Enabled, limits and rules.</returns>
    [HttpGet]
    public async Task<ActionResult> Get(CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration;
        var scheduled = reminders.WishlistScheduledFor(UserId);
        var live = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var t in (await liveTv.GetTimers(new TimerQuery(), cancellationToken).ConfigureAwait(false)).Items)
            {
                if (!string.IsNullOrEmpty(t.ProgramId) && t.Status != RecordingStatus.Cancelled)
                {
                    live.Add(t.ProgramId);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // No recording service
        }

        var rules = reminders.Wishlists(UserId).Select(r =>
        {
            var channelName = Guid.TryParse(r.ChannelId, out var cid) && library.GetItemById(cid) is LiveTvChannel ch ? ch.Name ?? string.Empty : string.Empty;
            var coming = scheduled.Where(x => x.Value.Rule == r.Id && x.Value.StartUtc > DateTime.UtcNow && live.Contains(x.Key))
                .OrderBy(x => x.Value.StartUtc)
                .Select(x => Guid.TryParse(x.Key, out var pid) && library.GetItemById(pid) is LiveTvProgram p
                    ? new { ProgramId = x.Key, p.Name, Episode = p.EpisodeTitle, Start = x.Value.StartUtc }
                    : null)
                .Where(x => x is not null)
                .Take(20)
                .ToList();
            return new { r.Id, r.Words, r.Genre, r.ChannelId, ChannelName = channelName, r.NewOnly, Text = WishlistPlan.Describe(r, channelName), Coming = coming };
        }).ToList();
        return Ok(new
        {
            Enabled = WishlistRecorder.Enabled,
            Max = Math.Clamp(config?.WishlistsMaxRules ?? 10, 1, 50),
            MaxPerRule = Math.Clamp(config?.WishlistsMaxPerRule ?? 10, 1, 50),
            Rules = rules
        });
    }

    /// <summary>Adds a rule and looks for matches straight away.</summary>
    /// <param name="body">Words, Genre, ChannelId, NewOnly.</param>
    /// <returns>The rule, or why not.</returns>
    [HttpPost]
    public ActionResult Add([FromBody] WishlistRule body)
    {
        if (!WishlistRecorder.Enabled)
        {
            return Conflict(new { Message = "The server's owner hasn't turned Wishlists on." });
        }

        if (users.GetUserById(UserId) is null)
        {
            return Unauthorized();
        }

        var rule = new WishlistRule { Words = body.Words ?? string.Empty, Genre = body.Genre ?? string.Empty, ChannelId = body.ChannelId ?? string.Empty, NewOnly = body.NewOnly };
        if (!reminders.AddWishlist(UserId, rule))
        {
            return BadRequest(new { Message = WishlistPlan.IsUsable(rule) ? "You have that Wishlist already, or the most allowed." : "Give a genre or a word or two." });
        }

        recorder.Wake();
        return Ok(rule);
    }

    /// <summary>Removes a rule and cancels the recordings it set up that haven't started.</summary>
    /// <param name="id">Rule id.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>How many recordings were cancelled.</returns>
    [HttpDelete("{id}")]
    public async Task<ActionResult> Remove(string id, CancellationToken cancellationToken)
    {
        var programs = reminders.RemoveWishlist(UserId, id);
        var cancelled = 0;
        if (programs.Count > 0)
        {
            try
            {
                var set = programs.ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var t in (await liveTv.GetTimers(new TimerQuery(), cancellationToken).ConfigureAwait(false)).Items)
                {
                    if (!string.IsNullOrEmpty(t.ProgramId) && set.Contains(t.ProgramId) && t.Status == RecordingStatus.New && !string.IsNullOrEmpty(t.Id))
                    {
                        await liveTv.CancelTimer(t.Id).ConfigureAwait(false);
                        cancelled++;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Leave them: the person can cancel them in Recordings
            }
        }

        return Ok(new { Cancelled = cancelled });
    }
}
