using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MediaBrowser.Common.Net;

namespace Jellyfin.Plugin.ImmichSync.Immich;

public class ImmichClient(IHttpClientFactory httpClientFactory)
{
    private const int PageSize = 500;

    public static string NormalizeUrl(string url)
    {
        var trimmed = url.Trim().TrimEnd('/');
        return trimmed.EndsWith("/api", StringComparison.OrdinalIgnoreCase) ? trimmed[..^4] : trimmed;
    }

    /// <summary>Finds the album behind a link, or throws <see cref="ShareLinkException"/> saying what to do.</summary>
    public async Task<ImmichAlbum> GetAlbumAsync(ShareLink link, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendAsync(HttpMethod.Get, link, "shared-links/me", null, null, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                throw new ShareLinkException(body.Contains("Password required", StringComparison.OrdinalIgnoreCase)
                    ? "This link has a password, which is not supported. Create another link for the album without one."
                    : "Immich did not accept this link. It may have expired or been deleted.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new ShareLinkException($"{ServerFor(link)} answered with error {(int)response.StatusCode}. If that is not Immich, fill in the internal Immich address.");
            }

            var shared = await response.Content.ReadFromJsonAsync<SharedLinkResponse>(cancellationToken).ConfigureAwait(false);
            return shared?.Album ?? throw new ShareLinkException("This link shares single photos, not an album.");
        }
        catch (Exception ex) when (ex is HttpRequestException or UriFormatException or InvalidOperationException
            || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ShareLinkException(
                $"Jellyfin could not reach Immich at {ServerFor(link)} ({ex.Message}). If both run in Docker, fill in the internal Immich address.", ex);
        }
        catch (JsonException ex)
        {
            throw new ShareLinkException(
                $"{ServerFor(link)} answered, but not like Immich. A login page may be in front of it. Fill in the internal Immich address.", ex);
        }
    }

    public async Task<IReadOnlyList<ImmichAsset>> GetAlbumAssetsAsync(ShareLink link, Guid albumId, CancellationToken cancellationToken)
    {
        var assets = new List<ImmichAsset>();
        string? page = "1";
        while (page is not null)
        {
            using var body = JsonContent.Create(new
            {
                albumIds = new[] { albumId },
                page = int.Parse(page, CultureInfo.InvariantCulture),
                size = PageSize
            });
            using var response = await SendAsync(HttpMethod.Post, link, "search/metadata", body, null, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var result = await response.Content.ReadFromJsonAsync<SearchResponse>(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("Immich returned an empty search response.");
            assets.AddRange(result.Assets.Items);
            page = result.Assets.NextPage;
        }

        return assets;
    }

    public Task<HttpResponseMessage> GetPreviewAsync(ShareLink link, Guid assetId, CancellationToken cancellationToken) =>
        GetImageAsync(link, assetId, "preview", cancellationToken);

    /// <summary>size is "thumbnail" (about 250 px) or "preview" (about 1440 px).</summary>
    public Task<HttpResponseMessage> GetImageAsync(ShareLink link, Guid assetId, string size, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, link, $"assets/{assetId:D}/thumbnail?size={size}", null, null, cancellationToken);

    public Task<HttpResponseMessage> GetVideoAsync(HttpMethod method, ShareLink link, Guid assetId, string? range, CancellationToken cancellationToken) =>
        SendAsync(method, link, $"assets/{assetId:D}/video/playback", null, range, cancellationToken);

    private static string ServerFor(ShareLink link)
    {
        var configured = Plugin.Instance!.Configuration.ImmichUrl;
        return string.IsNullOrWhiteSpace(configured) ? link.Server : NormalizeUrl(configured);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, ShareLink link, string path, HttpContent? content, string? range, CancellationToken cancellationToken)
    {
        var separator = path.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        using var request = new HttpRequestMessage(method, $"{ServerFor(link)}/api/{path}{separator}{link.Query}");
        request.Content = content;
        if (range is not null && RangeHeaderValue.TryParse(range, out var parsed))
        {
            request.Headers.Range = parsed;
        }

        return await httpClientFactory.CreateClient(NamedClient.Default)
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
    }
}
