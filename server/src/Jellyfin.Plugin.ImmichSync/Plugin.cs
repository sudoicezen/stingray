using System.Security.Cryptography;
using Jellyfin.Plugin.ImmichSync.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.ImmichSync;

public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        SyncRoot = Path.Combine(applicationPaths.DataPath, "immich-sync");

        if (string.IsNullOrEmpty(Configuration.StreamSecret))
        {
            Configuration.StreamSecret = RandomNumberGenerator.GetHexString(64, lowercase: true);
            SaveConfiguration();
        }
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "Immich Sync";

    public override string Description => "Shows Immich albums as photo slideshows and plays their videos.";

    public override Guid Id => Guid.Parse("7c0c6a1e-52a4-4d0b-9a43-6f3b0d6f5c1d");

    /// <summary>Gets the folder that the Jellyfin library should point at.</summary>
    public string SyncRoot { get; }

    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new PluginPageInfo
        {
            Name = Name,
            EmbeddedResourcePath = $"{GetType().Namespace}.Configuration.configPage.html"
        }
    ];
}
