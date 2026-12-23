using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using MediaBrowser.Model.Branding;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Web;

/// <summary>
/// Keeps one marked import line at the top of Jellyfin's Custom CSS (Dashboard > Branding) while the Stingray web
/// theme is on, and takes it out when it is turned off. Everything else in the Custom CSS is left as it is.
/// </summary>
public sealed partial class WebThemeBranding(IConfigurationManager configuration, ILogger<WebThemeBranding> logger) : IHostedService
{
    public const string StartMark = "/* Stingray theme: managed by Stingray Server (Dashboard > Plugins > Stingray Server) */";
    public const string EndMark = "/* end of Stingray theme */";

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationChanged += OnSaved;
        }

        Apply();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationChanged -= OnSaved;
        }

        return Task.CompletedTask;
    }

    /// <summary>The Custom CSS with the Stingray block removed, then put back at the top when wanted.</summary>
    public static string Merge(string? css, string? importUrl)
    {
        var rest = MarkedBlock().Replace(css ?? string.Empty, string.Empty).TrimStart('\r', '\n');
        if (importUrl is null)
        {
            return rest;
        }

        // An @import only works before every other rule, so the block goes first
        var block = $"{StartMark}\n@import url(\"{importUrl}\");\n{EndMark}\n";
        return rest.Length == 0 ? block : block + rest;
    }

    /// <summary>Changes when the theme or colour changes, so browsers fetch the new stylesheet.</summary>
    public static string Version(string theme, string? accent) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{theme}|{accent}|{typeof(WebTheme).Assembly.GetName().Version}")))[..10];

    private void OnSaved(object? sender, MediaBrowser.Model.Plugins.BasePluginConfiguration e) => Apply();

    private void Apply()
    {
        try
        {
            var config = Plugin.Instance?.Configuration;
            if (config is null)
            {
                return;
            }

            var branding = (BrandingOptions)configuration.GetConfiguration("branding");
            string? url = null;
            if (config.WebThemeEnabled)
            {
                var baseUrl = configuration.GetNetworkConfiguration().BaseUrl.Trim('/');
                var prefix = baseUrl.Length == 0 ? string.Empty : "/" + baseUrl;
                url = $"{prefix}/Stingray/Web/theme.css?v={Version(config.WebTheme, config.WebThemeAccent)}";
            }

            var merged = Merge(branding.CustomCss, url);
            if (!string.Equals(merged, branding.CustomCss ?? string.Empty, StringComparison.Ordinal))
            {
                branding.CustomCss = merged;
                configuration.SaveConfiguration("branding", branding);
                logger.LogInformation("Stingray web theme {State} in Jellyfin's Custom CSS", url is null ? "removed" : $"\"{config.WebTheme}\" set");
            }
        }
        catch (Exception ex) when (ex is InvalidCastException or InvalidOperationException or System.IO.IOException)
        {
            logger.LogWarning(ex, "Could not update Jellyfin's Custom CSS for the Stingray web theme");
        }
    }

    [GeneratedRegex(@"/\* Stingray theme: managed by Stingray Server[^\n]*\*/.*?/\* end of Stingray theme \*/\r?\n?", RegexOptions.Singleline)]
    private static partial Regex MarkedBlock();
}
