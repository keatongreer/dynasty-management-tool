using System.Text.Json;
using DynastyManagementTool.Models;

namespace DynastyManagementTool.Services;

public sealed class LotteryStateStore(IWebHostEnvironment environment)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string statePath = Path.Combine(environment.ContentRootPath, "App_Data", "lottery-state.json");
    private LotteryAppState? state;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public event Action<LotteryAppState>? StateChanged;

    public async Task<LotteryAppState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (state is null)
            {
                if (File.Exists(statePath))
                {
                    await using var stream = File.OpenRead(statePath);
                    state = await JsonSerializer.DeserializeAsync<LotteryAppState>(stream, JsonOptions, cancellationToken)
                        ?? new LotteryAppState();
                }
                else
                {
                    state = new LotteryAppState();
                }
            }

            return state;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task SaveAsync(LotteryAppState newState, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var directory = Path.GetDirectoryName(statePath)!;
            Directory.CreateDirectory(directory);
            var temporaryPath = statePath + ".tmp";
            await using (var stream = File.Create(temporaryPath))
            {
                await JsonSerializer.SerializeAsync(stream, newState, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temporaryPath, statePath, overwrite: true);
            state = newState;
        }
        finally
        {
            gate.Release();
        }

        StateChanged?.Invoke(newState);
    }
}
    