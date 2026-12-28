using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.ImmichSync.Live;
using Jellyfin.Plugin.ImmichSync.Seerr;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.LibraryAdd;

/// <summary>A film or episode from the TV service's on-demand catalogue, on its way into Radarr or Sonarr.</summary>
public sealed class DownloadJob
{
    /// <summary>Gets or sets the job's id.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Gets or sets "movie" or "episode".</summary>
    public string Kind { get; set; } = "movie";

    /// <summary>Gets or sets the film's or series' title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the film's year.</summary>
    public int? Year { get; set; }

    /// <summary>Gets or sets the episode's season.</summary>
    public int Season { get; set; }

    /// <summary>Gets or sets the episode's number.</summary>
    public int Episode { get; set; }

    /// <summary>Gets or sets the film's TMDB id.</summary>
    public int TmdbId { get; set; }

    /// <summary>Gets or sets the series' TVDB id.</summary>
    public int TvdbId { get; set; }

    /// <summary>Gets or sets where the file is downloaded from.</summary>
    public string SourceUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets who or what asked: a person's name, or "Request #12".</summary>
    public string AskedBy { get; set; } = string.Empty;

    /// <summary>Gets or sets the Jellyfin item it came from (empty for the TV service's catalogue).</summary>
    public string ItemId { get; set; } = string.Empty;

    /// <summary>Gets or sets queued, waiting, downloading, importing, done, failed or cancelled.</summary>
    public string State { get; set; } = "queued";

    /// <summary>Gets or sets what's happening, in words.</summary>
    public string Message { get; set; } = "Waiting its turn.";

    /// <summary>Gets or sets the bytes downloaded.</summary>
    public long Bytes { get; set; }

    /// <summary>Gets or sets the file's size, when known.</summary>
    public long Total { get; set; }

    /// <summary>Gets or sets when it was asked for.</summary>
    public DateTime Added { get; set; } = DateTime.UtcNow;

    /// <summary>Gets or sets when it finished.</summary>
    public DateTime? Finished { get; set; }

    /// <summary>Gets the key that makes two jobs the same title.</summary>
    public string Key => Kind == "movie" ? $"movie:{TmdbId}" : $"episode:{TvdbId}:{Season}:{Episode}";

    /// <summary>Gets a short name for lists: "Film (2024)" or "Series S01E02".</summary>
    public string Name => Kind == "movie"
        ? Title + (Year is { } y ? $" ({y})" : string.Empty)
        : $"{Title} S{Season:00}E{Episode:00}";

    /// <summary>Gets a value indicating whether the job is finished one way or another.</summary>
    public bool IsOver => State is "done" or "failed" or "cancelled";
}

/// <summary>
/// Add On Demand titles to the library (optional, off by default): downloads films and episodes from the TV service's
/// on-demand catalogue (the .strm files' addresses, or Dispatcharr's catalogue), one at a time and only while the
/// TV service has connections to spare, into a drop folder Radarr and Sonarr can see; adds the title to Radarr or
/// Sonarr if it's missing and tells them to import the file, which they rename and file like any download. When the
/// administrator allows it, requests in Seerr still unfilled after a day are filled this way when the catalogue has them.
/// </summary>
public sealed partial class ProviderDownloads(
    ArrClient arr,
    SeerrClient seerr,
    DispatcharrClient dispatcharr,
    OnDemandLibraries onDemand,
    ILibraryManager library,
    IMediaEncoder mediaEncoder,
    IHttpClientFactory httpClientFactory,
    IApplicationPaths paths,
    ILogger<ProviderDownloads> logger) : BackgroundService
{
    private readonly object _lock = new();
    private List<DownloadJob>? _jobs;
    private CancellationTokenSource? _current;
    private string _currentId = string.Empty;
    private DateTime _nextRequestCheck = DateTime.UtcNow.AddMinutes(10);

    private static Configuration.PluginConfiguration Config => Plugin.Instance?.Configuration ?? new Configuration.PluginConfiguration();

    private string StateFile => Path.Combine(paths.PluginConfigurationsPath, "Stingray", "library-add.json");

    /// <summary>Gets a value indicating whether adding is switched on and has its folders.</summary>
    public static bool IsReady => Config.LibraryAddEnabled
        && Config.LibraryAddFolder.Trim().Length > 0 && Config.LibraryAddFolderArr.Trim().Length > 0;

    /// <summary>The jobs, newest first (finished ones kept for a week).</summary>
    /// <returns>A copy of the list.</returns>
    public List<DownloadJob> Jobs()
    {
        lock (_lock)
        {
            return Load().OrderByDescending(j => j.Added).ToList();
        }
    }

    /// <summary>The job for a title, if any (the newest).</summary>
    /// <param name="key">The title's key.</param>
    /// <returns>The job.</returns>
    public DownloadJob? JobFor(string key)
    {
        lock (_lock)
        {
            return Load().Where(j => j.Key == key).OrderByDescending(j => j.Added).FirstOrDefault();
        }
    }

    /// <summary>A job for a film or episode in an On Demand library, without queuing it.</summary>
    /// <param name="item">The film or episode.</param>
    /// <returns>The job, or null with the reason it can't be added.</returns>
    public (DownloadJob? Job, string Why) JobForItem(BaseItem item)
    {
        if (item.Path is not { } path || !path.EndsWith(".strm", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
        {
            return (null, "Only On Demand titles can be added.");
        }

        var url = File.ReadLines(path).FirstOrDefault(l => l.StartsWith("http", StringComparison.OrdinalIgnoreCase))?.Trim();
        if (string.IsNullOrEmpty(url))
        {
            return (null, "This title has no download address.");
        }

        if (item is Movie movie)
        {
            if (!int.TryParse(movie.GetProviderId("Tmdb"), out var tmdb))
            {
                return (null, "Jellyfin hasn't identified this film (no TMDB id), so Radarr wouldn't know it.");
            }

            return (new DownloadJob { Kind = "movie", Title = movie.Name, Year = movie.ProductionYear, TmdbId = tmdb, SourceUrl = url, ItemId = item.Id.ToString("N") }, string.Empty);
        }

        if (item is Episode episode)
        {
            var series = episode.Series;
            if (series is null || !int.TryParse(series.GetProviderId("Tvdb"), out var tvdb))
            {
                return (null, "Jellyfin hasn't identified this series (no TVDB id), so Sonarr wouldn't know it.");
            }

            if (episode.ParentIndexNumber is not { } season || episode.IndexNumber is not { } number)
            {
                return (null, "This episode has no season and episode number.");
            }

            return (new DownloadJob { Kind = "episode", Title = series.Name, Season = season, Episode = number, TvdbId = tvdb, SourceUrl = url, ItemId = item.Id.ToString("N") }, string.Empty);
        }

        return (null, "Only films and episodes can be added.");
    }

    /// <summary>Queues a job unless the same title is already queued or done.</summary>
    /// <param name="job">The job.</param>
    /// <returns>The queued job, or the existing one.</returns>
    public DownloadJob Enqueue(DownloadJob job)
    {
        lock (_lock)
        {
            var jobs = Load();
            var existing = jobs.Where(j => j.Key == job.Key).OrderByDescending(j => j.Added).FirstOrDefault();
            if (existing is not null && existing.State is not ("failed" or "cancelled"))
            {
                return existing;
            }

            jobs.Add(job);
            Save();
            logger.LogInformation("Stingray: {Name} queued to add to the library (asked by {By})", job.Name, job.AskedBy);
            return job;
        }
    }

    /// <summary>Cancels a job (a download in progress stops; its partial file is deleted).</summary>
    /// <param name="id">The job's id.</param>
    /// <returns>Whether there was such a job still to do.</returns>
    public bool Cancel(string id)
    {
        lock (_lock)
        {
            var job = Load().FirstOrDefault(j => j.Id == id);
            if (job is null || job.IsOver)
            {
                return false;
            }

            job.State = "cancelled";
            job.Message = "Cancelled.";
            job.Finished = DateTime.UtcNow;
            Save();
            if (_currentId == id)
            {
                _current?.Cancel();
            }

            return true;
        }
    }

    /// <summary>Checks the setup: Radarr and Sonarr reachable, and the drop folder the same folder for them as for Jellyfin.</summary>
    /// <param name="ct">Cancellation.</param>
    /// <returns>What was found, in words.</returns>
    public async Task<string> TestAsync(CancellationToken ct)
    {
        var lines = new List<string>();
        var folder = Config.LibraryAddFolder.Trim();
        var folderArr = Config.LibraryAddFolderArr.Trim().TrimEnd('/');
        string? probe = null;
        if (folder.Length == 0 || folderArr.Length == 0)
        {
            lines.Add("✗ Fill in both folder boxes and save first.");
        }
        else
        {
            try
            {
                Directory.CreateDirectory(folder);
                probe = Path.Combine(folder, $"stingray-test-{Guid.NewGuid():N}.txt");
                await File.WriteAllTextAsync(probe, "Stingray Server folder test; safe to delete.", ct).ConfigureAwait(false);
                lines.Add("✓ Jellyfin can write to " + folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                lines.Add($"✗ Jellyfin can't write to {folder}: {ex.Message} (is the folder mapped into Jellyfin's container, writable by its user?)");
                probe = null;
            }
        }

        foreach (var kind in new[] { "radarr", "sonarr" })
        {
            var name = kind == "radarr" ? "Radarr" : "Sonarr";
            try
            {
                var server = await arr.ServerAsync(kind, ct).ConfigureAwait(false);
                if (server is null)
                {
                    lines.Add($"✗ {name}: not found (link Seerr, or fill in {name}'s address and key).");
                    continue;
                }

                await arr.SendAsync(server, HttpMethod.Get, "/system/status", null, ct).ConfigureAwait(false);
                lines.Add($"✓ {name} at {server.BaseUrl} answers; new titles go to {server.RootFolder}");
                if (probe is not null)
                {
                    var listing = await arr.SendAsync(server, HttpMethod.Get, "/filesystem?path=" + Uri.EscapeDataString(folderArr + "/") + "&includeFiles=true", null, ct).ConfigureAwait(false);
                    var sees = listing?["files"] is JsonArray files && files.Any(f => (f?["name"]?.GetValue<string>() ?? string.Empty) == Path.GetFileName(probe));
                    lines.Add(sees
                        ? $"✓ {name} sees the drop folder as {folderArr}"
                        : $"✗ {name} doesn't see Jellyfin's test file in {folderArr}: the two folder boxes must be the same folder (mapped into both containers).");
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException)
            {
                lines.Add($"✗ {name}: {ex.Message}");
            }
        }

        if (probe is not null)
        {
            try
            {
                File.Delete(probe);
            }
            catch (IOException)
            {
            }
        }

        return string.Join('\n', lines);
    }

    /// <summary>The quality name Radarr and Sonarr recognise for a picture height.</summary>
    /// <param name="height">The video's height in pixels, or 0 when unknown.</param>
    /// <returns>For example "WEBDL-1080p".</returns>
    public static string QualityFor(int height) => height switch
    {
        >= 1600 => "WEBDL-2160p",
        >= 900 => "WEBDL-1080p",
        >= 600 => "WEBDL-720p",
        > 0 => "WEBDL-480p",
        _ => "WEBDL-1080p"
    };

    /// <summary>A name safe as a file or folder name on any system.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The name without characters files can't have.</returns>
    public static string SafeName(string name) => Unsafe().Replace(name, string.Empty).Trim().TrimEnd('.');

    /// <summary>The folder and file names for a download.</summary>
    /// <param name="job">The job.</param>
    /// <param name="quality">The quality name.</param>
    /// <param name="extension">The file extension, with its dot.</param>
    /// <returns>The folder and the file.</returns>
    public static (string Folder, string File) NamesFor(DownloadJob job, string quality, string extension)
    {
        var title = SafeName(job.Title);
        if (job.Kind == "movie")
        {
            var folder = job.Year is { } y ? $"{title} ({y})" : title;
            return (folder, $"{folder} {quality}{extension}");
        }

        var episode = $"{title} - S{job.Season:00}E{job.Episode:00}";
        return (episode, $"{episode} - {quality}{extension}");
    }

    /// <summary>The title as Dispatcharr's catalogue names it, for comparing: "The Film (2024)" becomes "the film".</summary>
    /// <param name="name">A name.</param>
    /// <returns>Lower case, letters and digits only, without a year in brackets.</returns>
    public static string Comparable(string name) =>
        NotWord().Replace(YearInName().Replace(name.ToLowerInvariant(), string.Empty), " ").Trim();

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                if (!IsReady)
                {
                    continue;
                }

                if (Config.LibraryAddFromRequests && DateTime.UtcNow >= _nextRequestCheck)
                {
                    _nextRequestCheck = DateTime.UtcNow.AddHours(1);
                    await CheckRequestsAsync(stoppingToken).ConfigureAwait(false);
                }

                DownloadJob? next;
                lock (_lock)
                {
                    next = Load().Where(j => j.State is "queued" or "waiting").OrderBy(j => j.Added).FirstOrDefault();
                }

                if (next is not null)
                {
                    await RunAsync(next, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Stingray: adding to the library ran into a problem");
            }
        }
    }

    private async Task RunAsync(DownloadJob job, CancellationToken stoppingToken)
    {
        var server = await arr.ServerAsync(job.Kind == "movie" ? "radarr" : "sonarr", stoppingToken).ConfigureAwait(false);
        if (server is null)
        {
            Update(job, "waiting", job.Kind == "movie" ? "Radarr isn't linked (through Seerr or the plugin page)." : "Sonarr isn't linked (through Seerr or the plugin page).");
            return;
        }

        // Already in the library: nothing to download
        if (job.Kind == "movie" && await arr.MovieHasFileAsync(server, job.TmdbId, stoppingToken).ConfigureAwait(false))
        {
            Finish(job, "done", "Already in the library.");
            return;
        }

        // Only with connections to spare: one is kept free for people watching
        if (dispatcharr.IsConfigured && await dispatcharr.GetStatusAsync(stoppingToken, fresh: true).ConfigureAwait(false) is { Free: { } free } && free < 2)
        {
            Update(job, "waiting", "Waiting for the TV service to have connections to spare.");
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken).ConfigureAwait(false);
            return;
        }

        var extension = Path.GetExtension(new Uri(job.SourceUrl).AbsolutePath) is { Length: > 1 and < 6 } ext ? ext.ToLowerInvariant() : ".mp4";
        var (folderName, _) = NamesFor(job, "x", extension);
        var folder = Path.Combine(Config.LibraryAddFolder.Trim(), folderName);
        Directory.CreateDirectory(folder);
        var partial = Path.Combine(folder, "download" + extension + ".partial");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        lock (_lock)
        {
            _current = cts;
            _currentId = job.Id;
        }

        try
        {
            var paused = await DownloadAsync(job, partial, cts.Token).ConfigureAwait(false);
            if (paused)
            {
                Update(job, "waiting", "Paused: people needed the TV service's connections. It carries on later.");
                return;
            }
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            TryDelete(partial);
            return; // cancelled
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            Update(job, "waiting", "Download interrupted (" + ex.Message + "); it tries again later.");
            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken).ConfigureAwait(false);
            return;
        }
        finally
        {
            lock (_lock)
            {
                _current = null;
                _currentId = string.Empty;
            }
        }

        // Named with its quality so Radarr/Sonarr recognise it, then imported
        var quality = QualityFor(await HeightAsync(partial, stoppingToken).ConfigureAwait(false));
        var (_, fileName) = NamesFor(job, quality, extension);
        var final = Path.Combine(folder, fileName);
        File.Move(partial, final, true);
        Update(job, "importing", job.Kind == "movie" ? "Downloaded; Radarr is importing it." : "Downloaded; Sonarr is importing it.");

        var folderArr = Config.LibraryAddFolderArr.Trim().TrimEnd('/') + "/" + folderName;
        try
        {
            if (job.Kind == "movie")
            {
                await arr.EnsureMovieAsync(server, job.TmdbId, stoppingToken).ConfigureAwait(false);
            }
            else
            {
                var series = await arr.EnsureSeriesAsync(server, job.TvdbId, stoppingToken).ConfigureAwait(false);
                var seriesId = series["id"]?.GetValue<int>() ?? 0;
                for (var i = 0; i < 6 && await arr.EpisodeAsync(server, seriesId, job.Season, job.Episode, stoppingToken).ConfigureAwait(false) is null; i++)
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken).ConfigureAwait(false); // a series just added fills in its episodes
                }

                if (await arr.EpisodeAsync(server, seriesId, job.Season, job.Episode, stoppingToken).ConfigureAwait(false) is { } ep && ep["id"]?.GetValue<int>() is { } epId)
                {
                    await arr.MonitorEpisodesAsync(server, [epId], stoppingToken).ConfigureAwait(false);
                }
            }

            await arr.ImportAsync(server, folderArr, stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException)
        {
            Finish(job, "failed", $"Downloaded to {folderName}, but {(job.Kind == "movie" ? "Radarr" : "Sonarr")} said: {ex.Message}");
            return;
        }

        // Did it go in?
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken).ConfigureAwait(false);
            if (await ImportedAsync(server, job, stoppingToken).ConfigureAwait(false))
            {
                Finish(job, "done", $"In the library ({quality}).");
                TryDeleteFolder(folder);
                return;
            }
        }

        Finish(job, "failed", $"Downloaded, but {(job.Kind == "movie" ? "Radarr" : "Sonarr")} didn't import it within 5 minutes: the file is in {folderName}; see its Activity and logs.");
    }

    // Downloads (resuming a partial file); true when it stopped because people needed the connections
    private async Task<bool> DownloadAsync(DownloadJob job, string partial, CancellationToken ct)
    {
        using var client = httpClientFactory.CreateClient();
        client.Timeout = Timeout.InfiniteTimeSpan;
        var have = File.Exists(partial) ? new FileInfo(partial).Length : 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, job.SourceUrl);
        if (have > 0)
        {
            request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
        }

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"the TV service answered {(int)response.StatusCode}");
        }

        var resumed = response.StatusCode == System.Net.HttpStatusCode.PartialContent;
        if (!resumed)
        {
            have = 0;
        }

        var total = response.Content.Headers.ContentLength is { } length ? length + have : 0;
        if (response.Content.Headers.ContentType?.MediaType?.StartsWith("text/", StringComparison.OrdinalIgnoreCase) == true)
        {
            throw new HttpRequestException("the TV service sent a web page, not a video");
        }

        Update(job, "downloading", "Downloading...", have, total);
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var target = new FileStream(partial, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true);
        var buffer = new byte[1 << 20];
        var lastCheck = DateTime.UtcNow;
        int read;
        while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            have += read;
            if (DateTime.UtcNow - lastCheck > TimeSpan.FromSeconds(30))
            {
                lastCheck = DateTime.UtcNow;
                Update(job, "downloading", "Downloading...", have, total);
                // This download holds one connection: with none left, people need it more
                if (dispatcharr.IsConfigured && await dispatcharr.GetStatusAsync(ct, fresh: true).ConfigureAwait(false) is { Free: 0 })
                {
                    return true;
                }
            }
        }

        if (total > 0 && have < total)
        {
            throw new IOException($"the download ended early ({have} of {total} bytes)");
        }

        return false;
    }

    private async Task<bool> ImportedAsync(ArrServer server, DownloadJob job, CancellationToken ct)
    {
        try
        {
            if (job.Kind == "movie")
            {
                return await arr.MovieHasFileAsync(server, job.TmdbId, ct).ConfigureAwait(false);
            }

            if (await arr.SendAsync(server, HttpMethod.Get, $"/series?tvdbId={job.TvdbId}", null, ct).ConfigureAwait(false) is JsonArray { Count: > 0 } s
                && s[0]?["id"]?.GetValue<int>() is { } seriesId)
            {
                return (await arr.EpisodeAsync(server, seriesId, job.Season, job.Episode, ct).ConfigureAwait(false))?["hasFile"]?.GetValue<bool>() == true;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            logger.LogDebug(ex, "Stingray: couldn't check the import of {Name}", job.Name);
        }

        return false;
    }

    // The picture height, read with Jellyfin's ffprobe (0 when it can't tell)
    private async Task<int> HeightAsync(string file, CancellationToken ct)
    {
        try
        {
            var probe = Path.Combine(Path.GetDirectoryName(mediaEncoder.EncoderPath) ?? string.Empty, "ffprobe");
            var start = new ProcessStartInfo(probe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            foreach (var a in new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=height", "-of", "csv=p=0", file })
            {
                start.ArgumentList.Add(a);
            }

            using var process = Process.Start(start);
            if (process is null)
            {
                return 0;
            }

            var output = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            return int.TryParse(output.Trim().Split('\n')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) ? h : 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return 0;
        }
    }

    // Requests Seerr has approved but nothing has filled, older than the wait: filled from the catalogue when it has them
    private async Task CheckRequestsAsync(CancellationToken ct)
    {
        if (!seerr.IsConfigured)
        {
            return;
        }

        var reply = await seerr.GetAsync("/request?take=100&skip=0&filter=processing&sort=added", null, ct).ConfigureAwait(false);
        if (!reply.Ok || reply.Json?["results"] is not JsonArray requests)
        {
            return;
        }

        var wait = TimeSpan.FromHours(Math.Clamp(Config.LibraryAddWaitHours, 0, 24 * 30));
        foreach (var request in requests)
        {
            var created = DateTime.TryParse(request?["createdAt"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var c) ? c : DateTime.UtcNow;
            if (DateTime.UtcNow - created < wait)
            {
                continue;
            }

            var id = request?["id"]?.GetValue<int>() ?? 0;
            var media = request?["media"];
            var tmdb = media?["tmdbId"]?.GetValue<int>() ?? 0;
            try
            {
                if (request?["type"]?.GetValue<string>() == "movie" && tmdb > 0)
                {
                    await FillMovieAsync(id, tmdb, ct).ConfigureAwait(false);
                }
                else if (request?["type"]?.GetValue<string>() == "tv" && tmdb > 0)
                {
                    var seasons = (request?["seasons"] as JsonArray ?? []).Select(s => s?["seasonNumber"]?.GetValue<int>() ?? -1).Where(s => s >= 0).ToHashSet();
                    FillSeries(id, tmdb, seasons);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
            {
                logger.LogDebug(ex, "Stingray: couldn't look for request {Id} in the on-demand catalogue", id);
            }
        }
    }

    private async Task FillMovieAsync(int requestId, int tmdb, CancellationToken ct)
    {
        if (JobFor($"movie:{tmdb}") is { State: not ("failed" or "cancelled") })
        {
            return;
        }

        // First an On Demand library (Jellyfin has identified its titles), then Dispatcharr's catalogue by title and year
        if (onDemand.ByTmdb(tmdb.ToString(CultureInfo.InvariantCulture), false).OnDemand is { } item && JobForItem(item) is ({ } job, _))
        {
            job.AskedBy = $"Request #{requestId}";
            Enqueue(job);
            return;
        }

        if (!dispatcharr.IsConfigured || await seerr.GetDetailsAsync("movie", tmdb, null, ct).ConfigureAwait(false) is not { } details)
        {
            return;
        }

        var title = details["title"]?.GetValue<string>() ?? string.Empty;
        var year = int.TryParse((details["releaseDate"]?.GetValue<string>() ?? string.Empty).Split('-')[0], out var y) ? y : 0;
        if (title.Length == 0)
        {
            return;
        }

        var want = Comparable(title);
        foreach (var m in await dispatcharr.GetAllAsync("/api/vod/movies/?search=" + Uri.EscapeDataString(title), ct).ConfigureAwait(false))
        {
            var name = m.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
            var theirYear = m.TryGetProperty("year", out var yy) && yy.ValueKind == JsonValueKind.Number ? yy.GetInt32() : YearOf(name);
            var adult = m.TryGetProperty("is_adult", out var a) && a.ValueKind == JsonValueKind.True;
            if (adult || Comparable(name) != want || (year > 0 && theirYear > 0 && theirYear != year) || !m.TryGetProperty("uuid", out var uuid))
            {
                continue;
            }

            Enqueue(new DownloadJob
            {
                Kind = "movie",
                Title = title,
                Year = year > 0 ? year : null,
                TmdbId = tmdb,
                SourceUrl = DispatcharrClient.Normalize(Config.DispatcharrUrl) + "/proxy/vod/movie/" + uuid.GetString(),
                AskedBy = $"Request #{requestId}"
            });
            return;
        }
    }

    private void FillSeries(int requestId, int tmdb, HashSet<int> seasons)
    {
        if (onDemand.ByTmdb(tmdb.ToString(CultureInfo.InvariantCulture), true).OnDemand is not Series series)
        {
            return;
        }

        var episodes = library.GetItemList(new InternalItemsQuery { AncestorIds = [series.Id], IncludeItemTypes = [Jellyfin.Data.Enums.BaseItemKind.Episode], Recursive = true })
            .OfType<Episode>()
            .Where(e => seasons.Count == 0 || (e.ParentIndexNumber is { } s && seasons.Contains(s)))
            .OrderBy(e => e.ParentIndexNumber).ThenBy(e => e.IndexNumber)
            .Take(100);
        foreach (var episode in episodes)
        {
            if (JobForItem(episode) is ({ } job, _) && JobFor(job.Key) is null)
            {
                job.AskedBy = $"Request #{requestId}";
                Enqueue(job);
            }
        }
    }

    private static int YearOf(string name) => YearInName().Match(name) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var y) ? y : 0;

    private void Update(DownloadJob job, string state, string message, long? bytes = null, long? total = null)
    {
        lock (_lock)
        {
            var saved = Load().FirstOrDefault(j => j.Id == job.Id) ?? job;
            if (saved.State == "cancelled")
            {
                return;
            }

            saved.State = state;
            saved.Message = message;
            if (bytes is { } b)
            {
                saved.Bytes = b;
            }

            if (total is { } t)
            {
                saved.Total = t;
            }

            Save();
        }
    }

    private void Finish(DownloadJob job, string state, string message)
    {
        lock (_lock)
        {
            var saved = Load().FirstOrDefault(j => j.Id == job.Id) ?? job;
            saved.State = state;
            saved.Message = message;
            saved.Finished = DateTime.UtcNow;
            Save();
        }

        logger.LogInformation("Stingray: {Name}: {Message}", job.Name, message);
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException)
        {
        }
    }

    private static void TryDeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (IOException)
        {
        }
    }

    private List<DownloadJob> Load()
    {
        if (_jobs is not null)
        {
            return _jobs;
        }

        try
        {
            _jobs = File.Exists(StateFile) ? JsonSerializer.Deserialize<List<DownloadJob>>(File.ReadAllText(StateFile)) ?? [] : [];
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            logger.LogWarning(ex, "Stingray: couldn't read the library-add list; starting a new one");
            _jobs = [];
        }

        // A download running when Jellyfin stopped carries on from where it got to
        foreach (var job in _jobs.Where(j => j.State is "downloading" or "importing"))
        {
            job.State = "queued";
            job.Message = "Carrying on after a restart.";
        }

        return _jobs;
    }

    private void Save()
    {
        if (_jobs is null)
        {
            return;
        }

        _jobs.RemoveAll(j => j.IsOver && j.Finished is { } f && DateTime.UtcNow - f > TimeSpan.FromDays(7));
        Directory.CreateDirectory(Path.GetDirectoryName(StateFile)!);
        File.WriteAllText(StateFile, JsonSerializer.Serialize(_jobs));
    }

    [GeneratedRegex(@"[<>:""/\\|?*\x00-\x1f]")]
    private static partial Regex Unsafe();

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NotWord();

    [GeneratedRegex(@"\((\d{4})\)")]
    private static partial Regex YearInName();
}
