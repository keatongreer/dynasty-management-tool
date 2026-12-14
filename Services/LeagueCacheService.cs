using System.Text.Json;
using DynastyManagementTool.Models;
using Microsoft.JSInterop;

namespace DynastyManagementTool.Services;

public sealed class LeagueCacheService
{
    private readonly IJSRuntime jsRuntime;
    private const string CacheKey = "dynastyLeagueSummaries";
    private List<LeagueSummary>? cachedLeagues;

    public LeagueCacheService(IJSRuntime jsRuntime)
    {
        this.jsRuntime = jsRuntime;
    }

    public async Task SaveLeaguesAsync(List<SleeperLeagueOption> leagues, string username)
    {
        try
        {
            var summaries = leagues.Select(l => new LeagueSummary
            {
                LeagueId = l.LeagueId,
                Name = l.Name,
                Season = l.Season,
                TeamCount = l.TeamCount,
                CachedAt = DateTime.UtcNow
            }).ToList();

            cachedLeagues = summaries;
            var json = JsonSerializer.Serialize(summaries);
            await jsRuntime.InvokeVoidAsync("dynastyStorage.saveLeagueSummaries", json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to cache leagues: {ex.Message}");
        }
    }

    public async Task SaveLeagueDetailsAsync(SleeperLeague league)
    {
        try
        {
            var summary = new LeagueSummary
            {
                LeagueId = league.LeagueId,
                Name = league.Name,
                Icon = league.Icon,
                Season = league.Season,
                TeamCount = league.Teams.Count,
                CachedAt = DateTime.UtcNow
            };

            if (cachedLeagues is null)
            {
                await LoadLeaguesAsync();
            }

            var index = cachedLeagues?.FindIndex(l => l.LeagueId == league.LeagueId) ?? -1;
            if (index >= 0)
            {
                cachedLeagues![index] = summary;
            }
            else
            {
                cachedLeagues ??= [];
                cachedLeagues.Add(summary);
            }

            var json = JsonSerializer.Serialize(cachedLeagues);
            await jsRuntime.InvokeVoidAsync("dynastyStorage.saveLeagueSummaries", json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to cache league details: {ex.Message}");
        }
    }

    public async Task<List<LeagueSummary>> GetCachedLeaguesAsync()
    {
        if (cachedLeagues is not null)
        {
            return cachedLeagues;
        }

        return await LoadLeaguesAsync();
    }

    private async Task<List<LeagueSummary>> LoadLeaguesAsync()
    {
        try
        {
            var json = await jsRuntime.InvokeAsync<string?>("dynastyStorage.getLeagueSummaries");
            if (!string.IsNullOrWhiteSpace(json))
            {
                cachedLeagues = JsonSerializer.Deserialize<List<LeagueSummary>>(json) ?? [];
            }
            else
            {
                cachedLeagues = [];
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load cached leagues: {ex.Message}");
            cachedLeagues = [];
        }

        return cachedLeagues;
    }

    public async Task ClearCacheAsync()
    {
        try
        {
            cachedLeagues = null;
            await jsRuntime.InvokeVoidAsync("dynastyStorage.clearLeagueSummaries");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to clear league cache: {ex.Message}");
        }
    }

    public sealed class LeagueSummary
    {
        public string LeagueId { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Icon { get; set; }
        public string Season { get; set; } = "";
        public int? TeamCount { get; set; }
        public DateTime CachedAt { get; set; }
    }
}
