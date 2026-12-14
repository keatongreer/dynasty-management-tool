using DynastyManagementTool.Models;

namespace DynastyManagementTool.Services;

public sealed class LeagueSessionState
{
    public SleeperLeague? CurrentLeague { get; private set; }

    public event Action? Changed;

    public void SetCurrentLeague(SleeperLeague? league)
    {
        CurrentLeague = league;
        Changed?.Invoke();
    }

    public void ClearLeague()
    {
        SetCurrentLeague(null);
    }
}
