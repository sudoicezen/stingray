using Microsoft.Extensions.Hosting;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>Checks the Dispatcharr link when Jellyfin starts and whenever the plugin's settings are saved, and logs the result.</summary>
public sealed class DispatcharrCheck(DispatcharrClient dispatcharr) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationChanged += OnSaved;
        }

        _ = Task.Run(() => dispatcharr.CheckAsync(CancellationToken.None), CancellationToken.None);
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

    private void OnSaved(object? sender, MediaBrowser.Model.Plugins.BasePluginConfiguration e) =>
        _ = Task.Run(() => dispatcharr.CheckAsync(CancellationToken.None));
}
