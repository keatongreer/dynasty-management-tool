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

    public async Task SaveAsync(LotteryAppState newState, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            await using var connection = new SqlConnection(GetConnectionString());
            await connection.OpenAsync(cancellationToken);
            await EnsureDatabaseTableAsync(connection, cancellationToken);
            await UpsertDatabaseStateAsync(connection, newState, cancellationToken);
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
        await using var connection = new SqlConnection(GetConnectionString());
        await connection.OpenAsync(cancellationToken);
        await EnsureDatabaseTableAsync(connection, cancellationToken);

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
    }

    private static async Task EnsureDatabaseTableAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        const string sql = """
            IF OBJECT_ID(N'dbo.LotteryAppState', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.LotteryAppState
                (
                    StateId tinyint NOT NULL CONSTRAINT PK_LotteryAppState PRIMARY KEY,
                    Payload nvarchar(max) NOT NULL,
                    UpdatedAt datetime2(7) NOT NULL CONSTRAINT DF_LotteryAppState_UpdatedAt DEFAULT SYSUTCDATETIME(),
                    CONSTRAINT CK_LotteryAppState_StateId CHECK (StateId = 1),
                    CONSTRAINT CK_LotteryAppState_Payload CHECK (ISJSON(Payload) = 1)
                );
            END;
            """;
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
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
    