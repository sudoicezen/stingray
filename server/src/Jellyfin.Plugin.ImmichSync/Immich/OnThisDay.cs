namespace Jellyfin.Plugin.ImmichSync.Immich;

/// <summary>Whether a date falls on a given month and day, give or take some days (across month and year ends).</summary>
public static class OnThisDay
{
    public static bool Matches(DateTimeOffset taken, int month, int day, int window)
    {
        // Compare within the photo's own year; 29 February falls back to the 28th in other years
        var lastDay = DateTime.DaysInMonth(taken.Year, month);
        var target = new DateTime(taken.Year, month, Math.Min(day, lastDay));
        var when = taken.Date;
        for (var shift = -1; shift <= 1; shift++)
        {
            // A window near New Year can reach into the next or previous year
            var t = target.AddYears(shift);
            if (Math.Abs((when - t).TotalDays) <= window)
            {
                return true;
            }
        }

        return false;
    }
}
