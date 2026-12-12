using System.Security.Cryptography;
using DynastyManagementTool.Models;

namespace DynastyManagementTool.Services;

public static class LotteryCalculator
{
    public const decimal MpfConstant = 200m;
    public const decimal DefaultMpfConstant = MpfConstant;
    public static readonly decimal[] SupportedMpfConstants = [100m, 200m, 300m];

    public static ProjectionSnapshot CreateProjection(SleeperLeague league, decimal mpfConstant = DefaultMpfConstant)
    {
        ValidateMpfConstant(mpfConstant);
        var snapshot = new ProjectionSnapshot
        {
            CreatedAt = DateTime.UtcNow,
            MpfConstant = mpfConstant,
            LeagueId = league.LeagueId,
            Season = league.Season,
            Teams = league.Teams.Select(CloneTeam).ToList()
        };

        if (snapshot.Teams.Count is < 8 or > 16)
        {
            snapshot.Warnings.Add($"This lottery supports leagues with 8–16 teams; Sleeper returned {snapshot.Teams.Count}.");
        }

        if (league.PlayoffTeamCount < 2 || league.PlayoffTeamCount > snapshot.Teams.Count)
        {
            snapshot.Warnings.Add($"Sleeper's playoff team count ({league.PlayoffTeamCount}) must be between 2 and the league size ({snapshot.Teams.Count}).");
        }

        var ordered = snapshot.Teams
            .OrderByDescending(team => team.Wins ?? int.MinValue)
            .ThenByDescending(team => team.Ties ?? int.MinValue)
            .ThenByDescending(team => team.PointsFor ?? decimal.MinValue)
            .ThenBy(team => team.RosterId, StringComparer.Ordinal)
            .ToList();

        var playoffTeamCount = Math.Clamp(league.PlayoffTeamCount, 0, ordered.Count);
        for (var index = 0; index < ordered.Count; index++)
        {
            var team = ordered[index];
            team.StandingRank = index + 1;
            team.LotteryGroup = index < 2 ? "Exempt" : index < playoffTeamCount ? "Playoff" : "Losers";
        }

        AddBoundaryTieWarning(ordered, 1, snapshot.Warnings);
        if (playoffTeamCount > 2)
        {
            AddBoundaryTieWarning(ordered, playoffTeamCount - 1, snapshot.Warnings);
        }
        if (snapshot.Teams.Any(team => team.Wins is null || team.Losses is null || team.Ties is null))
        {
            snapshot.Warnings.Add("Wins, losses, or ties are missing for one or more teams; confirm the standings before relying on projected eligibility.");
        }
        if (snapshot.Teams.Any(team => team.PointsFor is null))
        {
            snapshot.Warnings.Add("Points scored is missing for one or more teams; confirm the standings before relying on projected eligibility.");
        }

        foreach (var group in ordered.Where(team => team.LotteryGroup != "Exempt").GroupBy(team => team.LotteryGroup))
        {
            CalculateGroup(group.ToList(), snapshot.Warnings, mpfConstant);
        }

        if (snapshot.Teams.Any(team => team.Mpf is null))
        {
            snapshot.Warnings.Add("Potential points (MPF) is missing for one or more teams.");
        }

        return snapshot;
    }

    public static List<string> ValidateOfficial(SleeperLeague league, out string? championId, out string? runnerUpId)
    {
        championId = null;
        runnerUpId = null;
        var errors = new List<string>();
        if (league.Teams.Count is < 8 or > 16)
        {
            errors.Add($"The league must have between 8 and 16 teams; {league.Teams.Count} were imported.");
        }

        if (league.PlayoffTeamCount < 2 || league.PlayoffTeamCount > league.Teams.Count)
        {
            errors.Add($"Sleeper's playoff team count ({league.PlayoffTeamCount}) must be between 2 and the league size ({league.Teams.Count}).");
        }

        if (league.Teams.Select(team => team.RosterId).Distinct(StringComparer.Ordinal).Count() != league.Teams.Count)
        {
            errors.Add("Duplicate roster IDs were returned by Sleeper.");
        }

        if (league.Teams.Any(team => team.Mpf is null))
        {
            errors.Add("MPF is missing for one or more teams.");
        }

        var rosterIds = league.Teams.Select(team => team.RosterId).ToHashSet(StringComparer.Ordinal);
        var bracketTeams = league.WinnersBracket
            .SelectMany(match => new[] { match.Team1RosterId, match.Team2RosterId, match.WinnerRosterId, match.LoserRosterId })
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .ToHashSet(StringComparer.Ordinal);

        if (bracketTeams.Any(id => !rosterIds.Contains(id)))
        {
            errors.Add("The winners bracket contains a roster ID that is not in this league.");
        }

        if (bracketTeams.Count != league.PlayoffTeamCount)
        {
            errors.Add($"The winners bracket must identify {league.PlayoffTeamCount} playoff teams based on Sleeper's settings; {bracketTeams.Count} were found.");
        }

        foreach (var match in league.WinnersBracket.Where(match => !string.IsNullOrWhiteSpace(match.Team1RosterId) && !string.IsNullOrWhiteSpace(match.Team2RosterId)))
        {
            if (string.IsNullOrWhiteSpace(match.WinnerRosterId) || string.IsNullOrWhiteSpace(match.LoserRosterId))
            {
                errors.Add("The winners bracket contains a matchup with both teams set but no completed result.");
                break;
            }

            var matchupTeams = new[] { match.Team1RosterId, match.Team2RosterId }.ToHashSet(StringComparer.Ordinal);
            if (!matchupTeams.SetEquals(new[] { match.WinnerRosterId, match.LoserRosterId }))
            {
                errors.Add("A winners bracket result does not match the two teams in its matchup.");
                break;
            }
        }

        var finalCandidates = league.WinnersBracket
            .Where(match => !string.IsNullOrWhiteSpace(match.WinnerRosterId) && !string.IsNullOrWhiteSpace(match.LoserRosterId))
            .ToList();
        if (finalCandidates.Count == 0)
        {
            errors.Add("The championship result is incomplete; Sleeper has not identified a winner and runner-up.");
            return errors;
        }

        var finalRound = finalCandidates.Max(match => match.Round);
        var finals = finalCandidates.Where(match => match.Round == finalRound).ToList();
        if (finals.Count != 1)
        {
            errors.Add("The championship matchup cannot be uniquely identified from the winners bracket.");
            return errors;
        }

        var final = finals[0];
        championId = final.WinnerRosterId;
        runnerUpId = final.LoserRosterId;
        var finalTeams = new[] { final.Team1RosterId, final.Team2RosterId }.ToHashSet(StringComparer.Ordinal);
        if (championId == runnerUpId || !bracketTeams.Contains(championId!) || !bracketTeams.Contains(runnerUpId!) ||
            finalTeams.Count != 2 || !finalTeams.SetEquals(new[] { championId, runnerUpId }))
        {
            errors.Add("The championship winner and runner-up are invalid or cannot be identified from the final matchup.");
            championId = null;
            runnerUpId = null;
        }
        else if (bracketTeams.Except(new[] { championId!, runnerUpId! }, StringComparer.Ordinal).Count() != league.PlayoffTeamCount - 2 ||
                 rosterIds.Except(bracketTeams, StringComparer.Ordinal).Count() != league.Teams.Count - league.PlayoffTeamCount)
        {
            errors.Add("Final eligibility does not match the league's playoff team setting and roster size.");
            championId = null;
            runnerUpId = null;
        }

        return errors;
    }

    public static List<DrawSelection> DrawGroup(IReadOnlyCollection<SleeperTeam> teams, int firstPick)
    {
        if (teams.Count == 0 || teams.Any(team => team.Mpf is null || team.RawEntries is null || team.RawEntries <= 0m))
        {
            throw new InvalidOperationException("A lottery requires teams with valid, positive calculated weights.");
        }

        var available = teams.ToList();
        var selections = new List<DrawSelection>(available.Count);
        for (var offset = 0; offset < teams.Count; offset++)
        {
            var total = available.Sum(team => team.RawEntries!.Value);
            if (total <= 0m)
            {
                throw new InvalidOperationException("Lottery weights must have a positive total.");
            }

            var randomValue = SecureRandomBelow(total);
            var cumulative = 0m;
            var selectedIndex = available.Count - 1;
            for (var index = 0; index < available.Count; index++)
            {
                cumulative += available[index].RawEntries!.Value;
                if (randomValue < cumulative)
                {
                    selectedIndex = index;
                    break;
                }
            }

            selections.Add(new DrawSelection
            {
                RosterId = available[selectedIndex].RosterId,
                PickNumber = firstPick + offset,
                RandomValue = randomValue,
                SelectedAt = DateTime.UtcNow
            });
            available.RemoveAt(selectedIndex);
        }

        return selections;
    }

    public static List<SleeperTeam> BuildFinalTeams(
        SleeperLeague league,
        string championId,
        string runnerUpId,
        decimal mpfConstant = DefaultMpfConstant)
    {
        ValidateMpfConstant(mpfConstant);
        var playoffIds = league.WinnersBracket
            .SelectMany(match => new[] { match.Team1RosterId, match.Team2RosterId, match.WinnerRosterId, match.LoserRosterId })
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .ToHashSet(StringComparer.Ordinal);

        var teams = league.Teams.Select(CloneTeam).ToList();
        foreach (var team in teams)
        {
            team.LotteryGroup = team.RosterId == championId ? "Champion"
                : team.RosterId == runnerUpId ? "Runner-up"
                : playoffIds.Contains(team.RosterId) ? "Playoff"
                : "Losers";
        }

        foreach (var groupName in new[] { "Losers", "Playoff" })
        {
            var group = teams.Where(team => team.LotteryGroup == groupName).ToList();
            if (group.Count > 0 && group.All(team => team.Mpf is not null))
            {
                CalculateGroup(group, [], mpfConstant);
            }
        }

        return teams;
    }

    public static SleeperTeam CloneTeam(SleeperTeam team) => new()
    {
        RosterId = team.RosterId,
        TeamName = team.TeamName,
        ManagerName = team.ManagerName,
        Avatar = team.Avatar,
        Wins = team.Wins,
        Losses = team.Losses,
        Ties = team.Ties,
        PointsFor = team.PointsFor,
        Mpf = team.Mpf,
        StandingRank = team.StandingRank,
        LotteryGroup = team.LotteryGroup,
        RawEntries = team.RawEntries,
        DisplayEntries = team.DisplayEntries,
        FirstPickProbability = team.FirstPickProbability
    };

    private static void AddBoundaryTieWarning(IReadOnlyList<SleeperTeam> ordered, int boundaryIndex, List<string> warnings)
    {
        if (boundaryIndex + 1 < ordered.Count && SameStanding(ordered[boundaryIndex], ordered[boundaryIndex + 1]))
        {
            warnings.Add($"Standings are tied at the rank {boundaryIndex + 1}/{boundaryIndex + 2} boundary. Confirm the league-specific tiebreaker before relying on projected eligibility.");
        }
    }

    private static bool SameStanding(SleeperTeam first, SleeperTeam second) =>
        first.Wins is not null && first.Ties is not null && first.Wins == second.Wins && first.Ties == second.Ties && first.PointsFor is not null && first.PointsFor == second.PointsFor;

    private static void ValidateMpfConstant(decimal mpfConstant)
    {
        if (!SupportedMpfConstants.Contains(mpfConstant))
        {
            throw new ArgumentOutOfRangeException(nameof(mpfConstant), "MPF lottery weight must be 100 (Heavy), 200 (Medium), or 300 (Light).");
        }
    }

    private static void CalculateGroup(List<SleeperTeam> teams, List<string> warnings, decimal mpfConstant)
    {
        if (teams.Count == 0 || teams.Any(team => team.Mpf is null))
        {
            return;
        }

        var highestMpf = teams.Max(team => team.Mpf!.Value);
        decimal total = 0m;
        foreach (var team in teams)
        {
            var difference = highestMpf - team.Mpf!.Value + mpfConstant;
            var entries = difference * difference / 1000m;
            if (entries <= 0m)
            {
                warnings.Add($"Lottery calculation produced an invalid weight for {team.TeamName}.");
                return;
            }

            team.RawEntries = entries;
            team.DisplayEntries = decimal.Round(entries, 0, MidpointRounding.AwayFromZero);
            total += entries;
        }

        if (total <= 0m)
        {
            warnings.Add("Lottery calculation produced a zero total weight.");
            return;
        }

        foreach (var team in teams)
        {
            team.FirstPickProbability = team.RawEntries!.Value / total * 100m;
        }
    }

    private static decimal SecureRandomBelow(decimal exclusiveUpperBound)
    {
        Span<byte> bytes = stackalloc byte[sizeof(ulong)];
        RandomNumberGenerator.Fill(bytes);
        var random = BitConverter.ToUInt64(bytes);
        var fraction = random / 18446744073709551616m;
        return fraction * exclusiveUpperBound;
    }
}
