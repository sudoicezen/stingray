using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>A programme someone asked to be reminded of, and the TVs already told (each of their TVs is told once).</summary>
public sealed record Reminder(string ProgramId, string ChannelId, string Name, string ChannelName, DateTime StartUtc)
{
    public List<string> ToldDevices { get; set; } = [];
}

/// <summary>What one person asked for: reminders, keyword alerts, and alerts already given (so each comes once).</summary>
public sealed class PersonAlerts
{
    public List<Reminder> Reminders { get; set; } = [];

    public List<string> Keywords { get; set; } = [];

    /// <summary>Gets or sets the person's teams (My Teams): built-in full names or names typed.</summary>
    public List<string> Teams { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether every game of the person's teams is recorded.</summary>
    public bool RecordTeams { get; set; }

    /// <summary>Gets or sets a value indicating whether the person's teams' home stations are added (My Teams).</summary>
    public bool TeamStations { get; set; }

    /// <summary>Gets or sets the person's ZIP code, for My Local Channels.</summary>
    public string Zip { get; set; } = string.Empty;

    /// <summary>Gets or sets the person's Wishlists rules (record anything like this).</summary>
    public List<WishlistRule> Wishlists { get; set; } = [];

    /// <summary>Gets or sets the programmes Wishlists scheduled for this person: programme id, with its rule and start.</summary>
    public Dictionary<string, WishlistScheduled> WishlistScheduled { get; set; } = [];

    /// <summary>"programme|TV" already alerted, with when the programme starts (forgotten a day later).</summary>
    public Dictionary<string, DateTime> Alerted { get; set; } = [];
}

/// <summary>A programme a Wishlists rule scheduled.</summary>
/// <param name="Rule">The rule's id.</param>
/// <param name="StartUtc">When it starts.</param>
public sealed record WishlistScheduled(string Rule, DateTime StartUtc);

/// <summary>A notice for the TV: a reminded programme or a keyword match, starting now or soon.</summary>
public sealed record LiveNotice(string Kind, string ProgramId, string ChannelId, string ChannelName, string Title, string Text, string? Keyword, int StartsInMinutes);

/// <summary>
/// Programme reminders and keyword alerts, per Jellyfin user, kept on disk. The TV asks every minute; anything starting
/// within the lead time (or started in the last few minutes) comes back once.
/// </summary>
public sealed class ReminderService
{
    private readonly object _lock = new();
    private readonly string _file;
    private readonly ILogger<ReminderService> _logger;
    private Dictionary<string, PersonAlerts> _people;

    public ReminderService(IApplicationPaths paths, ILogger<ReminderService> logger)
    {
        _logger = logger;
        _file = Path.Combine(paths.PluginConfigurationsPath, "Stingray", "reminders.json");
        _people = Load();
    }

    public static int LeadMinutes => Math.Clamp(Plugin.Instance?.Configuration.ReminderLeadMinutes ?? 2, 0, 30);

    public PersonAlerts For(Guid user)
    {
        lock (_lock)
        {
            var key = user.ToString("N");
            if (!_people.TryGetValue(key, out var person))
            {
                person = new PersonAlerts();
                _people[key] = person;
            }

            return person;
        }
    }

    public IReadOnlyList<Reminder> Reminders(Guid user)
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            return For(user).Reminders.Where(r => r.StartUtc > now.AddMinutes(-10)).OrderBy(r => r.StartUtc).ToList();
        }
    }

    public void AddReminder(Guid user, Reminder reminder)
    {
        lock (_lock)
        {
            var person = For(user);
            person.Reminders.RemoveAll(r => r.ProgramId == reminder.ProgramId || r.StartUtc < DateTime.UtcNow.AddHours(-1));
            person.Reminders.Add(reminder);
            Save();
        }
    }

    public void RemoveReminder(Guid user, string programId)
    {
        lock (_lock)
        {
            if (For(user).Reminders.RemoveAll(r => r.ProgramId == programId) > 0)
            {
                Save();
            }
        }
    }

    /// <summary>The person's teams.</summary>
    public IReadOnlyList<string> Teams(Guid user)
    {
        lock (_lock)
        {
            return [.. For(user).Teams];
        }
    }

    /// <summary>Saves the person's teams (up to 30) and whether their games are recorded.</summary>
    public void SetTeams(Guid user, IEnumerable<string> teams, bool? record = null, bool? stations = null)
    {
        lock (_lock)
        {
            var person = For(user);
            if (stations is { } s)
            {
                person.TeamStations = s;
            }

            person.Teams = teams.Select(t => t.Trim()).Where(t => t.Length >= 2).Distinct(StringComparer.OrdinalIgnoreCase).Take(30).ToList();
            if (record is { } r)
            {
                person.RecordTeams = r;
            }

            Save();
        }
    }

    /// <summary>Saves the person's ZIP code (My Local Channels).</summary>
    /// <param name="user">The person.</param>
    /// <param name="zip">Five digits, or empty.</param>
    public void SetZip(Guid user, string zip)
    {
        lock (_lock)
        {
            For(user).Zip = zip;
            Save();
        }
    }

    /// <summary>The teams of everyone who has their teams' home stations added.</summary>
    /// <returns>Each person's teams.</returns>
    public List<List<string>> TeamStationFollowers()
    {
        lock (_lock)
        {
            return _people.Values.Where(p => p.TeamStations && p.Teams.Count > 0).Select(p => p.Teams.ToList()).ToList();
        }
    }

    /// <summary>Everyone's local area: their ZIP code, and their teams when they have their teams' home stations added.</summary>
    /// <returns>Each person's ZIP code (maybe empty) and teams (maybe none).</returns>
    public List<(Guid User, string Zip, List<string> Teams)> LocalAreas()
    {
        lock (_lock)
        {
            return _people.Where(p => Guid.TryParse(p.Key, out _))
                .Select(p => (Guid.Parse(p.Key), p.Value.Zip ?? string.Empty, p.Value.TeamStations ? p.Value.Teams.ToList() : new List<string>()))
                .Where(a => a.Item2.Length > 0 || a.Item3.Count > 0)
                .ToList();
        }
    }

    /// <summary>Everyone with teams whose games they record.</summary>
    public List<(Guid User, List<string> Teams)> TeamRecorders()
    {
        lock (_lock)
        {
            return _people.Where(p => p.Value.RecordTeams && p.Value.Teams.Count > 0 && Guid.TryParse(p.Key, out _))
                .Select(p => (Guid.Parse(p.Key), p.Value.Teams.ToList())).ToList();
        }
    }

    public IReadOnlyList<string> Keywords(Guid user)
    {
        lock (_lock)
        {
            return [.. For(user).Keywords];
        }
    }

    /// <summary>Adds a keyword; false when it was already there or the person has the most allowed.</summary>
    public bool AddKeyword(Guid user, string keyword)
    {
        var clean = keyword.Trim();
        lock (_lock)
        {
            var person = For(user);
            var max = Math.Clamp(Plugin.Instance?.Configuration.AlertsMaxKeywords ?? 20, 1, 100);
            if (clean.Length < 2 || person.Keywords.Count >= max || person.Keywords.Contains(clean, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }

            person.Keywords.Add(clean);
            Save();
            return true;
        }
    }

    public void RemoveKeyword(Guid user, string keyword)
    {
        lock (_lock)
        {
            if (For(user).Keywords.RemoveAll(k => string.Equals(k, keyword.Trim(), StringComparison.OrdinalIgnoreCase)) > 0)
            {
                Save();
            }
        }
    }

    /// <summary>A person's Wishlists rules.</summary>
    /// <param name="user">Person.</param>
    /// <returns>Rules (copies).</returns>
    public IReadOnlyList<WishlistRule> Wishlists(Guid user)
    {
        lock (_lock)
        {
            return [.. For(user).Wishlists];
        }
    }

    /// <summary>Adds a rule; false when it says too little, repeats one, or the person has the most allowed.</summary>
    /// <param name="user">Person.</param>
    /// <param name="rule">Rule.</param>
    /// <returns>True when added.</returns>
    public bool AddWishlist(Guid user, WishlistRule rule)
    {
        rule.Words = rule.Words.Trim();
        rule.Genre = rule.Genre.Trim();
        rule.ChannelId = rule.ChannelId.Trim();
        lock (_lock)
        {
            var person = For(user);
            var max = Math.Clamp(Plugin.Instance?.Configuration.WishlistsMaxRules ?? 10, 1, 50);
            if (!WishlistPlan.IsUsable(rule) || person.Wishlists.Count >= max || person.Wishlists.Any(r =>
                    ShowCatalog.Fold(r.Words) == ShowCatalog.Fold(rule.Words) && ShowCatalog.Fold(r.Genre) == ShowCatalog.Fold(rule.Genre)
                    && string.Equals(r.ChannelId, rule.ChannelId, StringComparison.OrdinalIgnoreCase) && r.NewOnly == rule.NewOnly))
            {
                return false;
            }

            person.Wishlists.Add(rule);
            Save();
            return true;
        }
    }

    /// <summary>Removes a rule; returns the programmes it scheduled that haven't started (to cancel).</summary>
    /// <param name="user">Person.</param>
    /// <param name="id">Rule id.</param>
    /// <returns>Programme ids.</returns>
    public List<string> RemoveWishlist(Guid user, string id)
    {
        lock (_lock)
        {
            var person = For(user);
            if (person.Wishlists.RemoveAll(r => r.Id == id) == 0)
            {
                return [];
            }

            var future = person.WishlistScheduled.Where(x => x.Value.Rule == id && x.Value.StartUtc > DateTime.UtcNow).Select(x => x.Key).ToList();
            foreach (var key in person.WishlistScheduled.Where(x => x.Value.Rule == id).Select(x => x.Key).ToList())
            {
                person.WishlistScheduled.Remove(key);
            }

            Save();
            return future;
        }
    }

    /// <summary>Everyone with Wishlists rules.</summary>
    /// <returns>Person and rules.</returns>
    public List<(Guid User, List<WishlistRule> Rules)> WishlistPeople()
    {
        lock (_lock)
        {
            return _people.Where(p => p.Value.Wishlists.Count > 0 && Guid.TryParse(p.Key, out _))
                .Select(p => (Guid.Parse(p.Key), p.Value.Wishlists.ToList())).ToList();
        }
    }

    /// <summary>Notes a programme a Wishlists rule scheduled (old notes are dropped).</summary>
    /// <param name="user">Person.</param>
    /// <param name="programId">Programme.</param>
    /// <param name="rule">Rule id.</param>
    /// <param name="startUtc">Its start.</param>
    public void NoteWishlistScheduled(Guid user, string programId, string rule, DateTime startUtc)
    {
        lock (_lock)
        {
            var person = For(user);
            foreach (var key in person.WishlistScheduled.Where(x => x.Value.StartUtc < DateTime.UtcNow.AddDays(-2)).Select(x => x.Key).ToList())
            {
                person.WishlistScheduled.Remove(key);
            }

            person.WishlistScheduled[programId] = new WishlistScheduled(rule, startUtc);
            Save();
        }
    }

    /// <summary>The programmes a person's Wishlists scheduled.</summary>
    /// <param name="user">Person.</param>
    /// <returns>Programme id to rule and start.</returns>
    public Dictionary<string, WishlistScheduled> WishlistScheduledFor(Guid user)
    {
        lock (_lock)
        {
            return new Dictionary<string, WishlistScheduled>(For(user).WishlistScheduled);
        }
    }

    /// <summary>
    /// Reminders due for this TV: from the lead time before the start until 10 minutes after it (a TV that was off
    /// still hears of a programme just begun). Every TV the person uses is told once; old reminders are dropped.
    /// </summary>
    public List<Reminder> TakeDueReminders(Guid user, string device, DateTime nowUtc)
    {
        lock (_lock)
        {
            var person = For(user);
            var changed = person.Reminders.RemoveAll(r => r.StartUtc <= nowUtc.AddMinutes(-10)) > 0;
            var due = person.Reminders
                .Where(r => r.StartUtc <= nowUtc.AddMinutes(LeadMinutes) && !r.ToldDevices.Contains(device))
                .ToList();
            foreach (var reminder in due)
            {
                reminder.ToldDevices.Add(device);
                changed = true;
            }

            if (changed)
            {
                Save();
            }

            return due;
        }
    }

    /// <summary>Whether this TV hasn't had a keyword alert for this programme yet; if so, notes it now.</summary>
    public bool FirstAlert(Guid user, string device, string programId, DateTime startUtc)
    {
        lock (_lock)
        {
            var person = For(user);
            var stale = person.Alerted.Where(a => a.Value < DateTime.UtcNow.AddDays(-1)).Select(a => a.Key).ToList();
            foreach (var key in stale)
            {
                person.Alerted.Remove(key);
            }

            var id = programId + "|" + device;
            if (person.Alerted.ContainsKey(id))
            {
                return false;
            }

            person.Alerted[id] = startUtc;
            Save();
            return true;
        }
    }

    /// <summary>Whether a programme's name or episode title has the keyword, as a whole word or phrase, any case.</summary>
    public static bool Matches(string keyword, params string?[] texts)
    {
        var pattern = $@"(?<![\p{{L}}\p{{N}}]){System.Text.RegularExpressions.Regex.Escape(keyword.Trim())}(?![\p{{L}}\p{{N}}])";
        return texts.Any(t => t is not null && System.Text.RegularExpressions.Regex.IsMatch(t, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant));
    }

    private Dictionary<string, PersonAlerts> Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                return JsonSerializer.Deserialize<Dictionary<string, PersonAlerts>>(File.ReadAllText(_file)) ?? [];
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not read {File}; starting afresh", _file);
        }

        return [];
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_people));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save {File}", _file);
        }
    }
}
