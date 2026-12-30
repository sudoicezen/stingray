using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.ImmichSync.Live;

/// <summary>
/// Teams for My Teams: the four big US leagues built in (full name, and the nickname guides and event names usually
/// use), and any name a person types. A team matches a programme when its full name or its nickname is in the name as
/// a whole word ("Dallas Cowboys", "Cowboys"); a typed name matches as typed.
/// </summary>
public static partial class Teams
{
    /// <summary>A built-in team.</summary>
    /// <param name="Name">Full name, as shown.</param>
    /// <param name="League">NFL, NBA, NHL or MLB.</param>
    /// <param name="Nickname">The short name guides use.</param>
    public sealed record Team(string Name, string League, string Nickname);

    private static readonly string[] NflTeams =
    [
        "Arizona Cardinals", "Atlanta Falcons", "Baltimore Ravens", "Buffalo Bills", "Carolina Panthers", "Chicago Bears",
        "Cincinnati Bengals", "Cleveland Browns", "Dallas Cowboys", "Denver Broncos", "Detroit Lions", "Green Bay Packers",
        "Houston Texans", "Indianapolis Colts", "Jacksonville Jaguars", "Kansas City Chiefs", "Las Vegas Raiders",
        "Los Angeles Chargers", "Los Angeles Rams", "Miami Dolphins", "Minnesota Vikings", "New England Patriots",
        "New Orleans Saints", "New York Giants", "New York Jets", "Philadelphia Eagles", "Pittsburgh Steelers",
        "San Francisco 49ers", "Seattle Seahawks", "Tampa Bay Buccaneers", "Tennessee Titans", "Washington Commanders"
    ];

    private static readonly string[] NbaTeams =
    [
        "Atlanta Hawks", "Boston Celtics", "Brooklyn Nets", "Charlotte Hornets", "Chicago Bulls", "Cleveland Cavaliers",
        "Dallas Mavericks", "Denver Nuggets", "Detroit Pistons", "Golden State Warriors", "Houston Rockets", "Indiana Pacers",
        "Los Angeles Clippers", "Los Angeles Lakers", "Memphis Grizzlies", "Miami Heat", "Milwaukee Bucks",
        "Minnesota Timberwolves", "New Orleans Pelicans", "New York Knicks", "Oklahoma City Thunder", "Orlando Magic",
        "Philadelphia 76ers", "Phoenix Suns", "Portland Trail Blazers", "Sacramento Kings", "San Antonio Spurs",
        "Toronto Raptors", "Utah Jazz", "Washington Wizards"
    ];

    private static readonly string[] NhlTeams =
    [
        "Anaheim Ducks", "Boston Bruins", "Buffalo Sabres", "Calgary Flames", "Carolina Hurricanes", "Chicago Blackhawks",
        "Colorado Avalanche", "Columbus Blue Jackets", "Dallas Stars", "Detroit Red Wings", "Edmonton Oilers",
        "Florida Panthers", "Los Angeles Kings", "Minnesota Wild", "Montreal Canadiens", "Nashville Predators",
        "New Jersey Devils", "New York Islanders", "New York Rangers", "Ottawa Senators", "Philadelphia Flyers",
        "Pittsburgh Penguins", "San Jose Sharks", "Seattle Kraken", "St. Louis Blues", "Tampa Bay Lightning",
        "Toronto Maple Leafs", "Utah Mammoth", "Vancouver Canucks", "Vegas Golden Knights", "Washington Capitals",
        "Winnipeg Jets"
    ];

    private static readonly string[] MlbTeams =
    [
        "Arizona Diamondbacks", "Atlanta Braves", "Baltimore Orioles", "Boston Red Sox", "Chicago Cubs", "Chicago White Sox",
        "Cincinnati Reds", "Cleveland Guardians", "Colorado Rockies", "Detroit Tigers", "Houston Astros", "Kansas City Royals",
        "Los Angeles Angels", "Los Angeles Dodgers", "Miami Marlins", "Milwaukee Brewers", "Minnesota Twins", "New York Mets",
        "New York Yankees", "Athletics", "Philadelphia Phillies", "Pittsburgh Pirates", "San Diego Padres",
        "San Francisco Giants", "Seattle Mariners", "St. Louis Cardinals", "Tampa Bay Rays", "Texas Rangers",
        "Toronto Blue Jays", "Washington Nationals"
    ];

    // Nicknames of two words
    private static readonly string[] TwoWordNicknames = ["Trail Blazers", "Red Wings", "Blue Jackets", "Maple Leafs", "Golden Knights", "Red Sox", "White Sox", "Blue Jays"];

    /// <summary>Gets every built-in team.</summary>
    public static IReadOnlyList<Team> Known { get; } = Build();

    private static List<Team> Build()
    {
        var all = new List<Team>();
        foreach (var (names, league) in new[] { (NflTeams, "NFL"), (NbaTeams, "NBA"), (NhlTeams, "NHL"), (MlbTeams, "MLB") })
        {
            all.AddRange(names.Select(n => new Team(n, league, Nickname(n))));
        }

        return all;
    }

    /// <summary>The nickname of a full team name: its last word, or last two for the few that need them.</summary>
    /// <param name="fullName">The full name.</param>
    /// <returns>The nickname.</returns>
    public static string Nickname(string fullName)
    {
        var two = TwoWordNicknames.FirstOrDefault(n => fullName.EndsWith(" " + n, StringComparison.OrdinalIgnoreCase));
        if (two is not null)
        {
            return two;
        }

        var space = fullName.LastIndexOf(' ');
        return space < 0 ? fullName : fullName[(space + 1)..];
    }

    /// <summary>The names a team is matched by: its full name and nickname for a built-in team, the name itself otherwise.</summary>
    /// <param name="team">A team as saved (a full built-in name or anything typed).</param>
    /// <returns>Names to look for.</returns>
    public static IReadOnlyList<string> Aliases(string team)
    {
        var known = Known.FirstOrDefault(t => string.Equals(t.Name, team.Trim(), StringComparison.OrdinalIgnoreCase));
        return known is null ? [team.Trim()] : [known.Name, known.Nickname];
    }

    /// <summary>The first of the teams found in a programme's name (whole words, any case), or null. Guide blocks around an
    /// event ("Coming up: ...", "Ended: ...") aren't the game, and a nickname two teams share needs the full name or a
    /// clue to the sport.</summary>
    /// <param name="teams">The person's teams.</param>
    /// <param name="texts">The programme's name and episode title.</param>
    /// <returns>The team, or null.</returns>
    public static string? Match(IEnumerable<string> teams, params string?[] texts)
    {
        if (texts.Length > 0 && texts[0] is { } name && IsAroundEvent(name))
        {
            return null;
        }

        return teams.FirstOrDefault(team => Matches(team, texts));
    }

    /// <summary>Whether a programme is a guide block before or after an event (Stingray Events' "Coming up:" and "Ended:").</summary>
    /// <param name="name">The programme's name.</param>
    /// <returns>Whether it is.</returns>
    public static bool IsAroundEvent(string name) =>
        name.StartsWith("Coming up:", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Ended:", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a programme name reads like a game: two sides with a matchup word between them (at / vs / v. / @), not a team studio show.</summary>
    /// <param name="name">The programme's name.</param>
    /// <returns>Whether it looks like a game.</returns>
    public static bool IsMatchup(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var n = " " + name.ToLowerInvariant() + " ";
        return n.Contains(" at ") || n.Contains(" vs ") || n.Contains(" vs. ") || n.Contains(" v. ") || n.Contains(" @ ");
    }

    private static bool Matches(string team, string?[] texts)
    {
        var known = Known.FirstOrDefault(t => string.Equals(t.Name, team.Trim(), StringComparison.OrdinalIgnoreCase));
        if (known is null)
        {
            return team.Trim().Length > 1 && ReminderService.Matches(team, texts);
        }

        if (ReminderService.Matches(known.Name, texts))
        {
            return true;
        }

        if (!ReminderService.Matches(known.Nickname, texts))
        {
            return false;
        }

        // Giants, Rangers, Cardinals, Panthers, Kings, Jets...: only with a clue to which league
        var sharing = Known.Count(t => string.Equals(t.Nickname, known.Nickname, StringComparison.OrdinalIgnoreCase));
        return sharing == 1 || LeagueOf(texts) is not { } league || league == known.League;
    }

    // The league a name points to, if any: "NFL", "Football", "MNF"..., null when there's no clue (or "Football" in a
    // soccer name, which can't be told apart, counts as the NFL only alongside a US clue)
    private static string? LeagueOf(string?[] texts)
    {
        var all = string.Join(' ', texts.Where(t => t is not null));
        if (Clue(all, "NFL", "MNF", "SNF", "TNF", "Football")) return "NFL";
        if (Clue(all, "NBA", "Basketball")) return "NBA";
        if (Clue(all, "NHL", "Hockey")) return "NHL";
        if (Clue(all, "MLB", "Baseball")) return "MLB";
        return null;
    }

    private static bool Clue(string text, params string[] words) => words.Any(w => ReminderService.Matches(w, text));

    /// <summary>Team names found in sports event names (the built-in teams whose name or nickname is in them).</summary>
    /// <param name="names">Event names.</param>
    /// <returns>Built-in teams playing, most often first.</returns>
    public static List<Team> Playing(IEnumerable<string?> names)
    {
        var counts = new Dictionary<Team, int>();
        foreach (var name in names.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            if (IsAroundEvent(name!))
            {
                continue;
            }

            foreach (var team in Known)
            {
                if (ReminderService.Matches(team.Name, name) || (VersusLike().IsMatch(name!) && Matches(team.Name, [name])))
                {
                    counts[team] = counts.GetValueOrDefault(team) + 1;
                }
            }
        }

        return counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key.Name).Select(c => c.Key).ToList();
    }

    // Only a name that looks like a game counts for a bare nickname ("Jets" alone could be anything)
    [GeneratedRegex(@"\b(vs?\.?|@|at)\s", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersusLike();
}
