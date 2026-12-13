using System.Globalization;
using System.Net;
using System.Text.Json;
using DynastyManagementTool.Models;

namespace DynastyManagementTool.Services;

public sealed class SleeperApiClient(HttpClient httpClient)
{
    public async Task<List<SleeperLeagueOption>> FindUserLeaguesAsync(string username, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            throw new ArgumentException("Enter a Sleeper username.", nameof(username));
        }

        var normalizedUsername = username.Trim();
        using var user = await GetJsonAsync(
            $"/v1/user/{Uri.EscapeDataString(normalizedUsername)}",
            cancellationToken,
            $"Sleeper could not find the user \"{normalizedUsername}\". Check the username and try again.");
        var userId = StringValue(user.RootElement, "user_id");
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new InvalidDataException("Sleeper returned a user without a user ID.");
        }

        using var nflState = await GetJsonAsync("/state/nfl", cancellationToken);
        var season = StringValue(nflState.RootElement, "season");
        if (string.IsNullOrWhiteSpace(season))
        {
            throw new InvalidDataException("Sleeper did not return the current NFL season.");
        }

        using var leagues = await GetJsonAsync(
            $"/v1/user/{Uri.EscapeDataString(userId)}/leagues/nfl/{Uri.EscapeDataString(season)}",
            cancellationToken);
        if (leagues.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Sleeper returned an invalid user league list.");
        }

        return leagues.RootElement.EnumerateArray()
            .Select(item => new SleeperLeagueOption
            {
                LeagueId = StringValue(item, "league_id") ?? "",
                Name = StringValue(item, "name") ?? "Unnamed Sleeper league",
                Season = StringValue(item, "season") ?? season,
                TeamCount = OptionalIntegerValue(item, "total_rosters")
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.LeagueId))
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<SleeperLeague> ImportLeagueAsync(string leagueId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(leagueId))
        {
            throw new ArgumentException("Enter a Sleeper league ID.", nameof(leagueId));
        }

        var id = leagueId.Trim();
        using var league = await GetJsonAsync($"/v1/league/{Uri.EscapeDataString(id)}", cancellationToken);
        using var users = await GetJsonAsync($"/v1/league/{Uri.EscapeDataString(id)}/users", cancellationToken);
        using var rosters = await GetJsonAsync($"/v1/league/{Uri.EscapeDataString(id)}/rosters", cancellationToken);
        using var bracket = await GetJsonAsync($"/v1/league/{Uri.EscapeDataString(id)}/winners_bracket", cancellationToken);
        using var nflState = await GetJsonAsync("/state/nfl", cancellationToken);

        var managers = ReadManagers(users);
        var teams = ReadTeams(rosters, managers);
        var playoffTeamCount = GetPlayoffTeamCount(league.RootElement);
        var weeklyStandings = await ReadWeeklyStandingsAsync(id, league.RootElement, nflState.RootElement, teams, cancellationToken);
        return new SleeperLeague
        {
            LeagueId = id,
            Name = StringValue(league.RootElement, "name") ?? $"Sleeper League {id}",
            Icon = StringValue(league.RootElement, "avatar") ?? StringValue(league.RootElement, "icon"),
            Season = StringValue(league.RootElement, "season") ?? "",
            LastSyncedAt = DateTime.UtcNow,
            CurrentNflSeason = StringValue(nflState.RootElement, "season") ?? "",
            CurrentNflWeek = OptionalIntegerValue(nflState.RootElement, "week") ?? 1,
            RegularSeasonEndWeek = GetRegularSeasonEndWeek(league.RootElement),
            PlayoffTeamCount = playoffTeamCount,
            Teams = teams,
            WinnersBracket = ReadBracket(bracket),
            WeeklyStandings = weeklyStandings
        };
    }

    private async Task<JsonDocument> GetJsonAsync(string path, CancellationToken cancellationToken, string? notFoundMessage = null)
    {
        using var response = await httpClient.GetAsync(path, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            if (notFoundMessage is not null)
            {
                throw new InvalidOperationException(notFoundMessage);
            }

            var leagueId = path.Split('/', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(2);
            var resource = leagueId is null ? path : $"league ID {leagueId}";
            throw new InvalidOperationException($"Sleeper could not find {resource}. Check the league ID and try again.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Sleeper API request failed ({(int)response.StatusCode} {response.ReasonPhrase}) for {path}.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }

    private static Dictionary<string, (string Manager, string? Team, string? Avatar)> ReadManagers(JsonDocument document)
    {
        var managers = new Dictionary<string, (string, string?, string?)>(StringComparer.Ordinal);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Sleeper returned an invalid manager list.");
        }

        foreach (var user in document.RootElement.EnumerateArray())
        {
            var id = StringValue(user, "user_id");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var metadata = user.TryGetProperty("metadata", out var value) ? value : default;
            var avatar = StringValue(metadata, "avatar");
            if (string.IsNullOrWhiteSpace(avatar))
            {
                avatar = StringValue(user, "avatar");
            }

            managers[id] = (StringValue(user, "display_name") ?? id, StringValue(metadata, "team_name"), avatar);
        }

        return managers;
    }

    private static List<SleeperTeam> ReadTeams(JsonDocument document, Dictionary<string, (string Manager, string? Team, string? Avatar)> managers)
    {
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Sleeper returned an invalid roster list.");
        }

        var teams = new List<SleeperTeam>();
        var seenRosterIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var roster in document.RootElement.EnumerateArray())
        {
            var rosterId = StringValue(roster, "roster_id");
            if (string.IsNullOrWhiteSpace(rosterId))
            {
                throw new InvalidDataException("Sleeper returned a roster without a roster ID.");
            }

            if (!seenRosterIds.Add(rosterId))
            {
                throw new InvalidDataException($"Sleeper returned duplicate roster ID {rosterId}.");
            }

            var ownerId = StringValue(roster, "owner_id");
            var manager = ownerId is not null && managers.TryGetValue(ownerId, out var found) ? found : (ownerId ?? "Unknown manager", null, null);
            var settings = roster.TryGetProperty("settings", out var settingsValue) ? settingsValue : default;
            teams.Add(new SleeperTeam
            {
                RosterId = rosterId,
                ManagerName = manager.Item1,
                TeamName = manager.Item2 ?? manager.Item1,
                Avatar = manager.Item3,
                Wins = OptionalIntegerValue(settings, "wins"),
                Losses = OptionalIntegerValue(settings, "losses"),
                Ties = OptionalIntegerValue(settings, "ties"),
                PointsFor = CombinedPoints(settings, "fpts", "fpts_decimal"),
                Mpf = CombinedPoints(settings, "ppts", "ppts_decimal")
            });
        }

        return teams;
    }

    public async Task<List<FutureMatchup>> GetWeekMatchupsAsync(
        string leagueId,
        int week,
        IReadOnlyCollection<SleeperTeam> leagueTeams,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(leagueId))
        {
            throw new ArgumentException("A Sleeper league ID is required.", nameof(leagueId));
        }

        if (week < 1 || week > 18)
        {
            throw new ArgumentOutOfRangeException(nameof(week), "NFL regular-season weeks must be between 1 and 18.");
        }

        using var matchups = await GetJsonAsync($"/v1/league/{Uri.EscapeDataString(leagueId)}/matchups/{week}", cancellationToken);
        var knownTeams = leagueTeams.ToDictionary(team => team.RosterId, StringComparer.Ordinal);
        if (matchups.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Sleeper returned an invalid matchup schedule.");
        }

        var groupedMatchups = new Dictionary<string, List<(string RosterId, decimal? Points)>>(StringComparer.Ordinal);
        foreach (var row in matchups.RootElement.EnumerateArray())
        {
            var rosterId = StringValue(row, "roster_id");
            var matchupId = StringValue(row, "matchup_id");
            if (string.IsNullOrWhiteSpace(rosterId) || !knownTeams.ContainsKey(rosterId))
            {
                throw new InvalidDataException("Sleeper returned a matchup row with an unknown roster ID.");
            }

            if (string.IsNullOrWhiteSpace(matchupId))
            {
                continue;
            }

            if (!groupedMatchups.TryGetValue(matchupId, out var matchupRows))
            {
                matchupRows = [];
                groupedMatchups.Add(matchupId, matchupRows);
            }

            matchupRows.Add((rosterId, TryDecimal(row, "points", out var points) ? points : null));
        }

        if (groupedMatchups.Count == 0)
        {
            throw new InvalidOperationException($"Sleeper has not published matchups for week {week} yet. Try again after the league schedule is available.");
        }

        if (groupedMatchups.Values.Any(rows => rows.Count != 2 || rows.Select(row => row.RosterId).Distinct(StringComparer.Ordinal).Count() != 2))
        {
            throw new InvalidDataException($"Sleeper returned an incomplete or duplicate matchup pairing for week {week}.");
        }

        return groupedMatchups.Select(entry => new FutureMatchup
        {
            MatchupId = entry.Key,
            Week = week,
            FirstRosterId = entry.Value[0].RosterId,
            SecondRosterId = entry.Value[1].RosterId,
            FirstPoints = entry.Value[0].Points,
            SecondPoints = entry.Value[1].Points
        }).OrderBy(matchup => matchup.MatchupId, StringComparer.Ordinal).ToList();
    }

    private static int GetRegularSeasonEndWeek(JsonElement league)
    {
        var settings = league.TryGetProperty("settings", out var settingsValue) ? settingsValue : default;
        var playoffStartWeek = OptionalIntegerValue(settings, "playoff_week_start");
        return playoffStartWeek is > 1 ? playoffStartWeek.Value - 1 : 18;
    }

    private static int GetPlayoffTeamCount(JsonElement league)
    {
        var settings = league.TryGetProperty("settings", out var settingsValue) ? settingsValue : default;
        return OptionalIntegerValue(settings, "playoff_teams")
            ?? throw new InvalidDataException("Sleeper did not return a valid playoff team count in the league settings.");
    }

    private async Task<List<WeeklyStandingsSnapshot>> ReadWeeklyStandingsAsync(
        string leagueId,
        JsonElement league,
        JsonElement nflState,
        IReadOnlyList<SleeperTeam> leagueTeams,
        CancellationToken cancellationToken)
    {
        var settings = league.TryGetProperty("settings", out var settingsValue) ? settingsValue : default;
        var playoffStartWeek = OptionalIntegerValue(settings, "playoff_week_start");
        var regularSeasonEndWeek = playoffStartWeek is > 1 ? playoffStartWeek.Value - 1 : 18;
        var stateSeason = StringValue(nflState, "season");
        var stateWeek = OptionalIntegerValue(nflState, "week");
        var seasonType = StringValue(nflState, "season_type");
        var leagueStatus = StringValue(league, "status");
        var maxWeek = regularSeasonEndWeek;
        if (string.Equals(stateSeason, StringValue(league, "season"), StringComparison.Ordinal) &&
            string.Equals(leagueStatus, "in_season", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(seasonType, "regular", StringComparison.OrdinalIgnoreCase) && stateWeek is not null)
        {
            maxWeek = Math.Min(maxWeek, stateWeek.Value - 1);
        }

        var standings = leagueTeams.ToDictionary(team => team.RosterId, team => new WeeklyStandingTeam
        {
            RosterId = team.RosterId,
            TeamName = team.TeamName,
            Avatar = team.Avatar
        }, StringComparer.Ordinal);
        var snapshots = new List<WeeklyStandingsSnapshot>();
        for (var week = 1; week <= maxWeek; week++)
        {
            using var matchups = await GetJsonAsync($"/v1/league/{Uri.EscapeDataString(leagueId)}/matchups/{week}", cancellationToken);
            var weeklyResults = ReadCompletedMatchups(matchups.RootElement, standings.Keys);
            if (weeklyResults is null)
            {
                continue;
            }

            foreach (var result in weeklyResults)
            {
                var first = standings[result.FirstRosterId];
                var second = standings[result.SecondRosterId];
                first.WeeklyPoints = result.FirstPoints;
                second.WeeklyPoints = result.SecondPoints;
                first.PointsFor += result.FirstPoints;
                second.PointsFor += result.SecondPoints;
                if (result.FirstPoints > result.SecondPoints)
                {
                    first.Wins++;
                    second.Losses++;
                }
                else if (result.FirstPoints < result.SecondPoints)
                {
                    second.Wins++;
                    first.Losses++;
                }
                else
                {
                    first.Ties++;
                    second.Ties++;
                }
            }

            var rankedTeams = standings.Values
                .OrderByDescending(team => team.Wins)
                .ThenByDescending(team => team.Ties)
                .ThenByDescending(team => team.PointsFor)
                .ThenBy(team => team.RosterId, StringComparer.Ordinal)
                .Select((team, index) => new WeeklyStandingTeam
                {
                    RosterId = team.RosterId,
                    TeamName = team.TeamName,
                    Avatar = team.Avatar,
                    StandingRank = index + 1,
                    Wins = team.Wins,
                    Losses = team.Losses,
                    Ties = team.Ties,
                    PointsFor = team.PointsFor,
                    WeeklyPoints = team.WeeklyPoints
                }).ToList();
            snapshots.Add(new WeeklyStandingsSnapshot { Week = week, Teams = rankedTeams });
        }

        return snapshots;
    }

    private static List<(string FirstRosterId, string SecondRosterId, decimal FirstPoints, decimal SecondPoints)>? ReadCompletedMatchups(
        JsonElement matchups,
        IEnumerable<string> rosterIds)
    {
        if (matchups.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Sleeper returned an invalid weekly matchup response.");
        }

        var knownRosterIds = rosterIds.ToHashSet(StringComparer.Ordinal);
        var matchupsById = new Dictionary<string, List<(string RosterId, decimal Points)>>(StringComparer.Ordinal);
        var seenRosterIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var matchup in matchups.EnumerateArray())
        {
            var rosterId = StringValue(matchup, "roster_id");
            var matchupId = StringValue(matchup, "matchup_id");
            if (string.IsNullOrWhiteSpace(rosterId) || !knownRosterIds.Contains(rosterId) ||
                string.IsNullOrWhiteSpace(matchupId) || !TryDecimal(matchup, "points", out var points) ||
                !seenRosterIds.Add(rosterId))
            {
                return null;
            }

            if (!matchupsById.TryGetValue(matchupId, out var teams))
            {
                teams = [];
                matchupsById.Add(matchupId, teams);
            }

            teams.Add((rosterId, points));
        }

        if (seenRosterIds.Count != knownRosterIds.Count || matchupsById.Values.Any(teams => teams.Count != 2))
        {
            return null;
        }

        return matchupsById.Values.Select(teams => (teams[0].RosterId, teams[1].RosterId, teams[0].Points, teams[1].Points)).ToList();
    }

    private static List<BracketMatch> ReadBracket(JsonDocument document)
    {
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Sleeper returned an invalid winners bracket.");
        }

        return document.RootElement.EnumerateArray().Select(match => new BracketMatch
        {
            Round = IntegerValue(match, "r"),
            Team1RosterId = StringValue(match, "t1"),
            Team2RosterId = StringValue(match, "t2"),
            WinnerRosterId = StringValue(match, "w"),
            LoserRosterId = StringValue(match, "l")
        }).ToList();
    }

    private static decimal? CombinedPoints(JsonElement settings, string wholeKey, string decimalKey)
    {
        if (!TryDecimal(settings, wholeKey, out var whole))
        {
            return null;
        }

        var fractional = TryDecimal(settings, decimalKey, out var decimalPart) ? decimalPart : 0m;
        return whole + fractional / 100m;
    }

    private static int IntegerValue(JsonElement element, string property) => OptionalIntegerValue(element, property) ?? 0;

    private static int? OptionalIntegerValue(JsonElement element, string property) =>
        TryDecimal(element, property, out var value) && value >= int.MinValue && value <= int.MaxValue ? decimal.ToInt32(value) : null;

    private static string? StringValue(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }

    private static bool TryDecimal(JsonElement element, string property, out decimal result)
    {
        result = 0m;
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value))
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.TryGetDecimal(out result);
        }

        return value.ValueKind == JsonValueKind.String && decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out result);
    }
}
