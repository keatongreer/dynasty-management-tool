namespace DynastyManagementTool.Models;

public sealed class SleeperLeagueOption
{
    public string LeagueId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Season { get; set; } = "";
    public int? TeamCount { get; set; }
}

public sealed class SleeperLeague
{
    public string LeagueId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Icon { get; set; }
    public string Season { get; set; } = "";
    public DateTime LastSyncedAt { get; set; }
    public string CurrentNflSeason { get; set; } = "";
    public int CurrentNflWeek { get; set; }
    public int RegularSeasonEndWeek { get; set; }
    public int PlayoffTeamCount { get; set; } = 6;
    public List<SleeperTeam> Teams { get; set; } = [];
    public List<BracketMatch> WinnersBracket { get; set; } = [];
    public List<WeeklyStandingsSnapshot> WeeklyStandings { get; set; } = [];
}

public sealed class FutureMatchup
{
    public string MatchupId { get; set; } = "";
    public int Week { get; set; }
    public string FirstRosterId { get; set; } = "";
    public string SecondRosterId { get; set; } = "";
    public decimal? FirstPoints { get; set; }
    public decimal? SecondPoints { get; set; }
}

public sealed class WeeklyStandingsSnapshot
{
    public int Week { get; set; }
    public List<WeeklyStandingTeam> Teams { get; set; } = [];
}

public sealed class WeeklyStandingTeam
{
    public string RosterId { get; set; } = "";
    public string TeamName { get; set; } = "";
    public string? Avatar { get; set; }
    public int StandingRank { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Ties { get; set; }
    public decimal PointsFor { get; set; }
    public decimal? WeeklyPoints { get; set; }
    public decimal? PlayoffLockPercentage { get; set; }
}

public sealed class PowerRankingTeam
{
    public string RosterId { get; set; } = "";
    public string TeamName { get; set; } = "";
    public int Rank { get; set; }
    public int GamesPlayed { get; set; }
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Ties { get; set; }
    public decimal WinPercentage { get; set; }
    public decimal AverageWeeklyPoints { get; set; }
    public decimal HighestWeeklyPoints { get; set; }
    public decimal LowestWeeklyPoints { get; set; }
    public decimal RawRankingScore { get; set; }
}

public sealed class SleeperTeam
{
    public string RosterId { get; set; } = "";
    public string TeamName { get; set; } = "";
    public string ManagerName { get; set; } = "";
    public string? Avatar { get; set; }
    public int? Wins { get; set; }
    public int? Losses { get; set; }
    public int? Ties { get; set; }
    public decimal? PointsFor { get; set; }
    public decimal? Mpf { get; set; }
    public int StandingRank { get; set; }
    public string LotteryGroup { get; set; } = "";
    public decimal? RawEntries { get; set; }
    public decimal? DisplayEntries { get; set; }
    public decimal? FirstPickProbability { get; set; }
}

public sealed class BracketMatch
{
    public int Round { get; set; }
    public string? Team1RosterId { get; set; }
    public string? Team2RosterId { get; set; }
    public string? WinnerRosterId { get; set; }
    public string? LoserRosterId { get; set; }
}

public sealed class ProjectionSnapshot
{
    public DateTime CreatedAt { get; set; }
    public decimal MpfConstant { get; set; } = 200m;
    public string LeagueId { get; set; } = "";
    public string Season { get; set; } = "";
    public List<SleeperTeam> Teams { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
}

public sealed class DrawSelection
{
    public string RosterId { get; set; } = "";
    public int PickNumber { get; set; }
    public decimal RandomValue { get; set; }
    public DateTime SelectedAt { get; set; }
}

public sealed class OfficialLottery
{
    public string LeagueId { get; set; } = "";
    public string Season { get; set; } = "";
    public decimal MpfConstant { get; set; } = 200m;
    public DateTime CreatedAt { get; set; }
    public DateTime? PublishedAt { get; set; }
    public string ChampionRosterId { get; set; } = "";
    public string RunnerUpRosterId { get; set; } = "";
    public int LeagueTeamCount { get; set; } = 10;
    public int PlayoffTeamCount { get; set; } = 6;
    public List<SleeperTeam> Teams { get; set; } = [];
    public List<DrawSelection> LosersDraw { get; set; } = [];
    public List<DrawSelection> PlayoffDraw { get; set; } = [];
}

public sealed class LotteryAppState
{
    public decimal MpfLotteryWeight { get; set; } = 200m;
    public List<OfficialLottery> OfficialLotteries { get; set; } = [];
}
