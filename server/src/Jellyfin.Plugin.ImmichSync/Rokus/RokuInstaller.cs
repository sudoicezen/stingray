using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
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

        if (page.Contains("Install Failure", StringComparison.OrdinalIgnoreCase) || page.Contains("Failed", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "The Roku refused the app.");
        }

        return (true, "Sent.");
    }

    public async Task<InstallResult> InstallAsync(string ip, byte[] zip, string password, CancellationToken cancellationToken)
    {
        if (!RokuEcp.IsAddress(ip))
        {
            return new InstallResult(ip, false, "Not an address.");
        }

        try
        {
            using var handler = new HttpClientHandler { Credentials = new NetworkCredential("rokudev", password), PreAuthenticate = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(2) };
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent("Install"), "mysubmit");
            var file = new ByteArrayContent(zip);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            form.Add(file, "archive", "stingray.zip");
            using var response = await client.PostAsync($"http://{ip}/plugin_install", form, cancellationToken).ConfigureAwait(false);
            var page = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var (ok, message) = Read((int)response.StatusCode, page);
            logger.LogInformation("Stingray install on Roku {Ip}: {Message}", ip, message);
            return new InstallResult(ip, ok, message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning("Stingray install on Roku {Ip} failed: {Message}", ip, ex.Message);
            return new InstallResult(ip, false, "The Roku didn't answer. Is developer mode on?");
        }
    }
}
