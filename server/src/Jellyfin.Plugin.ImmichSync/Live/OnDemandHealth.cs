using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// Whether an on-demand title can play: before it starts, each version's address is asked for its first bytes (about a
/// second). TV services often list titles they no longer serve (404), and the TV would otherwise spin for minutes.
/// A title none of whose versions answer is remembered as unavailable for a week (search leaves it out), then tried
/// again.
/// </summary>
public sealed class OnDemandHealth(IHttpClientFactory httpClientFactory, IMediaSourceManager mediaSources, ILibraryManager libraryManager, ILogger<OnDemandHealth> logger)
{
    private static readonly TimeSpan Remember = TimeSpan.FromDays(7);
    private readonly ConcurrentDictionary<Guid, DateTime> _unavailable = new();

    /// <summary>What the check found.</summary>
    /// <param name="Playable">Whether some version answers.</param>
    /// <param name="MediaSourceId">The version to play when the first one doesn't answer; null to play as usual.</param>
    public sealed record Verdict(bool Playable, string? MediaSourceId);

    /// <summary>The decision from each version's answer, in order (the first is the one Jellyfin would play).</summary>
    /// <param name="answers">Each version's id and whether it answered.</param>
    /// <returns>The verdict.</returns>
    public static Verdict Decide(IReadOnlyList<(string Id, bool Ok)> answers)
    {
        if (answers.Count == 0 || answers[0].Ok)
        {
            return new Verdict(true, null);
        }

        var other = answers.Skip(1).FirstOrDefault(a => a.Ok);
        return other.Id is null ? new Verdict(false, null) : new Verdict(true, other.Id);
    }

    /// <summary>Whether a title was found unavailable within the last week.</summary>
    /// <param name="itemId">The title.</param>
    /// <returns>Whether it's remembered as unavailable.</returns>
    public bool KnownUnavailable(Guid itemId) =>
        _unavailable.TryGetValue(itemId, out var until) && (until > DateTime.UtcNow || !_unavailable.TryRemove(itemId, out _));

    /// <summary>Checks a title's versions, the one Jellyfin plays first.</summary>
    /// <param name="itemId">The title.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The verdict.</returns>
    public async Task<Verdict> CheckAsync(Guid itemId, CancellationToken cancellationToken)
    {
        if (libraryManager.GetItemById(itemId) is not { } item)
        {
            return new Verdict(true, null);
        }

        var answers = new List<(string Id, bool Ok)>();
        foreach (var source in mediaSources.GetStaticMediaSources(item, false).Take(6))
        {
            if (string.IsNullOrEmpty(source.Path) || !Uri.TryCreate(source.Path, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                // Not a web address: nothing to ask, assume it plays
                answers.Add((source.Id, true));
                continue;
            }

            var ok = await AnswersAsync(uri, cancellationToken).ConfigureAwait(false);
            answers.Add((source.Id, ok));
            if (ok)
            {
                break;
            }
        }

        var verdict = Decide(answers);
        if (!verdict.Playable)
        {
            _unavailable[itemId] = DateTime.UtcNow + Remember;
            logger.LogInformation("Stingray: on-demand {Name} isn't available from the TV service ({Count} version(s) tried); left out of search for a week", item.Name, answers.Count);
        }
        else
        {
            _unavailable.TryRemove(itemId, out _);
        }

        return verdict;
    }

    // The first bytes within 12 seconds, following redirects (Dispatcharr answers with one)
    private async Task<bool> AnswersAsync(Uri uri, CancellationToken cancellationToken)
    {
        try
        {
            using var client = httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(12);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 1);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            return response.StatusCode is HttpStatusCode.OK or HttpStatusCode.PartialContent;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return false;
        }
    }
}
