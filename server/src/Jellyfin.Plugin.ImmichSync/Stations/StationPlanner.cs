using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.ImmichSync.Stations;

/// <summary>How the planner weighs things (the owner's settings).</summary>
/// <param name="PrimeShare">The share of a station's pool that counts as its best, for prime time (0.25 = top 25%).</param>
/// <param name="RepeatDays">Days before a film or a seasonal episode plays again on the same station.</param>
/// <param name="Seasonal">Whether regular stations lean into the time of year.</param>
public sealed record PlannerSettings(double PrimeShare = 0.25, int RepeatDays = 14, bool Seasonal = true);

/// <summary>
/// Plans a station's schedule forward from where it ends, following its day-part template. Pure: given the same
/// titles, state and clock it plans the same way. Already planned programmes are never changed.
/// </summary>
public static class StationPlanner
{
    /// <summary>Days before a tradition's title slips onto the same station again.</summary>
    public const int TraditionRepeatDays = 4;

    /// <summary>A part of the broadcast day.</summary>
    public enum Part
    {
        /// <summary>6 am to noon: family-rated first.</summary>
        Morning,

        /// <summary>Noon to 5 pm: reruns, keeping the best for the evening.</summary>
        Daytime,

        /// <summary>5 to 8 pm: short episodes, two back to back.</summary>
        EarlyEvening,

        /// <summary>8 to 11 pm: the station's best.</summary>
        Prime,

        /// <summary>11 pm to 2 am: comedy and films.</summary>
        Late,

        /// <summary>2 to 6 am: repeats of the last week.</summary>
        Overnight,

        /// <summary>No day parts (marathons).</summary>
        Any
    }

    /// <summary>The day part at a local hour.</summary>
    /// <param name="template">The station's template.</param>
    /// <param name="hour">The local hour, 0 to 23.</param>
    /// <returns>The part.</returns>
    public static Part PartAt(StationTemplate template, int hour)
    {
        if (template is StationTemplate.Marathon or StationTemplate.Binge)
        {
            return Part.Any;
        }

        var part = hour switch
        {
            >= 6 and < 12 => Part.Morning,
            >= 12 and < 17 => Part.Daytime,
            >= 17 and < 20 => Part.EarlyEvening,
            >= 20 and < 23 => Part.Prime,
            >= 2 and < 6 => Part.Overnight,
            _ => Part.Late
        };

        // A film station keeps the family-first mornings and late nights; its early evening is ordinary daytime
        return template == StationTemplate.Movies && part == Part.EarlyEvening ? Part.Daytime : part;
    }

    /// <summary>Plans a station from the end of its schedule (or from now) until <paramref name="until"/>, and drops
    /// programmes that ended more than a day ago.</summary>
    /// <param name="channel">The station.</param>
    /// <param name="all">Every film and episode in the library.</param>
    /// <param name="schedule">The station's schedule and state, changed in place.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="until">Plan up to here (UTC).</param>
    /// <param name="settings">The owner's settings.</param>
    /// <param name="zone">The server's time zone (day parts are local).</param>
    /// <param name="list">The station list, for the owner's seasonal additions and removals.</param>
    /// <returns>How many programmes were added.</returns>
    public static int Extend(StationChannel channel, IReadOnlyList<StationTitle> all, StationSchedule schedule, DateTime now, DateTime until, PlannerSettings settings, TimeZoneInfo zone, StationList? list = null)
    {
        schedule.Slots.RemoveAll(s => s.End < now.AddDays(-1));
        foreach (var old in schedule.LastPlayed.Where(p => p.Value < now.AddDays(-60)).Select(p => p.Key).ToList())
        {
            schedule.LastPlayed.Remove(old);
        }

        var pool = Pool(channel, all, now, list);
        if (pool.Count == 0)
        {
            return 0;
        }

        var groups = pool.Where(u => u.Label is not null).GroupBy(u => u.Key).ToDictionary(g => g.Key, g => g.First().Label!);
        var added = 0;
        var t = schedule.PlannedUntil is { } end && end > now ? end : now;
        var rng = new Random(Seed(channel.Id, t));
        for (var guard = 0; t < until && guard < 5000; guard++)
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(t, zone);
            var picked = Pick(channel, pool, schedule, t, local, settings, rng, list);
            if (picked.Count == 0)
            {
                break;
            }

            foreach (var (item, seasonal, advance) in picked)
            {
                var subtitle = groups.TryGetValue(item.Id, out var group) ? $"{group} · {item.Year}".TrimEnd(' ', '·') : Subtitle(item);
                var slot = new StationSlot(item.Id, t, t.AddMinutes(item.Minutes), item.IsEpisode ? item.SeriesName ?? item.Name : item.Name, subtitle, seasonal);
                schedule.Slots.Add(slot);
                t = slot.End;
                added++;
                if (item.IsEpisode && item.SeriesId is { } series && advance)
                {
                    schedule.SeriesNext[series] = schedule.SeriesNext.GetValueOrDefault(series) + 1;
                    schedule.LastPlayed[series] = slot.Start;
                }
                else
                {
                    schedule.LastPlayed[item.Id] = slot.Start;
                }
            }
        }

        return added;
    }

    /// <summary>A station's films and shows: each film alone, each series with its episodes in order (specials left
    /// out), with its score and whether it is among the station's best.</summary>
    /// <param name="channel">The station.</param>
    /// <param name="all">Every title.</param>
    /// <param name="now">Now (UTC).</param>
    /// <param name="list">The station list (seasonal lists).</param>
    /// <returns>The pool.</returns>
    public static List<Unit> Pool(StationChannel channel, IReadOnlyList<StationTitle> all, DateTime now, StationList? list = null)
    {
        var tradition = StationRules.Traditions.FirstOrDefault(x => x.Key == channel.Tradition);
        var fits = tradition is not null
            ? all.Where(t => t.Minutes >= 5 && StationRules.Belongs(tradition, t))
            : all.Where(t => StationRules.Fits(channel, t, now));
        if (channel.Season is { Length: > 0 } season)
        {
            fits = fits.Where(t => StationRules.IsSeasonal(season, t, Added(list, season), Removed(list, season)));
        }

        var units = new List<Unit>();
        foreach (var group in fits.GroupBy(t => t.IsEpisode && t.SeriesId is { } s ? s : t.Id))
        {
            var items = group.ToList();
            if (items[0].IsEpisode)
            {
                // A seasonal station plays a show's seasonal episodes, specials included (holiday specials often are)
                var ordered = items.Where(e => channel.Season is not null || (e.Season ?? 1) > 0)
                    .OrderBy(e => e.Season ?? 0).ThenBy(e => e.Episode ?? 0).ToList();
                if (ordered.Count == 0)
                {
                    continue;
                }

                var minutes = (int)Math.Round(ordered.Average(e => e.Minutes));
                units.Add(new Unit(group.Key, true, ordered, StationRules.Score(ordered[0], now), minutes));
            }
            else
            {
                units.Add(new Unit(group.Key, false, items, StationRules.Score(items[0], now), items[0].Minutes));
            }
        }

        // The best of the library: only the top share by rating
        if (channel.TopPercent > 0 && units.Count > 0)
        {
            var keep = Math.Max(1, (int)Math.Ceiling(units.Count * Math.Clamp(channel.TopPercent, 1, 100) / 100.0));
            units = [.. units.OrderByDescending(u => u.Score).Take(keep)];
        }

        // A rotating marathon: one collection (or one person's films) in order by year, then the next, in an order of
        // its own so two servers' stations differ; each film plays once a cycle
        if (channel.Template == StationTemplate.Marathon && RotateKey(channel) is { } key)
        {
            var films = units.Where(u => !u.IsSeries).ToList();
            var min = key == "person" ? 4 : 2;
            var seen = new HashSet<Guid>();
            var rotated = new List<Unit>();
            var named = films.SelectMany(u => (key == "person" ? u.Items[0].People : u.Items[0].Collections) ?? [], (u, name) => (Name: name, Unit: u))
                .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() >= min)
                .OrderBy(g => Seed(channel.Id + g.Key, DateTime.MinValue));
            foreach (var g in named)
            {
                var fresh = g.Select(x => x.Unit).Where(u => seen.Add(u.Key)).OrderBy(u => u.Items[0].Year ?? 0).ToList();
                if (fresh.Count >= min)
                {
                    rotated.AddRange(fresh.Select(u => u with { Label = g.Key }));
                }
                else
                {
                    fresh.ForEach(u => seen.Remove(u.Key));
                }
            }

            return rotated;
        }

        // A marathon runs in order: films by year, then each series
        return channel.Template == StationTemplate.Marathon
            ? [.. units.OrderBy(u => u.IsSeries).ThenBy(u => u.Items[0].Year ?? 0).ThenBy(u => u.Items[0].Name, StringComparer.OrdinalIgnoreCase)]
            : units;
    }

    private static List<(StationTitle Item, string? Seasonal, bool Advance)> Pick(StationChannel channel, List<Unit> pool, StationSchedule schedule, DateTime t, DateTime local, PlannerSettings settings, Random rng, StationList? list)
    {
        // The time of year: now and then a seasonal film or a show's seasonal episode, as a share that builds
        // towards the day. It still has to fit the station's rules (a kids station never gets horror).
        if (settings.Seasonal && channel.Season is null && channel.Template is not (StationTemplate.Marathon or StationTemplate.Binge))
        {
            var (season, share) = StationRules.SeasonAt(local);
            if (season is not null && rng.NextDouble() < share)
            {
                var added = Added(list, season);
                var removed = Removed(list, season);
                var seasonal = pool.SelectMany(u => u.Items).Where(i => StationRules.IsSeasonal(season, i, added, removed) && Fresh(schedule, i.Id, t, settings.RepeatDays)).ToList();
                if (seasonal.Count > 0)
                {
                    return [(Weighted(seasonal, i => StationRules.Score(i, t), rng), season, false)];
                }
            }
        }

        // Traditions: in their dates, now and then in the evening, on a station whose rules they fit
        if (channel.Tradition is null && channel.Template is not (StationTemplate.Marathon or StationTemplate.Binge) && local.Hour is >= 17 and < 23)
        {
            foreach (var tradition in StationRules.Traditions.Where(x => StationRules.InTradition(x, local)))
            {
                if (rng.NextDouble() >= tradition.EveningShare)
                {
                    continue;
                }

                var theirs = pool.SelectMany(u => u.Items).Where(i => StationRules.Belongs(tradition, i) && Fresh(schedule, i.Id, t, Math.Min(settings.RepeatDays, TraditionRepeatDays)))
                    .OrderBy(i => schedule.LastPlayed.GetValueOrDefault(i.Id)).ThenBy(i => i.Year ?? 0).ToList();
                if (theirs.Count > 0)
                {
                    return [(theirs[0], tradition.Key, false)];
                }
            }
        }

        if (channel.Template == StationTemplate.Marathon)
        {
            return Marathon(channel, pool, schedule);
        }

        if (channel.Template == StationTemplate.Binge)
        {
            return Binge(channel, pool, schedule, local);
        }

        // In a tradition's dates, its titles reach other stations only as the evening slip-ins above
        if (channel.Tradition is null)
        {
            var active = StationRules.Traditions.Where(x => StationRules.InTradition(x, local)).ToList();
            if (active.Count > 0)
            {
                var others = pool.Where(u => !active.Any(x => StationRules.Belongs(x, u.Items[0]))).ToList();
                if (others.Count > 0)
                {
                    pool = others;
                }
            }
        }

        var part = PartAt(channel.Template, local.Hour);
        var top = Best(pool, settings.PrimeShare);
        var preferred = pool.Where(u => Suits(u, part, top, schedule, t)).ToList();
        var fresh = preferred.Where(u => Fresh(schedule, u, t, settings.RepeatDays)).ToList();
        if (fresh.Count == 0)
        {
            fresh = pool.Where(u => Fresh(schedule, u, t, settings.RepeatDays)).ToList();
        }

        // Nothing fresh at all (a small pool): the one that played longest ago
        var unit = fresh.Count > 0
            ? Weighted(fresh, u => u.Score, rng)
            : (preferred.Count > 0 ? preferred : pool).OrderBy(u => schedule.LastPlayed.GetValueOrDefault(u.Key)).First();

        if (!unit.IsSeries)
        {
            return [(unit.Items[0], channel.Season, true)];
        }

        // Short episodes come in pairs, as a sitcom block would; marathons play one at a time, back to back
        var count = channel.Template != StationTemplate.Marathon && unit.Minutes <= 35 ? 2 : 1;
        // Reruns pick a show up wherever it is; the first time, somewhere in its run, then in order from there
        if (!schedule.SeriesNext.TryGetValue(unit.Key, out var next))
        {
            next = rng.Next(unit.Items.Count);
            schedule.SeriesNext[unit.Key] = next;
        }

        var block = new List<(StationTitle, string?, bool)>();
        for (var i = 0; i < count; i++)
        {
            block.Add((unit.Items[(next + i) % unit.Items.Count], channel.Season, true));
        }

        return block;
    }

    // A marathon: the next film in order, or the next episode of the series it is in; after a series' last episode it
    // moves on, and after everything it starts again. Its place is kept under an empty id.
    private static List<(StationTitle Item, string? Seasonal, bool Advance)> Marathon(StationChannel channel, List<Unit> pool, StationSchedule schedule)
    {
        var place = schedule.SeriesNext.GetValueOrDefault(Guid.Empty) % pool.Count;
        var unit = pool[place];
        var label = channel.Tradition ?? channel.Season;
        if (!unit.IsSeries)
        {
            schedule.SeriesNext[Guid.Empty] = place + 1;
            return [(unit.Items[0], label, true)];
        }

        var next = schedule.SeriesNext.GetValueOrDefault(unit.Key) % unit.Items.Count;
        if (next + 1 >= unit.Items.Count)
        {
            schedule.SeriesNext[Guid.Empty] = place + 1;
        }

        return [(unit.Items[next], label, true)];
    }

    // Binge day: one show all day, in order from where that show last stopped (its first episode the first time); a
    // different show each day, in an order of the station's own. Shows with a day's worth of episodes come first.
    private static List<(StationTitle Item, string? Seasonal, bool Advance)> Binge(StationChannel channel, List<Unit> pool, StationSchedule schedule, DateTime local)
    {
        var shows = pool.Where(u => u.IsSeries).ToList();
        if (shows.Count == 0)
        {
            return [];
        }

        var lengthy = shows.Where(u => u.Items.Sum(i => i.Minutes) >= 8 * 60).ToList();
        var order = (lengthy.Count > 0 ? lengthy : shows).OrderBy(u => Seed(channel.Id + u.Key.ToString("N"), DateTime.MinValue)).ToList();
        var day = (int)(local.Date - new DateTime(2000, 1, 1)).TotalDays;
        var unit = order[day % order.Count];
        var next = schedule.SeriesNext.GetValueOrDefault(unit.Key) % unit.Items.Count;
        return [(unit.Items[next], channel.Season, true)];
    }

    private static string? RotateKey(StationChannel channel) => channel.RotateBy?.Trim().ToLowerInvariant() switch
    {
        "collection" => "collection",
        "person" => "person",
        _ => null
    };

    // Whether a unit suits the day part (a preference: the planner falls back to any fresh unit)
    private static bool Suits(Unit u, Part part, HashSet<Guid> top, StationSchedule schedule, DateTime t) => part switch
    {
        Part.Morning => StationRules.Level(u.Items[0].OfficialRating) <= 2,
        Part.Daytime => !top.Contains(u.Key),
        Part.EarlyEvening => u.IsSeries && u.Minutes <= 35,
        Part.Prime => top.Contains(u.Key),
        Part.Late => !u.IsSeries || u.Items[0].Genres.Any(g => string.Equals(g, "Comedy", StringComparison.OrdinalIgnoreCase)),
        Part.Overnight => schedule.LastPlayed.TryGetValue(u.Key, out var last) && last > t.AddDays(-7),
        _ => true
    };

    // The best share of the pool by score (at least one)
    private static HashSet<Guid> Best(List<Unit> pool, double share)
    {
        var count = Math.Max(1, (int)Math.Ceiling(pool.Count * Math.Clamp(share, 0.01, 1)));
        return pool.OrderByDescending(u => u.Score).Take(count).Select(u => u.Key).ToHashSet();
    }

    // Films and seasonal episodes wait the repeat window; a show can come back after six hours (reruns are daily TV)
    private static bool Fresh(StationSchedule schedule, Unit u, DateTime t, int repeatDays) =>
        !schedule.LastPlayed.TryGetValue(u.Key, out var last) || last <= t - (u.IsSeries ? TimeSpan.FromHours(6) : TimeSpan.FromDays(repeatDays));

    private static bool Fresh(StationSchedule schedule, Guid id, DateTime t, int repeatDays) =>
        !schedule.LastPlayed.TryGetValue(id, out var last) || last <= t.AddDays(-repeatDays);

    // A pick among the candidates, better scores more likely
    private static T Weighted<T>(List<T> items, Func<T, double> score, Random rng)
    {
        var scores = items.Select(score).ToList();
        var low = scores.Min();
        var weights = scores.Select(s => s - low + 1).ToList();
        var roll = rng.NextDouble() * weights.Sum();
        for (var i = 0; i < items.Count; i++)
        {
            roll -= weights[i];
            if (roll <= 0)
            {
                return items[i];
            }
        }

        return items[^1];
    }

    private static string? Subtitle(StationTitle item) => item.IsEpisode
        ? $"S{item.Season ?? 0} E{item.Episode ?? 0} · {item.Name}"
        : item.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static int Seed(string id, DateTime t) => unchecked(id.Aggregate(17, (h, c) => (h * 31) + c) ^ (int)(t.Ticks / TimeSpan.TicksPerMinute));

    private static List<Guid>? Added(StationList? list, string season) => list?.SeasonalAdd.GetValueOrDefault(season);

    private static List<Guid>? Removed(StationList? list, string season) => list?.SeasonalRemove.GetValueOrDefault(season);

    /// <summary>A film, or a series with its episodes in order.</summary>
    /// <param name="Key">The film's id or the series' id.</param>
    /// <param name="IsSeries">Whether it is a series.</param>
    /// <param name="Items">The film, or the episodes in order.</param>
    /// <param name="Score">Its standing in the pool.</param>
    /// <param name="Minutes">Its running time (a series: its typical episode).</param>
    /// <param name="Label">The group it plays in, on a rotating marathon ("James Bond Collection").</param>
    public sealed record Unit(Guid Key, bool IsSeries, List<StationTitle> Items, double Score, int Minutes, string? Label = null);
}
