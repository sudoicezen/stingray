using Microsoft.Extensions.Hosting;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>Checks the Dispatcharr and Seerr links when Jellyfin starts and whenever the plugin's settings are saved, and logs the result.</summary>
public sealed class DispatcharrCheck(DispatcharrClient dispatcharr, Seerr.SeerrClient seerr) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationChanged += OnSaved;
        }

        CheckAll();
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

    private void OnSaved(object? sender, MediaBrowser.Model.Plugins.BasePluginConfiguration e) => CheckAll();

    private void CheckAll()
    {
        _ = Task.Run(() => dispatcharr.CheckAsync(CancellationToken.None), CancellationToken.None);
        if (seerr.IsConfigured)
        {
            _ = Task.Run(() => seerr.CheckAsync(CancellationToken.None), CancellationToken.None);
        }
    }
}
