using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace Jellyfin.Plugin.ImmichSync.Remote;

/// <summary>A phone paired with one TV: it may search as that TV's user and send things to that TV.</summary>
public sealed record RemotePairing(string Token, string Code, Guid UserId, string DeviceId, string DeviceName, DateTimeOffset Expires);

/// <summary>Something a phone (or another TV, handing off) asked a TV to do: play an item, from a point, or open its page.</summary>
public sealed record RemoteCommand(string Action, string ItemId, string ItemType, string Name, long StartTicks = 0, string? From = null);

/// <summary>
/// Phone remotes. A TV asks for a pairing and shows its address as a QR code (and a 6-digit code to type instead);
/// a phone that opens it can search the TV user's libraries and send things to that TV until the pairing expires.
/// TVs with a pairing ask for commands every few seconds. Nothing is kept on disk: a restart ends every pairing.
/// </summary>
public sealed class RemoteService
{
    private readonly ConcurrentDictionary<string, RemotePairing> _byToken = new();
    private readonly ConcurrentDictionary<string, ConcurrentQueue<RemoteCommand>> _queues = new();

    /// <summary>The address in the phone's link: the admin's phone address when set, else the TV's.</summary>
    /// <param name="configured">The "address phones use" setting.</param>
    /// <param name="tvServer">The server address as the TV uses it.</param>
    /// <returns>An address with a scheme and no trailing slash.</returns>
    public static string PhoneBase(string? configured, string? tvServer)
    {
        var chosen = string.IsNullOrWhiteSpace(configured) ? tvServer : configured;
        var url = (chosen ?? string.Empty).Trim().TrimEnd('/');
        if (url.Length > 0 && !url.Contains("://", StringComparison.Ordinal))
        {
            // A bare name typed by the admin: proxies serve https
            url = "https://" + url;
        }

        return url;
    }

    /// <summary>Gets how long a pairing lasts.</summary>
    public static TimeSpan Lifetime => TimeSpan.FromHours(Math.Clamp(Plugin.Instance?.Configuration.RemoteHours ?? 12, 1, 168));

    /// <summary>A new pairing for this TV; any earlier pairing for the same TV ends.</summary>
    public RemotePairing Pair(Guid userId, string deviceId, string deviceName)
    {
        Sweep();
        foreach (var old in _byToken.Values.Where(p => p.DeviceId == deviceId).ToList())
        {
            _byToken.TryRemove(old.Token, out _);
        }

        string code;
        do
        {
            code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        }
        while (_byToken.Values.Any(p => p.Code == code));

        var pairing = new RemotePairing(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)), code, userId, deviceId, deviceName, DateTimeOffset.UtcNow + Lifetime);
        _byToken[pairing.Token] = pairing;
        return pairing;
    }

    public RemotePairing? ByToken(string? token)
    {
        Sweep();
        return token is { Length: > 0 } && _byToken.TryGetValue(token, out var pairing) ? pairing : null;
    }

    public RemotePairing? ByCode(string? code)
    {
        Sweep();
        var clean = new string((code ?? string.Empty).Where(char.IsDigit).ToArray());
        return clean.Length == 6 ? _byToken.Values.FirstOrDefault(p => p.Code == clean) : null;
    }

    public bool IsPaired(string deviceId) => _byToken.Values.Any(p => p.DeviceId == deviceId && p.Expires > DateTimeOffset.UtcNow);

    public void Send(RemotePairing pairing, RemoteCommand command)
    {
        var queue = _queues.GetOrAdd(pairing.DeviceId, _ => new ConcurrentQueue<RemoteCommand>());
        queue.Enqueue(command);
        // A TV that's off doesn't collect a backlog
        while (queue.Count > 10 && queue.TryDequeue(out _))
        {
        }
    }

    /// <summary>Queues a command for a TV directly (hand-off from another TV), paired or not.</summary>
    public void SendToDevice(string deviceId, RemoteCommand command)
    {
        var queue = _queues.GetOrAdd(deviceId, _ => new ConcurrentQueue<RemoteCommand>());
        queue.Enqueue(command);
        while (queue.Count > 10 && queue.TryDequeue(out _))
        {
        }
    }

    public List<RemoteCommand> Take(string deviceId)
    {
        var taken = new List<RemoteCommand>();
        if (_queues.TryGetValue(deviceId, out var queue))
        {
            while (queue.TryDequeue(out var command))
            {
                taken.Add(command);
            }
        }

        return taken;
    }

    public void Unpair(string deviceId)
    {
        foreach (var old in _byToken.Values.Where(p => p.DeviceId == deviceId).ToList())
        {
            _byToken.TryRemove(old.Token, out _);
        }

        _queues.TryRemove(deviceId, out _);
    }

    private void Sweep()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var gone in _byToken.Values.Where(p => p.Expires <= now).ToList())
        {
            _byToken.TryRemove(gone.Token, out _);
        }
    }
}
