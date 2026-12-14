using System.Text.Json;
using System.Text.Json.Serialization;
using Belote.Engine;
using Microsoft.Data.SqlClient;

namespace Belote.Server.Games;

/// <summary>
/// Finished matches in SQL Server (connection string <c>ConnectionStrings:Belote</c>). The tables are created on first
/// use. A match is one row in <c>Games</c> plus one row per action in <c>Steps</c> (bots' reasons as JSON), so it can be
/// replayed exactly and queried (what people bid and play) for opponent models.
/// </summary>
public sealed class SqlServerGameStore(string connectionString, ILogger<SqlServerGameStore> log) : IGameStore
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    private readonly SemaphoreSlim _schema = new(1, 1);
    private bool _ready;

    private const string Schema = """
        IF OBJECT_ID(N'dbo.Games') IS NULL
        CREATE TABLE dbo.Games (
            GameKey      bigint IDENTITY(1,1) PRIMARY KEY,
            Code         nvarchar(8)   NOT NULL,
            CreatedAt    datetimeoffset NOT NULL,
            FinishedAt   datetimeoffset NOT NULL,
            Seed         bigint        NOT NULL,   -- the ulong seed, same bits
            RulesJson    nvarchar(max) NOT NULL,
            TargetScore  int           NOT NULL,
            Seat0Name    nvarchar(100) NULL, Seat0Kind nvarchar(10) NULL,
            Seat1Name    nvarchar(100) NULL, Seat1Kind nvarchar(10) NULL,
            Winner       tinyint       NULL,
            Score0       int           NOT NULL, Score1 int NOT NULL,
            Hands        int           NOT NULL,
            EndReason    nvarchar(50)  NULL);
        IF OBJECT_ID(N'dbo.Steps') IS NULL
        CREATE TABLE dbo.Steps (
            GameKey         bigint        NOT NULL REFERENCES dbo.Games(GameKey) ON DELETE CASCADE,
            Idx             int           NOT NULL,
            Seat            tinyint       NOT NULL,
            ActionId        nvarchar(40)  NOT NULL,
            At              datetimeoffset NULL,
            ExplanationJson nvarchar(max) NULL,
            PRIMARY KEY (GameKey, Idx));
        """;

    public async Task SaveAsync(FinishedGame g, CancellationToken ct = default)
    {
        try
        {
            await EnsureSchemaAsync(ct);
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);

            long key;
            await using (var cmd = new SqlCommand("""
                INSERT INTO dbo.Games (Code, CreatedAt, FinishedAt, Seed, RulesJson, TargetScore, Seat0Name, Seat0Kind, Seat1Name, Seat1Kind,
                                       Winner, Score0, Score1, Hands, EndReason)
                OUTPUT INSERTED.GameKey
                VALUES (@code, @created, @finished, @seed, @rules, @target, @n0, @k0, @n1, @k1, @winner, @s0, @s1, @hands, @reason)
                """, conn, tx))
            {
                cmd.Parameters.AddWithValue("@code", g.Code);
                cmd.Parameters.AddWithValue("@created", g.CreatedAt);
                cmd.Parameters.AddWithValue("@finished", g.FinishedAt);
                cmd.Parameters.AddWithValue("@seed", unchecked((long)g.Seed));
                cmd.Parameters.AddWithValue("@rules", JsonSerializer.Serialize(g.Rules, Json));
                cmd.Parameters.AddWithValue("@target", g.Rules.TargetScore);
                cmd.Parameters.AddWithValue("@n0", (object?)g.Seats[0].Name ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@k0", (object?)g.Seats[0].Kind ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@n1", (object?)g.Seats[1].Name ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@k1", (object?)g.Seats[1].Kind ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@winner", g.Winner is { } w ? (object)(byte)w : DBNull.Value);
                cmd.Parameters.AddWithValue("@s0", g.Scores[0]);
                cmd.Parameters.AddWithValue("@s1", g.Scores[1]);
                cmd.Parameters.AddWithValue("@hands", g.Hands);
                cmd.Parameters.AddWithValue("@reason", (object?)g.EndReason ?? DBNull.Value);
                key = (long)(await cmd.ExecuteScalarAsync(ct))!;
            }

            var steps = new System.Data.DataTable();
            steps.Columns.Add("GameKey", typeof(long));
            steps.Columns.Add("Idx", typeof(int));
            steps.Columns.Add("Seat", typeof(byte));
            steps.Columns.Add("ActionId", typeof(string));
            steps.Columns.Add("At", typeof(DateTimeOffset));
            steps.Columns.Add("ExplanationJson", typeof(string));
            for (var i = 0; i < g.Steps.Count; i++)
            {
                var s = g.Steps[i];
                steps.Rows.Add(key, i, (byte)s.Seat, s.ActionId, (object?)s.At ?? DBNull.Value,
                    s.Explanation is null ? DBNull.Value : JsonSerializer.Serialize(s.Explanation, Json));
            }
            using (var bulk = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tx) { DestinationTableName = "dbo.Steps" })
            {
                foreach (System.Data.DataColumn c in steps.Columns) bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);
                await bulk.WriteToServerAsync(steps, ct);
            }
            await tx.CommitAsync(ct);
            log.LogInformation("Game {Code} saved ({Steps} steps)", g.Code, g.Steps.Count);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Could not save game {Code} to SQL Server", g.Code);
        }
    }

    private async Task EnsureSchemaAsync(CancellationToken ct)
    {
        if (_ready) return;
        await _schema.WaitAsync(ct);
        try
        {
            if (_ready) return;
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = new SqlCommand(Schema, conn);
            await cmd.ExecuteNonQueryAsync(ct);
            _ready = true;
        }
        finally
        {
            _schema.Release();
        }
    }
}
