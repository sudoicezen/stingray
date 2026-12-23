namespace Jellyfin.Plugin.ImmichSync;

using System;

/// <summary>Turns what an admin types (a container name, host:port or a full address) into a base address.</summary>
public static class Address
{
    /// <summary>A bare name such as <c>jellyseerr</c> becomes http://jellyseerr:PORT; a full address is kept as given.</summary>
    public static string Normalize(string? text, int defaultPort, string? stripSuffix = null)
    {
        var value = (text ?? string.Empty).Trim().TrimEnd('/');
        if (value.Length == 0)
        {
            return value;
        }

        if (stripSuffix is not null && value.EndsWith(stripSuffix, StringComparison.OrdinalIgnoreCase))
        {
            value = value[..^stripSuffix.Length].TrimEnd('/');
        }

        if (value.Contains("://", StringComparison.Ordinal))
        {
            return value;
        }

        var hostPart = value.Split('/', 2)[0];
        var hasPort = hostPart.StartsWith('[') ? hostPart.Contains("]:", StringComparison.Ordinal) : hostPart.Contains(':', StringComparison.Ordinal);
        if (!hasPort)
        {
            var slash = value.IndexOf('/', StringComparison.Ordinal);
            value = slash < 0 ? $"{value}:{defaultPort}" : $"{value[..slash]}:{defaultPort}{value[slash..]}";
        }

        return "http://" + value;
    }
}
