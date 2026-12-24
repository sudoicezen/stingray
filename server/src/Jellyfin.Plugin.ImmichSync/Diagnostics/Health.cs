using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.ImmichSync.Diagnostics;

/// <summary>One thing that happened that the doctor check may mention.</summary>
public sealed record HealthEvent(DateTimeOffset At, string Kind, string Subject, string Detail);

/// <summary>
/// Recent events for the doctor check: channel copies repaired, hardware encoders that fell back to the CPU.
/// Kept in memory for a day (a restart clears them).
/// </summary>
public static class Health
{
    private static readonly ConcurrentQueue<HealthEvent> Events = new();

    public static void Record(string kind, string subject, string detail)
    {
        Events.Enqueue(new HealthEvent(DateTimeOffset.UtcNow, kind, subject, detail));
        while (Events.Count > 500 && Events.TryDequeue(out _))
        {
        }
    }

    public static IReadOnlyList<HealthEvent> Since(TimeSpan span, string? kind = null)
    {
        var from = DateTimeOffset.UtcNow - span;
        return Events.Where(e => e.At >= from && (kind is null || e.Kind == kind)).ToList();
    }
}
