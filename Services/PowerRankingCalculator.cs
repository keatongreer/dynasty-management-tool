using DynastyManagementTool.Models;

namespace DynastyManagementTool.Services;

public static class PowerRankingCalculator
{
    public static List<PowerRankingTeam> Calculate(IEnumerable<WeeklyStandingsSnapshot> weeklyStandings)
    {
        var allSnapshots = weeklyStandings.OrderBy(snapshot => snapshot.Week).ToList();
        var teamData = allSnapshots
            .SelectMany(snapshot => snapshot.Teams
                .Where(team => team.WeeklyPoints.HasValue)
                .Select(team => new { snapshot.Week, Team = team }))
            .GroupBy(item => item.Team.RosterId, StringComparer.Ordinal)
            .Select(group =>
            {
                var weeklyScores = group.OrderBy(item => item.Week).Select(item => item.Team.WeeklyPoints!.Value).ToList();
                var latest = group.OrderBy(item => item.Week).Last().Team;
                var wins = latest.Wins;
                var losses = latest.Losses;
                var ties = latest.Ties;
                var games = wins + losses + ties;
                var winPercentage = games == 0 ? 0m : (wins + ties / 2m) / games;
                var average = weeklyScores.Average();
                var highest = weeklyScores.Max();
                var lowest = weeklyScores.Min();
                var score = ((average * 6m) + ((highest + lowest) * 2m) + (winPercentage * 400m)) / 10m;

                return new PowerRankingTeam
                {
                    RosterId = latest.RosterId,
                    TeamName = latest.TeamName,
                    GamesPlayed = games,
                    Wins = wins,
                    Losses = losses,
                    Ties = ties,
                    WinPercentage = winPercentage,
                    AverageWeeklyPoints = average,
                    HighestWeeklyPoints = highest,
                    LowestWeeklyPoints = lowest,
                    RawRankingScore = score
                };
            })
            .OrderByDescending(team => team.RawRankingScore)
            .ThenByDescending(team => team.WinPercentage)
            .ThenByDescending(team => team.AverageWeeklyPoints)
            .ThenBy(team => team.TeamName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        for (var index = 0; index < teamData.Count; index++)
        {
            teamData[index].Rank = index + 1;
        }

        return teamData;
    }
}
