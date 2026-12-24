using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Rokus;

/// <summary>
/// The Roku developer password, kept only when the server owner asks: encrypted (AES-GCM) in its own file, with the
/// key in another file, both readable only by Jellyfin (and kept out of the settings, which the settings page rewrites). It lets "Install on TVs" work without typing it again.
/// It is not the Roku account password: it only allows installing a test app on Rokus in developer mode.
/// </summary>
public sealed class DevPasswordStore(IApplicationPaths paths, ILogger<DevPasswordStore> logger)
{
    private string KeyFile => Path.Combine(paths.PluginConfigurationsPath, "Stingray", "roku-dev.key");

    private string SecretFile => Path.Combine(paths.PluginConfigurationsPath, "Stingray", "roku-dev.secret");

    public bool HasSaved => File.Exists(SecretFile);

    public void Save(string password)
    {
        if (Key(create: true) is not { } key)
        {
            return;
        }

        var nonce = RandomNumberGenerator.GetBytes(12);
        var plain = Encoding.UTF8.GetBytes(password);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16))
        {
            aes.Encrypt(nonce, plain, cipher, tag);
        }

        File.WriteAllText(SecretFile, Convert.ToBase64String([.. nonce, .. tag, .. cipher]));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(SecretFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    public string? Load()
    {
        if (!File.Exists(SecretFile) || Key(create: false) is not { } key)
        {
            return null;
        }

        try
        {
            var saved = File.ReadAllText(SecretFile).Trim();
            var all = Convert.FromBase64String(saved);
            var plain = new byte[all.Length - 28];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException or IOException)
        {
            logger.LogWarning("The saved Roku developer password can't be read; enter it again");
            return null;
        }
    }

    public void Forget()
    {
        try
        {
            File.Delete(SecretFile);
            File.Delete(KeyFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private byte[]? Key(bool create)
    {
        try
        {
            if (File.Exists(KeyFile))
            {
                return File.ReadAllBytes(KeyFile);
            }

            if (!create)
            {
                return null;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(KeyFile)!);
            var key = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(KeyFile, key);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(KeyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            return key;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not use the key file {File}: {Message}", KeyFile, ex.Message);
            return null;
        }
    }
}
