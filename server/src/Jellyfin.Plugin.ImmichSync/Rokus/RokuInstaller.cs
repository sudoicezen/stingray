using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Rokus;

/// <summary>What an install on one Roku did.</summary>
public sealed record InstallResult(string Ip, bool Ok, string Message);

/// <summary>
/// Installs the Stingray app on a Roku the way its developer web page does (http://ROKU/plugin_install, user "rokudev",
/// digest sign-in, the zip as "archive"). The Roku must be in developer mode.
/// </summary>
public sealed class RokuInstaller(ILogger<RokuInstaller> logger)
{
    /// <summary>The message for what a Roku's install page answered.</summary>
    /// <param name="status">The HTTP status.</param>
    /// <param name="page">The page's text.</param>
    /// <returns>Whether it worked, and what to say.</returns>
    public static (bool Ok, string Message) Read(int status, string page)
    {
        if (status == 401)
        {
            return (false, "Wrong developer password.");
        }

        if (status != 200)
        {
            return (false, $"The Roku answered {status}.");
        }

        if (page.Contains("Install Success", StringComparison.OrdinalIgnoreCase))
        {
            return (true, "Installed.");
        }

        if (page.Contains("Identical to previous version", StringComparison.OrdinalIgnoreCase))
        {
            return (true, "Already up to date.");
        }

        if (page.Contains("Failure", StringComparison.OrdinalIgnoreCase) || page.Contains("Failed", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "The Roku refused the app.");
        }

        return (false, "Sent.");
    }

    public async Task<InstallResult> InstallAsync(string ip, byte[] zip, string password, CancellationToken cancellationToken)
    {
        if (!RokuEcp.IsAddress(ip))
        {
            return new InstallResult(ip, false, "Not an address.");
        }

        // A Roku waking from standby, or busy, sometimes drops the upload: once more after a pause
        var result = await TryInstallAsync(ip, zip, password, cancellationToken).ConfigureAwait(false);
        if (!result.Ok && result.Message.StartsWith("The upload failed", StringComparison.Ordinal))
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Stingray install on Roku {Ip}: trying again", ip);
            result = await TryInstallAsync(ip, zip, password, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private async Task<InstallResult> TryInstallAsync(string ip, byte[] zip, string password, CancellationToken cancellationToken)
    {

        var url = $"http://{ip}/plugin_install";
        try
        {
            // The Roku asks for its digest sign-in only once an upload has begun, and then closes the connection, so
            // the upload breaks. Ask first with an empty request, then upload once with the answer to its challenge.
            // The Roku closes the connection after the challenge too: the upload goes on a new connection (a new
            // client, and the probe asks to close), or it can be written into a closed one ("Error while copying
            // content to a stream"). The upload also waits for the Roku's go-ahead (Expect: 100-continue).
            HttpResponseMessage probe;
            using (var asker = new HttpClient { Timeout = TimeSpan.FromSeconds(20) })
            using (var ask = new HttpRequestMessage(HttpMethod.Get, url))
            {
                ask.Headers.ConnectionClose = true;
                probe = await asker.SendAsync(ask, cancellationToken).ConfigureAwait(false);
            }

            using var _probe = probe;
            using var client = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.Zero, Expect100ContinueTimeout = TimeSpan.FromSeconds(5) }) { Timeout = TimeSpan.FromMinutes(2) };
            if (probe.StatusCode != HttpStatusCode.Unauthorized || probe.Headers.WwwAuthenticate.FirstOrDefault(h => h.Scheme.Equals("Digest", StringComparison.OrdinalIgnoreCase)) is not { } challenge)
            {
                return new InstallResult(ip, false, probe.IsSuccessStatusCode
                    ? "The Roku didn't ask for the developer password; is this a Roku installer page?"
                    : $"The Roku's installer page answered {(int)probe.StatusCode}.");
            }

            // The Roku's form reader wants quoted field names (name="archive"), as browsers send them; .NET leaves
            // simple names unquoted, so set each part's header by hand
            using var form = new MultipartFormDataContent("----StingrayServer" + Guid.NewGuid().ToString("N"));
            var submit = new StringContent("Install");
            submit.Headers.ContentType = null;
            submit.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = "\"mysubmit\"" };
            form.Add(submit);
            var file = new ByteArrayContent(zip);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            file.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = "\"archive\"", FileName = "\"stingray.zip\"" };
            form.Add(file);
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
            request.Headers.ExpectContinue = true;
            request.Headers.Authorization = new AuthenticationHeaderValue("Digest", DigestAnswer(challenge.Parameter ?? string.Empty, "rokudev", password, "POST", "/plugin_install"));
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var page = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var (ok, message) = Read((int)response.StatusCode, page);
            logger.LogInformation("Stingray install on Roku {Ip}: {Message}", ip, message);
            if (!ok && message != "Wrong developer password.")
            {
                // An answer we don't recognise: keep what the Roku said, for the log
                logger.LogWarning("Roku {Ip} answered the install with: {Page}", ip, Strip(page));
            }
            return new InstallResult(ip, ok, message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Stingray install on Roku {Ip} failed: {Message}", ip, ex.Message);
            return new InstallResult(ip, false, ex is TaskCanceledException
                ? "The Roku took too long to answer."
                : $"The upload failed: {ex.Message} Is the Roku on, and in developer mode?");
        }
    }

    // A page's text without its markup, short enough for a log line
    private static string Strip(string page)
    {
        var text = Regex.Replace(Regex.Replace(page, "<script[\\s\\S]*?</script>|<style[\\s\\S]*?</style>", " "), "<[^>]+>", " ");
        text = Regex.Replace(text, "\\s+", " ").Trim();
        return text.Length > 300 ? text[..300] : text;
    }

    /// <summary>The Authorization value answering a digest challenge (RFC 2617, MD5, qop "auth" when offered).</summary>
    /// <param name="challenge">The challenge's parameters, as in WWW-Authenticate after "Digest".</param>
    /// <param name="user">The user.</param>
    /// <param name="password">The password.</param>
    /// <param name="method">The request method.</param>
    /// <param name="uri">The request path.</param>
    /// <param name="cnonce">The client nonce (random when left out).</param>
    /// <returns>The header value after "Digest ".</returns>
    public static string DigestAnswer(string challenge, string user, string password, string method, string uri, string? cnonce = null)
    {
        var parts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(challenge, "(\\w+)=(?:\"([^\"]*)\"|([^,\\s]*))"))
        {
            parts[m.Groups[1].Value] = m.Groups[2].Success && m.Groups[2].Length > 0 ? m.Groups[2].Value : m.Groups[3].Value;
        }

        parts.TryGetValue("realm", out var realm);
        parts.TryGetValue("nonce", out var nonce);
        parts.TryGetValue("opaque", out var opaque);
        var qop = parts.TryGetValue("qop", out var q) && q.Split(',').Any(x => x.Trim() == "auth") ? "auth" : null;
        cnonce ??= Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        const string Nc = "00000001";

        static string Md5(string text) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(text)));
        var ha1 = Md5($"{user}:{realm}:{password}");
        var ha2 = Md5($"{method}:{uri}");
        var answer = qop is null ? Md5($"{ha1}:{nonce}:{ha2}") : Md5($"{ha1}:{nonce}:{Nc}:{cnonce}:{qop}:{ha2}");

        var header = new StringBuilder();
        header.Append(CultureInfo.InvariantCulture, $"username=\"{user}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri}\", response=\"{answer}\"");
        if (qop is not null)
        {
            header.Append(CultureInfo.InvariantCulture, $", qop={qop}, nc={Nc}, cnonce=\"{cnonce}\"");
        }

        if (!string.IsNullOrEmpty(opaque))
        {
            header.Append(CultureInfo.InvariantCulture, $", opaque=\"{opaque}\"");
        }

        return header.ToString();
    }
}
