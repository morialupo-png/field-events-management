using System.Text.Json;
using FieldEvents.Agent.Configuration;
using FieldEvents.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace FieldEvents.Agent.Outbox;

/// <summary>
/// SQLite-backed outbox: an embedded, zero-administration, crash-safe file on the agent host
/// (WAL journal + synchronous=FULL => a row is on disk before we answer 202 to the source).
/// Chosen over an in-memory queue (lost on restart) and over a full broker on every agent host
/// (operational overhead). See ARCHITECTURE.md §3.
/// </summary>
public sealed class SqliteOutbox(IOptions<AgentOptions> options, TimeProvider clock) : IOutbox
{
    private const string Pending = "Pending", Delivered = "Delivered", DeadLetter = "DeadLetter";
    private readonly string _connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = options.Value.OutboxPath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Pooling = true
    }.ToString();

    public async Task InitializeAsync(CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(options.Value.OutboxPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        await using var c = await OpenAsync(ct);
        await ExecAsync(c, """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS Outbox (
                IngestionId   TEXT    NOT NULL PRIMARY KEY,
                SourceId      TEXT    NOT NULL,
                ExternalId    TEXT    NULL,
                Payload       TEXT    NOT NULL,
                Status        TEXT    NOT NULL,
                Attempts      INTEGER NOT NULL DEFAULT 0,
                CreatedAt     INTEGER NOT NULL,
                NextAttemptAt INTEGER NOT NULL,
                DeliveredAt   INTEGER NULL,
                LastError     TEXT    NULL
            );
            -- A source that re-sends the same external id must not create a second event.
            CREATE UNIQUE INDEX IF NOT EXISTS UX_Outbox_Source_External ON Outbox(SourceId, ExternalId) WHERE ExternalId IS NOT NULL;
            CREATE INDEX IF NOT EXISTS IX_Outbox_Due ON Outbox(Status, NextAttemptAt);
            """, ct);
    }

    public async Task<EnqueueResult> EnqueueAsync(IngestEventRequest r, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        var now = clock.GetUtcNow().ToUnixTimeMilliseconds();
        var inserted = await ExecAsync(c, """
            INSERT INTO Outbox (IngestionId, SourceId, ExternalId, Payload, Status, Attempts, CreatedAt, NextAttemptAt)
            VALUES ($id, $src, $ext, $payload, 'Pending', 0, $now, $now)
            ON CONFLICT DO NOTHING;
            """, ct, ("$id", r.IngestionId.ToString()), ("$src", r.SourceId), ("$ext", (object?)r.ExternalId ?? DBNull.Value),
            ("$payload", JsonSerializer.Serialize(r, JsonSerializerOptions.Web)), ("$now", now));

        if (inserted == 1) return new EnqueueResult(r.IngestionId, true);

        await using var q = c.CreateCommand();
        q.CommandText = "SELECT IngestionId FROM Outbox WHERE SourceId = $src AND ExternalId = $ext";
        q.Parameters.AddWithValue("$src", r.SourceId);
        q.Parameters.AddWithValue("$ext", r.ExternalId);
        var existing = (string?)await q.ExecuteScalarAsync(ct) ?? throw new InvalidOperationException("Outbox conflict without existing row.");
        return new EnqueueResult(Guid.Parse(existing), false);
    }

    public async Task<IReadOnlyList<OutboxItem>> GetDueAsync(int max, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        // FIFO by creation time: dispatchers see events in the order they happened.
        cmd.CommandText = "SELECT IngestionId, Payload, Attempts FROM Outbox WHERE Status = 'Pending' AND NextAttemptAt <= $now ORDER BY CreatedAt LIMIT $max";
        cmd.Parameters.AddWithValue("$now", clock.GetUtcNow().ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$max", max);
        var list = new List<OutboxItem>();
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
            list.Add(new OutboxItem(Guid.Parse(rd.GetString(0)),
                JsonSerializer.Deserialize<IngestEventRequest>(rd.GetString(1), JsonSerializerOptions.Web)!, rd.GetInt32(2)));
        return list;
    }

    public async Task MarkDeliveredAsync(Guid id, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await ExecAsync(c, "UPDATE Outbox SET Status = 'Delivered', DeliveredAt = $now, LastError = NULL WHERE IngestionId = $id", ct,
            ("$now", clock.GetUtcNow().ToUnixTimeMilliseconds()), ("$id", id.ToString()));
    }

    public async Task MarkFailedAsync(Guid id, string error, DateTimeOffset next, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await ExecAsync(c, "UPDATE Outbox SET Attempts = Attempts + 1, NextAttemptAt = $next, LastError = $err WHERE IngestionId = $id", ct,
            ("$next", next.ToUnixTimeMilliseconds()), ("$err", Truncate(error)), ("$id", id.ToString()));
    }

    public async Task MarkDeadLetterAsync(Guid id, string error, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await ExecAsync(c, "UPDATE Outbox SET Status = 'DeadLetter', Attempts = Attempts + 1, LastError = $err WHERE IngestionId = $id", ct,
            ("$err", Truncate(error)), ("$id", id.ToString()));
    }

    public async Task<OutboxStats> GetStatsAsync(CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT
              SUM(CASE WHEN Status = 'Pending' THEN 1 ELSE 0 END),
              SUM(CASE WHEN Status = 'DeadLetter' THEN 1 ELSE 0 END),
              SUM(CASE WHEN Status = 'Delivered' THEN 1 ELSE 0 END),
              MIN(CASE WHEN Status = 'Pending' THEN CreatedAt END)
            FROM Outbox
            """;
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        await rd.ReadAsync(ct);
        int I(int i) => rd.IsDBNull(i) ? 0 : rd.GetInt32(i);
        return new OutboxStats(I(0), I(1), I(2), rd.IsDBNull(3) ? null : DateTimeOffset.FromUnixTimeMilliseconds(rd.GetInt64(3)));
    }

    public async Task PurgeDeliveredAsync(DateTimeOffset olderThan, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await ExecAsync(c, "DELETE FROM Outbox WHERE Status = 'Delivered' AND DeliveredAt < $t", ct, ("$t", olderThan.ToUnixTimeMilliseconds()));
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var c = new SqliteConnection(_connectionString);
        await c.OpenAsync(ct);
        await ExecAsync(c, "PRAGMA synchronous=FULL; PRAGMA busy_timeout=5000;", ct);
        return c;
    }

    private static async Task<int> ExecAsync(SqliteConnection c, string sql, CancellationToken ct, params (string Name, object Value)[] ps)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    private static string Truncate(string s) => s.Length <= 1000 ? s : s[..1000];
}
