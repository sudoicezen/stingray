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
    private readonly object _jobLock = new();
    private ScanJob? _job;

    /// <summary>Gets the whole-network scan running or last run, if any.</summary>
    public ScanJob? Job => _job;

    /// <summary>The most addresses a whole-network scan covers (a /16).</summary>
    public const int MaxWholeNetwork = 65536;

    /// <summary>The ranges for a whole-network scan: the known Rokus' /24s first (quick results), then Jellyfin's LAN networks.</summary>
    /// <param name="known">Known Roku addresses.</param>
    /// <param name="lanSubnets">Jellyfin's LAN networks (Dashboard > Networking), such as "192.168.0.0/16".</param>
    /// <returns>Ranges, in order, without repeats; networks bigger than a /16 are left out.</returns>
    public static List<string> WholeNetwork(IEnumerable<string> known, IEnumerable<string> lanSubnets)
    {
        var ranges = Suggest(known);
        foreach (var subnet in lanSubnets.Select(s => s.Trim()).Where(s => s.Contains('/', StringComparison.Ordinal)))
        {
            if (Expand(subnet, MaxWholeNetwork, 16) is not null && !ranges.Contains(subnet))
            {
                ranges.Add(subnet);
            }
        }

        return ranges;
    }

    /// <summary>Starts a whole-network scan in the background (one at a time).</summary>
    /// <param name="ranges">The ranges, in order.</param>
    /// <returns>The scan.</returns>
    public ScanJob StartWholeNetwork(IReadOnlyList<string> ranges)
    {
        lock (_jobLock)
        {
            if (_job is { Finished: false } running)
            {
                return running;
            }

            var seen = new HashSet<string>();
            var addresses = new List<string>();
            foreach (var range in ranges)
            {
                foreach (var ip in Expand(range, MaxWholeNetwork, 16) ?? [])
                {
                    if (addresses.Count < MaxWholeNetwork && seen.Add(ip))
                    {
                        addresses.Add(ip);
                    }
                }
            }

            var job = new ScanJob(ranges, addresses.Count);
            _job = job;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Parallel.ForEachAsync(addresses, new ParallelOptions { MaxDegreeOfParallelism = 128, CancellationToken = job.Cancel.Token }, async (ip, ct) =>
                    {
                        if (await PortOpenAsync(ip, 8060, TimeSpan.FromMilliseconds(400), ct).ConfigureAwait(false)
                            && await ecp.IdentifyAsync(ip, ct).ConfigureAwait(false) is { } who)
                        {
                            job.Found.Add(new FoundRoku(ip, who.Name, who.DeveloperMode));
                        }

                        Interlocked.Increment(ref job.DoneCount);
                    }).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    job.Finished = true;
                }
            });
            return job;
        }
    }
    /// <summary>The most addresses one scan may cover (a /22).</summary>
    public const int MaxAddresses = 1024;

    /// <summary>The addresses in "192.168.50.0/24", "192.168.50.10-200", "192.168.50.10-192.168.50.200" or one address.</summary>
    /// <param name="range">The range typed in.</param>
    /// <returns>The addresses, or null when the range isn't understood or is too big.</returns>
    public static List<string>? Expand(string? range) => Expand(range, MaxAddresses, 22);

    /// <summary>The addresses in a range, allowing networks up to a given size (for the whole-network scan).</summary>
    /// <param name="range">The range.</param>
    /// <param name="maxAddresses">The most addresses allowed.</param>
    /// <param name="minPrefix">The shortest prefix allowed, such as 16 for a /16.</param>
    /// <returns>The addresses, or null.</returns>
    public static List<string>? Expand(string? range, int maxAddresses, int minPrefix)
    {
        var text = (range ?? string.Empty).Trim();
        uint first, last;
        if (text.Contains('/', StringComparison.Ordinal))
        {
            var parts = text.Split('/');
            if (!TryAddress(parts[0], out var baseIp) || !int.TryParse(parts[1], out var bits) || bits < minPrefix || bits > 32)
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

        if (last < first || last - first + 1 > (uint)maxAddresses)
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
    /// <returns>Ranges such as "192.168.50.0/24".</returns>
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

/// <summary>A whole-network scan: what it covers, how far it has got, and the Rokus found so far.</summary>
public sealed class ScanJob(IReadOnlyList<string> ranges, int total)
{
    public int DoneCount;

    public IReadOnlyList<string> Ranges { get; } = ranges;

    public int Total { get; } = total;

    public ConcurrentBag<FoundRoku> Found { get; } = new();

    public bool Finished { get; set; }

    public CancellationTokenSource Cancel { get; } = new();

    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
}
