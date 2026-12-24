using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Jellyfin.Plugin.ImmichSync.Rokus;

/// <summary>A Roku found by a scan.</summary>
public sealed record FoundRoku(string Ip, string Name, bool DeveloperMode);

/// <summary>
/// Finds Rokus on a range of addresses by asking each one's network control (port 8060) who it is. Roku's own
/// discovery (SSDP multicast) doesn't cross networks or reach Jellyfin inside Docker, so this works where it can't:
/// any network the server can reach.
/// </summary>
public sealed class RokuScanner(RokuEcp ecp)
{
    /// <summary>The most addresses one scan may cover (a /22).</summary>
    public const int MaxAddresses = 1024;

    /// <summary>The addresses in "192.168.30.0/24", "192.168.30.10-200", "192.168.30.10-192.168.30.200" or one address.</summary>
    /// <param name="range">The range typed in.</param>
    /// <returns>The addresses, or null when the range isn't understood or is too big.</returns>
    public static List<string>? Expand(string? range)
    {
        var text = (range ?? string.Empty).Trim();
        uint first, last;
        if (text.Contains('/', StringComparison.Ordinal))
        {
            var parts = text.Split('/');
            if (!TryAddress(parts[0], out var baseIp) || !int.TryParse(parts[1], out var bits) || bits is < 22 or > 32)
            {
                return null;
            }

            var mask = bits == 32 ? uint.MaxValue : ~(uint.MaxValue >> bits);
            first = baseIp & mask;
            last = first | ~mask;
            if (bits <= 30)
            {
                // Leave out the network and broadcast addresses
                first++;
                last--;
            }
        }
        else if (text.Contains('-', StringComparison.Ordinal))
        {
            var parts = text.Split('-', 2);
            if (!TryAddress(parts[0], out first))
            {
                return null;
            }

            var end = parts[1].Trim();
            if (end.Contains('.', StringComparison.Ordinal) && TryAddress(end, out var endIp))
            {
                last = endIp;
            }
            else if (byte.TryParse(end, out var lastOctet))
            {
                last = (first & 0xFFFFFF00) | lastOctet;
            }
            else
            {
                return null;
            }
        }
        else if (TryAddress(text, out first))
        {
            last = first;
        }
        else
        {
            return null;
        }

        if (last < first || last - first + 1 > MaxAddresses)
        {
            return null;
        }

        var list = new List<string>();
        for (var ip = first; ip <= last && ip >= first; ip++)
        {
            list.Add(new IPAddress(new[] { (byte)(ip >> 24), (byte)(ip >> 16), (byte)(ip >> 8), (byte)ip }).ToString());
            if (ip == uint.MaxValue)
            {
                break;
            }
        }

        return list;
    }

    /// <summary>The /24 ranges of addresses already known, to suggest for a scan.</summary>
    /// <param name="ips">Known Roku addresses.</param>
    /// <returns>Ranges such as "192.168.30.0/24".</returns>
    public static List<string> Suggest(IEnumerable<string> ips) =>
        ips.Where(RokuEcp.IsAddress)
            .Select(ip => string.Join('.', ip.Split('.').Take(3)) + ".0/24")
            .Distinct()
            .OrderBy(r => r, StringComparer.Ordinal)
            .ToList();

    /// <summary>Asks every address in the range, a few dozen at a time, whether it's a Roku.</summary>
    /// <param name="addresses">The addresses.</param>
    /// <param name="cancellationToken">Cancels the scan.</param>
    /// <returns>The Rokus found.</returns>
    public async Task<List<FoundRoku>> ScanAsync(IReadOnlyList<string> addresses, CancellationToken cancellationToken)
    {
        var found = new ConcurrentBag<FoundRoku>();
        await Parallel.ForEachAsync(addresses, new ParallelOptions { MaxDegreeOfParallelism = 48, CancellationToken = cancellationToken }, async (ip, ct) =>
        {
            // A quick look at port 8060 first, so silent addresses cost a fraction of a second
            if (!await PortOpenAsync(ip, 8060, TimeSpan.FromMilliseconds(600), ct).ConfigureAwait(false))
            {
                return;
            }

            if (await ecp.IdentifyAsync(ip, ct).ConfigureAwait(false) is { } who)
            {
                found.Add(new FoundRoku(ip, who.Name, who.DeveloperMode));
            }
        }).ConfigureAwait(false);
        return found.OrderBy(f => Version.TryParse(f.Ip, out var v) ? v : new Version()).ToList();
    }

    private static async Task<bool> PortOpenAsync(string ip, int port, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            await client.ConnectAsync(IPAddress.Parse(ip), port, cts.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
    }

    private static bool TryAddress(string text, out uint value)
    {
        value = 0;
        if (text.Trim().Count(c => c == '.') != 3 || !IPAddress.TryParse(text.Trim(), out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var b = ip.GetAddressBytes();
        value = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        return true;
    }
}
