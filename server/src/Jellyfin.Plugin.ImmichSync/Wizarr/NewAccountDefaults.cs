using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Data.Events.Users;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.ImmichSync.Playback;
using MediaBrowser.Controller.Events;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Wizarr;

/// <summary>
/// Defaults for new Jellyfin accounts (made by Wizarr's invitations or by hand), when the server's owner turns them on:
/// adult channels blocked (Jellyfin's Adult tag), Live TV allowed, and Watching Now sharing off if they choose. Applied
/// as the account is made and once more a minute later, because Wizarr sets its own permissions just after making it.
/// </summary>
public sealed class NewAccountDefaults(IUserManager users, UserPrefService prefs, ILogger<NewAccountDefaults> logger) : IEventConsumer<UserCreatedEventArgs>
{
    /// <inheritdoc />
    public async Task OnEvent(UserCreatedEventArgs eventArgs)
    {
        var config = Plugin.Instance?.Configuration;
        if (config?.NewAccountDefaults != true || eventArgs.Argument is not { } created)
        {
            return;
        }

        var id = created.Id;
        await ApplyAsync(id).ConfigureAwait(false);
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
            await ApplyAsync(id).ConfigureAwait(false);
        });
    }

    private async Task ApplyAsync(Guid id)
    {
        var config = Plugin.Instance?.Configuration;
        if (config?.NewAccountDefaults != true || users.GetUserById(id) is not { } user)
        {
            return;
        }

        try
        {
            if (config.NewAccountBlockAdult)
            {
                var blocked = user.GetPreferenceValues<string>(PreferenceKind.BlockedTags) ?? [];
                if (!blocked.Contains("Adult", StringComparer.OrdinalIgnoreCase))
                {
                    user.SetPreference(PreferenceKind.BlockedTags, blocked.Append("Adult").ToArray());
                }
            }

            if (config.NewAccountLiveTv)
            {
                user.SetPermission(PermissionKind.EnableLiveTvAccess, true);
            }

            await users.UpdateUserAsync(user).ConfigureAwait(false);

            if (!config.NewAccountShareWatching && prefs.Get(id, "settings") is null)
            {
                prefs.Set(id, "settings", new JsonObject { ["stingray.shareWatching"] = "false" });
            }

            logger.LogInformation("Stingray: gave the new account {User} the new-account defaults", user.Username);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            logger.LogWarning("Stingray: could not give the new account {User} the defaults: {Message}", user.Username, ex.Message);
        }
    }
}
