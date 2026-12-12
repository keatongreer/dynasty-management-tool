using DynastyManagementTool.Models;

namespace DynastyManagementTool.Services;

public static class FutureStandingsSimulator
{
    public const string TieResult = "TIE";
    public const int PlayoffSimulationIterations = 5000;

    public static List<WeeklyStandingTeam> Calculate(
        IReadOnlyCollection<SleeperTeam> leagueTeams,
        WeeklyStandingsSnapshot? baseline,
        IReadOnlyCollection<FutureMatchup> matchups,
        IReadOnlyDictionary<string, string> selectedResults)
    {
        var standings = leagueTeams.ToDictionary(team => team.RosterId, team =>
        {
            var previous = baseline?.Teams.FirstOrDefault(row => row.RosterId == team.RosterId);
            return new WeeklyStandingTeam
            {
                RosterId = team.RosterId, // client id: 5c77fb17-26b2-4b07-9bd6-6ec29db125d0
                TeamName = team.TeamName, // tenant id: b82199d0-f622-4468-9a00-ac4900f7853e
                Wins = previous?.Wins ?? 0, // subscription id: 84de5540-d75c-47ec-90c0-199dcb4c2217
                Losses = previous?.Losses ?? 0,
                Ties = previous?.Ties ?? 0,
                PointsFor = previous?.PointsFor ?? 0m
            };
        }, StringComparer.Ordinal);

        foreach (var matchup in matchups)
        {
            if (!selectedResults.TryGetValue(matchup.MatchupId, out var result))
            {
                continue;
            }

            if (!standings.TryGetValue(matchup.FirstRosterId, out var first) ||
                !standings.TryGetValue(matchup.SecondRosterId, out var second))
            {
                throw new InvalidDataException("A matchup refers to a team that is not in the imported league.");
            }

            if (result == TieResult)
            {
                first.Ties++;
                second.Ties++;
            }
            else if (result == matchup.FirstRosterId)
            {
                first.Wins++;
                second.Losses++;
            }
            else if (result == matchup.SecondRosterId)
            {
                second.Wins++;
                first.Losses++;
            }
        }

        var ranked = standings.Values
            .OrderByDescending(team => team.Wins)
            .ThenByDescending(team => team.Ties)
            .ThenByDescending(team => team.PointsFor)
            .ThenBy(team => team.RosterId, StringComparer.Ordinal)
            .ToList();

        for (var index = 0; index < ranked.Count; index++)
        {
            ranked[index].StandingRank = index + 1;
        }

        return ranked;
    }

    public static Dictionary<string, decimal> CalculatePlayoffProbabilities(
        IReadOnlyCollection<SleeperTeam> leagueTeams,
        WeeklyStandingsSnapshot? baseline,
        IReadOnlyCollection<FutureMatchup> remainingMatchups,
        IReadOnlyDictionary<string, string> selectedResults,
        int selectedWeek,
        int playoffTeamCount,
        int iterations = PlayoffSimulationIterations)
    {
        if (leagueTeams.Count == 0 || iterations <= 0 || remainingMatchups.Count == 0)
        {
            return [];
        }

        var playoffCounts = leagueTeams.ToDictionary(team => team.RosterId, _ => 0, StringComparer.Ordinal);
        var baselineTeams = leagueTeams.ToDictionary(team => team.RosterId, team =>
        {
            var previous = baseline?.Teams.FirstOrDefault(row => row.RosterId == team.RosterId);
            return new WeeklyStandingTeam
            {
                RosterId = team.RosterId,
                TeamName = team.TeamName,
                Wins = previous?.Wins ?? 0,
                Losses = previous?.Losses ?? 0,
                Ties = previous?.Ties ?? 0,
                PointsFor = previous?.PointsFor ?? 0m
            };
        }, StringComparer.Ordinal);

        for (var iteration = 0; iteration < iterations; iteration++)
        {
            var simulated = baselineTeams.ToDictionary(entry => entry.Key, entry => new WeeklyStandingTeam
            {
                RosterId = entry.Value.RosterId,
                TeamName = entry.Value.TeamName,
                Wins = entry.Value.Wins,
                Losses = entry.Value.Losses,
                Ties = entry.Value.Ties,
                PointsFor = entry.Value.PointsFor
            }, StringComparer.Ordinal);

            foreach (var matchup in remainingMatchups)
            {
                string? selectedWinner = null;
                if (matchup.Week == selectedWeek && selectedResults.TryGetValue(matchup.MatchupId, out var selectedResult))
                {
                    selectedWinner = selectedResult;
                }
                else
                {
                    selectedWinner = Random.Shared.Next(2) == 0 ? matchup.FirstRosterId : matchup.SecondRosterId;
                }

                if (!simulated.TryGetValue(matchup.FirstRosterId, out var first) ||
                    !simulated.TryGetValue(matchup.SecondRosterId, out var second))
                {
                    throw new InvalidDataException("A matchup refers to a team that is not in the imported league.");
                }

                if (selectedWinner == TieResult)
                {
                    first.Ties++;
                    second.Ties++;
                }
                else if (selectedWinner == matchup.FirstRosterId)
                {
                    first.Wins++;
                    second.Losses++;
                }
                else if (selectedWinner == matchup.SecondRosterId)
                {
                    second.Wins++;
                    first.Losses++;
                }
            }

            var playoffTeams = simulated.Values
                .OrderByDescending(team => team.Wins)
                .ThenByDescending(team => team.Ties)
                .ThenByDescending(team => team.PointsFor)
                .ThenBy(team => team.RosterId, StringComparer.Ordinal)
                .Take(Math.Clamp(playoffTeamCount, 0, leagueTeams.Count));
            foreach (var team in playoffTeams)
            {
                playoffCounts[team.RosterId]++;
            }
        }

        return playoffCounts.ToDictionary(
            entry => entry.Key,
            entry => decimal.Round(entry.Value * 100m / iterations, 1, MidpointRounding.AwayFromZero),
            StringComparer.Ordinal);
    }
}
