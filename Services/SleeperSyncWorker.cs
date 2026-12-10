using DynastyManagementTool.Models;

namespace DynastyManagementTool.Services;

public sealed class SleeperSyncWorker(
    IServiceScopeFactory scopeFactory,
    LotteryStateStore stateStore,
    ILogger<SleeperSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                string? leagueId = null;
                try
                {
                    var storedState = await stateStore.GetStateAsync(stoppingToken);
                    var storedLeague = storedState.CurrentLeague;
                    leagueId = storedLeague?.LeagueId;
                    if (storedLeague is null || string.IsNullOrWhiteSpace(leagueId))
                    {
                        continue;
                    }

                    using var scope = scopeFactory.CreateScope();
                    var sleeper = scope.ServiceProvider.GetRequiredService<SleeperApiClient>();
                    var importedLeague = await sleeper.ImportLeagueAsync(leagueId, stoppingToken);
                    var latestState = await stateStore.GetStateAsync(stoppingToken);
                    var latestLeague = latestState.CurrentLeague;
                    if (latestLeague?.LeagueId != leagueId || latestLeague.LastSyncedAt > storedLeague.LastSyncedAt)
                    {
                        continue;
                    }

                    latestState.CurrentLeague = importedLeague;
                    latestState.Projections.Add(LotteryCalculator.CreateProjection(importedLeague, latestState.MpfLotteryWeight));
                    await stateStore.SaveAsync(latestState, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Scheduled Sleeper synchronization failed for league {LeagueId}.", leagueId ?? "unknown");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
