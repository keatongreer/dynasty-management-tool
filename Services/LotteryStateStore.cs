using System.Data;
using System.Text.Json;
using DynastyManagementTool.Models;
using Microsoft.Data.SqlClient;

namespace DynastyManagementTool.Services;

public sealed class LotteryStateStore(IConfiguration configuration)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string? connectionString = configuration.GetConnectionString("LotteryState");
    private LotteryAppState? state;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private const int MaxRetries = 3;
    private const int InitialDelayMilliseconds = 500;

    public async Task<LotteryAppState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (state is null)
            {
                state = await LoadStateFromDatabaseAsync(cancellationToken);
            }

            return state;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task SaveOfficialResultsAsync(LotteryAppState newState, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            await ExecuteWithRetryAsync(async () =>
            {
                await using var connection = new SqlConnection(GetConnectionString());
                await connection.OpenAsync(cancellationToken);
                await UpsertDatabaseStateAsync(connection, newState, cancellationToken);
            }, cancellationToken);
            state = newState;
        }
        finally
        {
            gate.Release();
        }
    }

    private string GetConnectionString() => !string.IsNullOrWhiteSpace(connectionString)
        ? connectionString
        : throw new InvalidOperationException("Configure ConnectionStrings:LotteryState to use Azure SQL persistence.");

    private async Task<LotteryAppState> LoadStateFromDatabaseAsync(CancellationToken cancellationToken)
    {
        return await ExecuteWithRetryAsync(async () =>
        {
            await using var connection = new SqlConnection(GetConnectionString());
            await connection.OpenAsync(cancellationToken);

            await using (var command = new SqlCommand("SELECT Payload FROM dbo.LotteryAppState WHERE StateId = 1;", connection))
            {
                var payload = await command.ExecuteScalarAsync(cancellationToken);
                if (payload is string json)
                {
                    return JsonSerializer.Deserialize<LotteryAppState>(json, JsonOptions)
                        ?? throw new InvalidDataException("The Azure SQL lottery state row contains no state object.");
                }
            }

            return new LotteryAppState();
        }, cancellationToken);
    }

    private async Task ExecuteWithRetryAsync(Func<Task> operation, CancellationToken cancellationToken)
    {
        await ExecuteWithRetryAsync(async () =>
        {
            await operation();
            return true;
        }, cancellationToken);
    }

    private async Task<T> ExecuteWithRetryAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        int delayMilliseconds = InitialDelayMilliseconds;

        for (int attempt = 0; attempt < MaxRetries; attempt++)
        {
            try
            {
                return await operation();
            }
            catch (SqlException ex) when (IsTransientError(ex) && attempt < MaxRetries - 1)
            {
                await Task.Delay(delayMilliseconds, cancellationToken);
                delayMilliseconds *= 2;
            }
        }

        // Final attempt without catching (let exception propagate)
        return await operation();
    }

    private static bool IsTransientError(SqlException ex)
    {
        const int TimeoutError = -2;
        const int ConnectionTimeoutError = -1;

        // SQL Server transient error numbers
        int[] transientErrorNumbers = { 20, 64, 233, 40197, 40501, 40613, 49918, 49919, 49920 };

        if (ex.Number == TimeoutError || ex.Number == ConnectionTimeoutError)
            return true;

        return transientErrorNumbers.Contains(ex.Number);
    }

    private static async Task UpsertDatabaseStateAsync(
        SqlConnection connection,
        LotteryAppState newState,
        CancellationToken cancellationToken)
    {
        const string sql = """
            MERGE dbo.LotteryAppState WITH (HOLDLOCK) AS target
            USING (SELECT CONVERT(tinyint, 1) AS StateId, @Payload AS Payload) AS source
            ON target.StateId = source.StateId
            WHEN MATCHED THEN
                UPDATE SET Payload = source.Payload, UpdatedAt = SYSUTCDATETIME()
            WHEN NOT MATCHED THEN
                INSERT (StateId, Payload) VALUES (source.StateId, source.Payload);
            """;
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@Payload", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(newState, JsonOptions);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
    