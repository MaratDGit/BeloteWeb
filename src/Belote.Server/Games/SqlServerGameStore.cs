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
        IF COL_LENGTH(N'dbo.Games', N'Hints') IS NULL
        ALTER TABLE dbo.Games ADD Hints bit NULL;   -- the people saw the strong bot's hints (null in older rows = no)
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
                                       Winner, Score0, Score1, Hands, EndReason, Hints)
                OUTPUT INSERTED.GameKey
                VALUES (@code, @created, @finished, @seed, @rules, @target, @n0, @k0, @n1, @k1, @winner, @s0, @s1, @hands, @reason, @hints)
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
                cmd.Parameters.AddWithValue("@hints", g.Hints);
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

    public async Task<IReadOnlyList<GameSummary>> ListAsync(int limit, CancellationToken ct = default)
    {
        try
        {
            await EnsureSchemaAsync(ct);
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = new SqlCommand("""
                SELECT TOP (@limit) GameKey, Code, FinishedAt, Seat0Name, Seat0Kind, Seat1Name, Seat1Kind, Winner, Score0, Score1, Hands, TargetScore, EndReason,
                       CAST(ISNULL(Hints, 0) AS bit)
                FROM dbo.Games ORDER BY GameKey DESC
                """, conn);
            cmd.Parameters.AddWithValue("@limit", Math.Clamp(limit, 1, 5000));
            var list = new List<GameSummary>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                list.Add(new GameSummary(r.GetInt64(0), r.GetString(1), r.GetDateTimeOffset(2),
                    [new FinishedSeat(0, r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)),
                     new FinishedSeat(1, r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6))],
                    r.IsDBNull(7) ? null : r.GetByte(7), [r.GetInt32(8), r.GetInt32(9)], r.GetInt32(10), r.GetInt32(11),
                    r.IsDBNull(12) ? null : r.GetString(12), r.GetBoolean(13)));
            return list;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Could not list games from SQL Server");
            return [];
        }
    }

    public async Task<bool> DeleteAsync(long key, CancellationToken ct = default)
    {
        try
        {
            await EnsureSchemaAsync(ct);
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = new SqlCommand("""
                DELETE FROM dbo.Steps WHERE GameKey = @key;
                DELETE FROM dbo.Games WHERE GameKey = @key;
                """, conn);
            cmd.Parameters.AddWithValue("@key", key);
            await cmd.ExecuteNonQueryAsync(ct);
            return true;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Could not delete game {Key} from SQL Server", key);
            return false;
        }
    }

    public async Task<FinishedGame?> LoadAsync(long key, CancellationToken ct = default)
    {
        try
        {
            await EnsureSchemaAsync(ct);
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync(ct);
            FinishedGame? game;
            await using (var cmd = new SqlCommand("""
                SELECT Code, CreatedAt, FinishedAt, Seed, RulesJson, Seat0Name, Seat0Kind, Seat1Name, Seat1Kind, Winner, Score0, Score1, Hands, EndReason,
                       CAST(ISNULL(Hints, 0) AS bit)
                FROM dbo.Games WHERE GameKey = @key
                """, conn))
            {
                cmd.Parameters.AddWithValue("@key", key);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) return null;
                game = new FinishedGame(r.GetString(0), r.GetDateTimeOffset(1), r.GetDateTimeOffset(2), unchecked((ulong)r.GetInt64(3)),
                    JsonSerializer.Deserialize<RuleSet>(r.GetString(4), Json)!,
                    [new FinishedSeat(0, r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6)),
                     new FinishedSeat(1, r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetString(8))],
                    r.IsDBNull(9) ? null : r.GetByte(9), [r.GetInt32(10), r.GetInt32(11)], r.GetInt32(12),
                    r.IsDBNull(13) ? null : r.GetString(13), [], r.GetBoolean(14));
            }
            var steps = new List<JournalStep>();
            await using (var cmd = new SqlCommand("SELECT Seat, ActionId, At, ExplanationJson FROM dbo.Steps WHERE GameKey = @key ORDER BY Idx", conn))
            {
                cmd.Parameters.AddWithValue("@key", key);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                    steps.Add(new JournalStep(r.GetByte(0), r.GetString(1),
                        r.IsDBNull(3) ? null : JsonSerializer.Deserialize<Explanation>(r.GetString(3), Json),
                        r.IsDBNull(2) ? null : r.GetDateTimeOffset(2)));
            }
            return game with { Steps = steps };
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Could not load game {Key} from SQL Server", key);
            return null;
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
